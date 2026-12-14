using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;

namespace KotorinToys;

internal sealed partial class ToolManager
{
    // 表示用に限り、1回の一覧更新内で同じプロセス一覧と導入情報を使う。
    internal async Task<ToolState[]> DisplayStates(ToolDefinition[] tools, InstallationState[] installed, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var processes = Process.GetProcesses();
        try
        {
            var byName = processes.ToLookup(p => p.ProcessName, StringComparer.OrdinalIgnoreCase);
            return await Task.WhenAll(tools.Select((tool, i) => ReadStatus(tool, installed[i], byName, cancellation)));
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    public Task<ToolState> Status(ToolDefinition tool, CancellationToken cancellation = default) =>
        ReadStatus(tool, null, null, cancellation);

    async Task<ToolState> ReadStatus(ToolDefinition tool, InstallationState? snapshot,
        ILookup<string, Process>? byName, CancellationToken cancellation)
    {
        IEnumerable<Process> Find(string executable)
        {
            var name = Path.GetFileNameWithoutExtension(executable);
            return byName == null ? Process.GetProcessesByName(name) : byName[name];
        }

        if (tool.Msix != null && (snapshot ?? Installation(tool)).State == "未導入")
        {
            foreach (var process in Find(tool.InstalledExecutable))
            {
                using (byName == null ? process : null)
                {
                    try
                    {
                        if (process.SessionId == Process.GetCurrentProcess().SessionId)
                            return new("確認できない", process.Id, "MSIX未導入ですが同名プロセスがあります。開発版などを正常終了してから導入してください。");
                    }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                    { return new("確認できない", Detail: "同名プロセスの確認に失敗しました：" + ex.Message); }
                }
            }
            return new("停止中", Detail: "署名付きMSIXは未導入です。");
        }
        string path;
        try
        {
            var installed = snapshot ?? Installation(tool);
            path = installed is { State: "修復が必要", Repairable: true, Executable: not null } ? installed.Executable : Executable(tool, installed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new("確認できない", Detail: ex.Message);
        }

        bool inaccessible = false;
        var matches = new List<int>();
        var administrators = new List<ToolState>();
        var candidates = Find(path);
        if (byName != null && !candidates.Any() && !TranscriptionDistribution.Supports(tool) && MissingPipe(tool))
        {
            cancellation.ThrowIfCancellationRequested();
            return new("停止中", Detail: File.Exists(path) ? "" : "実行ファイルがありません。");
        }
        foreach (var process in candidates)
        {
            using (byName == null ? process : null)
            {
                try
                {
                    if (process.SessionId != Process.GetCurrentProcess().SessionId)
                        continue;
                    var (running, elevated) = tool.Msix == null
                        ? WindowsToolProcess.Read(process.Id)
                        : (process.MainModule?.FileName, false);
                    bool expected = string.Equals(running, path, StringComparison.OrdinalIgnoreCase);
                    if (expected) matches.Add(process.Id);
                    if (elevated && !WindowsToolProcess.CurrentElevation.Value)
                        administrators.Add(new(expected ? "実行中" : "確認できない", process.Id,
                            expected ? AdministratorRunningNotice : "別の配置のアプリが管理者として実行中です。アプリ側で終了してください。",
                            RunningExecutable: running, ExpectedExecutable: path, IsAdministrator: true));
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    inaccessible = true;
                }
            }
        }

        if (administrators.Count > 0)
        {
            var administrator = administrators[0];
            return administrators.Count == 1 && !inaccessible && (matches.Count == 0 ||
                matches.Count == 1 && matches[0] == administrator.Pid)
                ? administrator
                : new("確認できない", Detail: "管理者として動作している同名アプリを一意に確認できません。アプリ側で終了してください。");
        }

        if (TranscriptionDistribution.Supports(tool))
        {
            if (matches.Count == 1 && !inaccessible) return new("実行中", matches[0], RunningExecutable: path);
            return matches.Count == 0 && !inaccessible ? new("停止中") :
                new("確認できない", Detail: "TranscriptionServerの実行プロセスを一意に確認できません。");
        }

        try
        {
            var reply = await Send(tool, "status", cancellation: cancellation);
            using var process = Process.GetProcessById(reply.Pid);
            if (process.SessionId != Process.GetCurrentProcess().SessionId)
                return new("確認できない", reply.Pid, "別セッションのインスタンスを検出しました。");
            var running = process.MainModule?.FileName;
            if (!string.Equals(running, path, StringComparison.OrdinalIgnoreCase))
                return new("確認できない", reply.Pid, "別の配置のインスタンスを検出しました。\n確認対象：" + path + "\n実行中：" + running,
                    reply.LaunchOrigin, reply.Version, reply.ProtocolVersion, RunningExecutable: running, ExpectedExecutable: path,
                    ProcessStartedAtUtc: process.StartTime.ToUniversalTime());
            if (tool.Msix is { } msix && !MsixInstallation.MatchesProcess(process, msix))
                return new("確認できない", Detail: "実プロセスのMSIX Package Familyが一致しません。");
            if (reply.ProtocolVersion < 2)
                return new("確認できない", reply.Pid, "旧管理窓口です。準備状態・操作結果を確認するにはツールを更新してください。");
            if (pendingStops.TryGetValue(tool.Id, out var stoppingPid) && stoppingPid == reply.Pid)
                return new("停止処理中", reply.Pid, "正常終了を確認しています。", reply.LaunchOrigin, reply.Version, reply.ProtocolVersion);
            return new(reply.Ready ? "実行中" : "起動処理中", reply.Pid, reply.Detail, reply.LaunchOrigin, reply.Version, reply.ProtocolVersion,
                RunningExecutable: running, ExpectedExecutable: path, ProcessStartedAtUtc: process.StartTime.ToUniversalTime());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or System.ComponentModel.Win32Exception or ArgumentException or InvalidOperationException or JsonException)
        {
            cancellation.ThrowIfCancellationRequested();
            if (matches.Count > 0)
                return new("確認できない", matches[0], "プロセスは存在しますが管理窓口が応答しません。");
            if (inaccessible)
                return new("確認できない", Detail: "プロセス情報の取得に失敗しました。");
            pendingStops.TryRemove(tool.Id, out _);
            return new("停止中", Detail: File.Exists(path) ? "" : "実行ファイルがありません。");
        }
    }
}
