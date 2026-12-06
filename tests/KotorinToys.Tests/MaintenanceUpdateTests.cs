using KotorinToys;

internal static class MaintenanceUpdateTests
{
    public static async Task Run(Action<bool,string> check)
    {
        var unavailable = new ToolState("確認できない",317,"プロセスは存在しますが管理窓口が応答しません。");
        var running = new ToolState("実行中",317);
        var stopped = new ToolState("停止中");
        int stops=0,waits=0;
        async Task<ToolState> Test(ToolState[] states, Func<Task<ToolState>> onStop)
        {
            stops=waits=0;
            var queue=new Queue<ToolState>(states);
            return await ToolManager.StopForUpdate(()=>Task.FromResult(queue.Count>1?queue.Dequeue():queue.Peek()),
                ()=>{stops++;return onStop();},()=>{waits++;return Task.CompletedTask;});
        }
        var result=await Test([unavailable,running],()=>Task.FromResult(stopped));
        check(result==stopped && stops==1 && waits==1,"手動更新はIPC準備後に一度だけ正常終了を要求");
        result=await Test([unavailable],()=>throw new Exception());
        check(result==unavailable && stops==0 && waits==4,"管理窓口の無応答は有限回で打ち切り上書きしない");
        result=await Test([unavailable,running with {Pid=318}],()=>throw new Exception());
        check(result.State=="確認できない" && result.Detail.Contains("変わり") && stops==0,"待機中にPIDが変わった対象を停止しない");
        result=await Test([running],()=>Task.FromResult(running with { Detail="保存中のため終了拒否" }));
        check(result.Detail.Contains("終了拒否") && stops==1 && waits==0,"明示的な終了拒否を再送せず表示");
        result=await Test([running,stopped],()=>Task.FromResult(new ToolState("停止処理中",317)));
        check(result==stopped && stops==1 && waits==1,"終了受理後は状態だけを再照合");
        result=await Test([running,stopped],()=>throw new IOException("応答前に終了"));
        check(result==stopped && stops==1,"応答前に終了しても停止を実測できたときだけ続行");
        result=await Test([running,running],()=>throw new IOException("応答なし"));
        check(result.State=="確認できない" && stops==1,"応答がなくプロセスが残れば中止");
        result=await Test([running with {IsAdministrator=true}],()=>throw new Exception());
        check(result.IsAdministrator && stops==0,"昇格済み対象への終了要求は行わない");
        result=await Test([stopped],()=>throw new Exception());
        check(result==stopped && stops==0,"停止済みの更新に終了要求は不要");
    }
}
