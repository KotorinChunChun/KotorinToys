namespace KotorinToys;

internal sealed partial class ToolManager
{
    // 起動直後のIPC準備と、既に受理された終了を少し待つ。終了拒否の再送や強制終了はしない。
    internal static async Task<ToolState> ReadyForUpdate(Func<Task<ToolState>> status,
        Func<Task>? wait = null)
    {
        wait ??= () => Task.Delay(750);
        var current = await status();
        var original = current;
        if (current.State == "停止処理中")
            return await WaitForUpdateExit(current, status, wait);
        for (int i = 0; i < 4 && Transient(current); i++)
        {
            await wait();
            current = await status();
            if (DifferentProcess(original, current))
                return current with { State = "確認できない", Detail = "確認中に対象プロセスが変わりました。再試行してください。" };
            if (current.State == "停止処理中") return await WaitForUpdateExit(current, status, wait);
        }
        return current;
    }

    internal static bool DifferentProcess(ToolState expected, ToolState actual) =>
        expected.Pid != null && actual.Pid != null && expected.Pid != actual.Pid ||
        expected.ProcessStartedAtUtc != null && actual.ProcessStartedAtUtc != null && expected.ProcessStartedAtUtc != actual.ProcessStartedAtUtc ||
        expected.RunningExecutable != null && actual.RunningExecutable != null &&
            !string.Equals(expected.RunningExecutable, actual.RunningExecutable, StringComparison.OrdinalIgnoreCase);

    internal static async Task<ToolState> WaitForUpdateExit(ToolState original, Func<Task<ToolState>> status, Func<Task>? wait = null)
    {
        wait ??= () => Task.Delay(750);
        for (int i = 0; i < 4; i++)
        {
            await wait();
            var current = await status();
            if (DifferentProcess(original, current) || current.IsAdministrator)
                return current with { State = "確認できない", Detail = "終了待ち中に対象プロセスが変わりました。" };
            if (current.State == "停止中") return current;
            if (!Transient(current) && current.State != "実行中") return current;
        }
        return original with { State = "停止処理中", Detail = "終了要求後もプロセスが残っています。処理の完了を待って再試行してください。" };
    }

    internal static async Task<ToolState> StopForUpdate(Func<Task<ToolState>> status, Func<ToolState, Task<ToolState>> stop,
        Func<Task>? wait = null)
    {
        var current = await ReadyForUpdate(status, wait);
        if (current.State != "実行中" || current.IsAdministrator) return current;
        var expected = current;
        try { current = await stop(expected); }
        catch (Exception error) when (error is IOException or OperationCanceledException)
        {
            // 応答が返る直前に正常終了する場合がある。停止済みを実測できる場合だけ先へ進む。
            var after = await status();
            if (after.State == "停止中") return after;
            if (!DifferentProcess(expected, after) && !after.IsAdministrator && (after.State == "実行中" || Transient(after)))
            {
                var final = await WaitForUpdateExit(expected, status, wait);
                if (final.State != "停止処理中") return final;
            }
            return after with { State = "確認できない", Detail = "終了要求の応答を確認できません。" + error.Message };
        }
        return current.State == "停止処理中" ? await WaitForUpdateExit(expected, status, wait) : current;
    }

    static bool Transient(ToolState state) => !state.IsAdministrator && state.Pid.HasValue &&
        (state.State is "起動処理中" or "停止処理中" || state.State == "確認できない" && state.Detail == "プロセスは存在しますが管理窓口が応答しません。");
}
