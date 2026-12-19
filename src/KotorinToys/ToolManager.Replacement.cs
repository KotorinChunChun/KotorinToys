using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace KotorinToys;

internal sealed partial class ToolManager
{
    sealed record ReplacementProcess(int Pid, string Executable, DateTime StartedAtUtc, bool IsAdministrator);

    static ReplacementProcess[] ReplacementProcesses(ToolDefinition tool)
    {
        var names = new[] { tool.Executable, tool.InstalledExecutable }
            .Where(path => !string.IsNullOrWhiteSpace(path)).Select(Path.GetFileNameWithoutExtension)
            .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var found = new Dictionary<int, ReplacementProcess>();
        foreach (var name in names)
        {
            var processes = Process.GetProcessesByName(name!);
            try
            {
                foreach (var process in processes)
                {
                    if (process.SessionId != WindowsToolProcess.CurrentSessionId) continue;
                    var (running, elevated) = tool.Msix == null
                        ? WindowsToolProcess.Read(process.Id)
                        : (process.MainModule?.FileName, false);
                    var path = PathSafety.LocalExecutable(running);
                    bool differentPrivilege = elevated && !WindowsToolProcess.CurrentElevation.Value;
                    found[process.Id] = new(process.Id, path, differentPrivilege ? default : process.StartTime.ToUniversalTime(), differentPrivilege);
                }
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }
        return found.Values.ToArray();
    }

    // 同じ製品の管理窓口、OSが返すサーバーPID、実行名、セッションと開始時刻を照合する。
    public async Task<ToolState> StatusForReplacement(ToolDefinition tool, CancellationToken cancellation = default)
    {
        try
        {
            var processes = ReplacementProcesses(tool);
            if (processes.Length > 1) return new("確認できない", Detail: "同名のアプリが複数動いています。対象を確認してから終了してください。");
            if (processes.Length == 0)
            {
                var state = await Status(tool, cancellation);
                return state.State == "停止中" ? state : new("確認できない", Detail: state.Detail.Length == 0 ? "実行中のアプリを照合できません。" : state.Detail);
            }
            var process = processes[0];
            if (process.IsAdministrator)
                return new("確認できない", process.Pid, "管理者として実行中です。アプリ側で終了してから再実行してください。",
                    RunningExecutable: process.Executable, IsAdministrator: true);
            Reply reply;
            try { reply = await Send(tool, "status", process.Pid, cancellation); }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                return new("確認できない", process.Pid, "プロセスは存在しますが管理窓口が応答しません。",
                    RunningExecutable: process.Executable, ProcessStartedAtUtc: process.StartedAtUtc);
            }
            if (reply.ProtocolVersion < 2 || tool.Capabilities?.Contains("stop") != true)
                return new("確認できない", process.Pid, "実行中のアプリが正常終了の管理連携に対応していません。アプリ側で終了してから再実行してください。",
                    RunningExecutable: process.Executable, ProcessStartedAtUtc: process.StartedAtUtc);
            using var checkedProcess = Process.GetProcessById(process.Pid);
            if (checkedProcess.SessionId != WindowsToolProcess.CurrentSessionId ||
                checkedProcess.StartTime.ToUniversalTime() != process.StartedAtUtc ||
                !string.Equals(checkedProcess.MainModule?.FileName, process.Executable, StringComparison.OrdinalIgnoreCase))
                return new("確認できない", Detail: "実行中のアプリが確認中に変わりました。もう一度操作してください。");
            var actual = Installation(tool);
            if (tool.Msix is { } msix && MsixPolicy.Installed(actual) &&
                string.Equals(actual.Executable, process.Executable, StringComparison.OrdinalIgnoreCase) && !MsixInstallation.MatchesProcess(checkedProcess, msix))
                return new("確認できない", Detail: "実行中のMSIX製品識別が一致しません。");
            return new(reply.Ready ? "実行中" : "起動処理中", process.Pid, reply.Ready ? "実行中のアプリを正常終了して入れ替えます。" : "管理窓口の準備を待っています。", reply.LaunchOrigin, reply.Version,
                reply.ProtocolVersion, process.Executable, actual.Executable, process.StartedAtUtc);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or
            Win32Exception or OperationCanceledException or JsonException or NotSupportedException)
        {
            return new("確認できない", Detail: "実行中のアプリを安全に確認できません。アプリ側で終了してから再実行してください。" +
                (string.IsNullOrWhiteSpace(error.Message) ? "" : " " + error.Message));
        }
    }

