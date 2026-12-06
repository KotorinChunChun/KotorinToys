namespace KotorinToys;

internal sealed partial class ToolManager
{
    // 起動直後のIPC準備と、既に受理された終了を少し待つ。終了拒否の再送や強制終了はしない。
    internal static async Task<ToolState> StopForUpdate(Func<Task<ToolState>> status, Func<Task<ToolState>> stop,
        Func<Task>? wait = null)
    {
        wait ??= () => Task.Delay(750);
        var current = await status();
        var originalPid = current.Pid;
        for (int i = 0; i < 4 && Transient(current); i++)
        {
            await wait();
            current = await status();
            if (originalPid != null && current.Pid != null && current.Pid != originalPid)
                return current with { State = "確認できない", Detail = "確認中に対象プロセスが変わりました。再試行してください。" };
            originalPid ??= current.Pid;
        }
        if (current.State != "実行中" || current.IsAdministrator) return current;
        try { current = await stop(); }
        catch (Exception error) when (error is IOException or OperationCanceledException)
        {
            // 応答が返る直前に正常終了する場合がある。停止済みを実測できる場合だけ先へ進む。
            var after = await status();
            return after.State == "停止中" ? after : after with { State = "確認できない", Detail = "終了要求の応答を確認できません。" + error.Message };
        }
        for (int i = 0; i < 4 && current.State == "停止処理中"; i++)
        {
            await wait();
            current = await status();
            if (current.Pid != null && originalPid != null && current.Pid != originalPid)
                return current with { State = "確認できない", Detail = "終了待ち中に対象プロセスが変わりました。" };
        }
        return current;
    }

    static bool Transient(ToolState state) => !state.IsAdministrator && state.Pid.HasValue &&
        (state.State is "起動処理中" or "停止処理中" || state.State == "確認できない" && state.Detail == "プロセスは存在しますが管理窓口が応答しません。");
}
