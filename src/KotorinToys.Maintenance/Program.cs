using System.Diagnostics;
using System.Text.Json;
using KotorinToys;

static string Argument(string[] args,string name)
{
    var index=Array.IndexOf(args,name);
    if(index<0 || index+1>=args.Length)throw new IOException("必須引数がありません："+name);
    return args[index+1];
}
Console.OutputEncoding = new System.Text.UTF8Encoding(false);
int failureCode = 21;
try
{
    if (args.Length == 2 && args[0] == "--self-update") return await SelfUpdateWorker.Run(args[1]);
    var product=Argument(args,"--product");
    var root=Path.GetFullPath(Argument(args,"--root"));
    var identity=ManagedProductDeclaration.Read(product,root);
    var id=identity.Id;
    var operation=Argument(args,"--operation");
    if(operation is not ("update" or "inspect-update" or "resume-update" or "remove" or "recover" or "startup-status" or "startup-enable" or "startup-disable"))throw new IOException("未知の操作です。");
    var detector=new InstallationDetector();
    var installed=operation is "update" or "inspect-update" or "resume-update" ?detector.UpdateTarget(identity,root):detector.Detect(identity);
    if(installed.State!="導入済み" || installed.Directory==null || !string.Equals(Path.TrimEndingDirectorySeparator(installed.Directory),Path.TrimEndingDirectorySeparator(root),StringComparison.OrdinalIgnoreCase))throw new IOException("導入先の確認に失敗しました。" + installed.Detail);
    var store=new HostSettingsStore(HostSettingsStore.DefaultDirectory);
    if (operation.StartsWith("startup-", StringComparison.Ordinal))
    {
        bool InstalledHere()
        {
            var current = detector.Detect(identity);
            return current.State == "導入済み" && current.Directory != null &&
                string.Equals(Path.TrimEndingDirectorySeparator(current.Directory),
                    Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase);
        }
        if (identity.Capabilities?.Contains("silent-start") != true || identity.InstalledExecutable != product + ".exe")
            throw new IOException("共通の自動起動契約を確認できません。");
        var startup = new StandaloneStartup(store, new TaskSchedulerGateway(), identity,
            Path.Combine(root, identity.InstalledExecutable), InstalledHere);
        if (operation != "startup-status")
        {
            var changed = startup.SetEnabled(operation == "startup-enable");
            if (!changed.Success) throw new IOException(changed.Detail);
        }
        Console.WriteLine(JsonSerializer.Serialize(startup.State()));
        return 0;
    }
    var reservations=new RemovalReservations(store,new TaskSchedulerGateway(),definitions:[identity]);
    if(operation=="recover")
    {
        var recovered=reservations.Recover(true,id);Console.WriteLine(recovered.Detail);
        return recovered.Success?0:1;
    }
    // 本体のIPC IDだけは製品識別のhostと異なる。
    var managed=identity with{Id=id=="host"?"dashboard":id,AppId=""};
    var manager=new ToolManager(root,fixedTools:[managed]);
    failureCode = 22;
    if(operation=="resume-update")
    {
        var origin=Argument(args,"--origin");
        if(origin is not ("via_kotorintoys" or "direct_task" or "host_manual" or "standalone") ||
            installed.Version!=Argument(args,"--version"))throw new IOException("復帰する製品版または起動経路を確認できません。");
        bool silent = id=="host";
        if(!silent)
        {
            using var def=JsonDocument.Parse(File.ReadAllText(PathSafety.Resolve(root,"tool.json")));
            silent=def.RootElement.TryGetProperty("capabilities",out var caps) && caps.ValueKind==JsonValueKind.Array &&
                caps.EnumerateArray().Any(x=>x.ValueKind==JsonValueKind.String && x.GetString()=="silent-start");
        }
        if(!silent)throw new IOException("無表示での起動に未対応です。アプリを手動で起動してください。");
        var resumed=await manager.Start(managed with {Capabilities=["status","silent-start"]},false,origin);
        if(resumed.State!="実行中")throw new IOException("更新後の起動を確認できません。"+resumed.Detail);
        Console.WriteLine($"更新後の起動を確認しました。PID={resumed.Pid}");return 0;
    }
    if(operation=="inspect-update") { var state=await manager.Status(managed); Console.WriteLine($"製品・導入先一致。{state.State} PID={state.Pid} {state.Detail}"); return 0; }
    string? restoreOrigin=null;
    var stopped=operation=="update" ? await ToolManager.StopForUpdate(()=>manager.Status(managed),expected=>{
        restoreOrigin=expected.LaunchOrigin is "via_kotorintoys" or "direct_task" or "host_manual" ? expected.LaunchOrigin : "standalone";
        return manager.Stop(managed,expected:expected);
    }) : await manager.Stop(managed);
    if(stopped.State!="停止中")throw new IOException($"{product} の終了を確認できません（{stopped.State}、PID={stopped.Pid}）。{stopped.Detail} 処理を終え、アプリの終了操作を行ってから再試行してください。");
    if(operation=="remove")
    {
        var removed=reservations.Remove(id);Console.WriteLine(removed.Detail);
        if(!removed.Success)return 1;
    }
    if(restoreOrigin!=null)Console.WriteLine("KOTORINTOYS_RESTORE="+restoreOrigin);
    Console.WriteLine("正常停止・対象照合完了。利用者データは保持します。");return 0;
}
catch(Exception ex){Console.Error.WriteLine(ex.Message);return failureCode;}