    // 終了通知の直後に同じPIDが列挙される場合がある。終了要求は再送せず、
    // 列挙の反映だけを短く待つ。時間切れでも必ず全候補と管理窓口を再照合する。
    async Task<ToolState> StatusAfterExit(ToolDefinition tool, ToolState exited, CancellationToken cancellation)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            cancellation.ThrowIfCancellationRequested();
            var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exited.RunningExecutable));
            try
            {
                if (!processes.Any(process => process.Id == exited.Pid)) break;
            }
            finally { foreach (var process in processes) process.Dispose(); }
            await Task.Delay(100, cancellation);
        }
        return await StatusForReplacement(tool, cancellation);
    }

    public async Task<ToolState> StopForReplacement(ToolDefinition tool, ToolState expected, CancellationToken cancellation = default)
    {
        var gate = operations.GetOrAdd(tool.Id, _ => new SemaphoreSlim(1));
        await gate.WaitAsync(cancellation);
        try
        {
            var current = await StatusForReplacement(tool, cancellation);
            if (current.State != "実行中" || current.Pid != expected.Pid || current.ProcessStartedAtUtc == null ||
                current.ProcessStartedAtUtc != expected.ProcessStartedAtUtc ||
                !string.Equals(current.RunningExecutable, expected.RunningExecutable, StringComparison.OrdinalIgnoreCase))
                return new("確認できない", Detail: "実行中のアプリが変わったか、終了対象を確認できません。もう一度操作してください。");
            using var process = Process.GetProcessById(current.Pid!.Value);
            if (process.StartTime.ToUniversalTime() != current.ProcessStartedAtUtc ||
                !string.Equals(process.MainModule?.FileName, current.RunningExecutable, StringComparison.OrdinalIgnoreCase))
                return new("確認できない", Detail: "終了対象のアプリが変わりました。操作を中止します。");
            Reply reply;
            try { reply = await Send(tool, "stop", current.Pid, cancellation); }
            catch (Exception error) when (!cancellation.IsCancellationRequested && error is (IOException or JsonException or OperationCanceledException))
            {
                // 応答が届く前に終了する旧版もある。照合済みの実プロセスの終了を確認し、要求は再送しない。
                using var grace = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                grace.CancelAfter(TimeSpan.FromSeconds(3));
                try { await process.WaitForExitAsync(grace.Token); }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                { return current with { State = "確認できない", Detail = "終了応答がなく、プロセスが残っています。更新は開始しません。" + error.Message }; }
                var final = await StatusAfterExit(tool, current, cancellation);
                return final.State == "停止中" ? final : final with { State = "確認できない", Detail = "終了後に停止状態を確認できません。" + final.Detail };
            }
            if (reply.Result != "accepted") return current with { Detail = reply.Detail.Length == 0 ? "アプリが正常終了を拒否しました。" : reply.Detail };
            pendingStops[tool.Id] = current.Pid.Value;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            { return new("停止処理中", current.Pid, "終了要求を受理しましたが、正常終了をまだ確認できません。"); }
            pendingStops.TryRemove(tool.Id, out _);
            var after = await StatusAfterExit(tool, current, cancellation);
            return after.State == "停止中" ? after : new("確認できない", Detail: "終了後に別のアプリを検出しました。インストールを中止します。" + after.Detail);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or Win32Exception or JsonException)
        { return new("確認できない", Detail: "アプリを正常終了できません：" + error.Message); }
        finally { gate.Release(); }
    }
}
