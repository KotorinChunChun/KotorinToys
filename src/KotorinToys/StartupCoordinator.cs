using System.Security.Principal;
using System.Xml.Linq;

namespace KotorinToys;

internal sealed class StartupCoordinator(HostSettingsStore store,IStartupGateway gateway,ToolManager manager,
    string hostExecutable,string taskPrefix="KotorinToys",bool allowDevelopment=false,
    Func<ToolDefinition, InstallationState>? installationDetector = null, Func<string, bool>? fileExists = null,
    Func<ToolDefinition, CancellationToken, Task<ToolState>>? startTarget = null,
    Func<string, ExternalStartupState[]>? externalDetector = null)
{
    InstallationState Detect(ToolDefinition tool) => (installationDetector ?? manager.Installation)(tool);
    bool Exists(string? path) => path != null && (fileExists ?? File.Exists)(path);
    public ActionAvailability ModeAvailability(ToolDefinition tool, string mode)
    {
        if (mode == "none") return ActionAvailability.Allow("このアプリの自動起動予約を解除します。実行中のアプリは停止しません。");
        if (mode is not ("via_kotorintoys" or "direct_task")) return ActionAvailability.Deny("未対応の自動起動方式です。");
        if (tool.Capabilities?.Contains("silent-start") != true) return ActionAvailability.Deny("このアプリは無表示の自動起動に対応していません。");
        var installed = Detect(tool);
        if (!allowDevelopment && installed.State != "導入済み") return ActionAvailability.Deny(tool.Name + "：正式インストールが必要です（" + installed.State + "）。" + installed.Detail);
        if (!allowDevelopment && !Exists(installed.Executable)) return ActionAvailability.Deny(tool.Name + "：正式導入先の実行ファイルが見つかりません。修復してください。");
        if (mode == "direct_task" && tool.Msix != null) return ActionAvailability.Deny("MSIX版は「KotorinToys経由」を選んでください。");
        if (mode == "via_kotorintoys" && HostAvailability(true) is { Enabled: false } host) return host;
        return ActionAvailability.Allow(mode == "via_kotorintoys" ? "サインイン時にKotorinToysから起動します。" : "サインイン時にWindowsのタスクから直接起動します。");
    }
    public ActionAvailability HostAvailability(bool enabled)
    {
        try
        {
            if (!enabled && store.Load().StartupModes.Values.Contains("via_kotorintoys"))
                return ActionAvailability.Deny("KotorinToys経由のアプリが残っています。先に各アプリの方式を変更してください。");
            if (enabled)
            {
                if (!HostMatchesRegistration())
                    return ActionAvailability.Deny("本体の正式導入先から起動してください。開発用・別配置の本体では自動起動を登録できません。");
                if (!Exists(hostExecutable)) return ActionAvailability.Deny("本体の起動ファイルが見つかりません。");
            }
            return ActionAvailability.Allow("画面上部の2つのチェック設定を保存します。");
        }
        catch (Exception ex) { return ActionAvailability.Deny("本体の起動設定を確認できません：" + ex.Message); }
    }
    readonly string sid=WindowsIdentity.GetCurrent().User!.Value;
    string Name(string id)=>taskPrefix+"."+sid+"."+id;
    string Marker(HostSettings settings,string id)=>"KotorinToys:"+settings.OwnerToken+":"+id;
    public Task<ExternalStartupState[]> ExternalReservations(ToolDefinition tool)=>Task.Run(()=>
        ReadExternal(() => installationDetector == null ? manager.Executable(tool) :
            Detect(tool).Executable ?? throw new IOException("実行先がありません。")));

    ExternalStartupState[] ReadExternal(Func<string> getExecutable)
    {
        var result=new List<ExternalStartupState>();
        try
        {
            var executable=getExecutable(); result.AddRange((externalDetector ?? ExternalStartupDetector.Detect)(executable));
            if(gateway is TaskSchedulerGateway real)
                result.AddRange(real.FindExternal(executable,store.Load().OwnedTasks.Values.Select(t=>t.Name)));
        }
        catch(Exception ex){result.Add(new("外部予約","未確認","実行先または予約の読取に失敗しました："+ex.Message,"未確認"));}
        return result.ToArray();
    }
    public Task<StartupState> State(ToolDefinition tool)=>Task.Run(()=>
    {
        try
        {
            var settings=store.Load();var mode=settings.StartupModes.GetValueOrDefault(tool.Id,"none");
            if(store.Journal!=null || store.RemovalPending)return new StartupState(mode,"要対応","前回の予約操作が未完了です。復旧が必要です。");
            var id=mode=="via_kotorintoys"?"host":tool.Id;
            var actual=gateway.Read(Name(id));
            if(actual!=null && (!settings.OwnedTasks.TryGetValue(id,out var own) || own.Name!=actual.Name || own.Fingerprint!=actual.Fingerprint))
                return new StartupState(mode,"要対応","同名の外部予約または定義変更を検出しました。変更しません。");
            if(mode=="none")return new StartupState(mode,actual==null?"なし":"要対応",actual==null?"":"希望なしですが予約が残っています。");
            if(actual==null)return new StartupState(mode,"要対応","希望する予約がありません。");
            var plans=Plans(settings);
            if (!plans.TryGetValue(id,out var plan)) return new StartupState(mode,"要対応","現在の設定に対応する予約定義がありません。");
            if (TaskSchedulerGateway.Matches(actual,plan))
                return new StartupState(mode,"登録済み",mode=="via_kotorintoys"?"本体の共有サインイン予約から起動します。":"本体を介さず起動します。");
            XNamespace ns="http://schemas.microsoft.com/windows/2004/02/mit/task";
            var action=XDocument.Parse(actual.Xml).Descendants(ns+"Exec").SingleOrDefault();
            var command=action?.Element(ns+"Command")?.Value;
            var arguments=action?.Element(ns+"Arguments")?.Value ?? "";
            if(command!=plan.Executable)return new StartupState(mode,"要対応",$"予約の実行先が現在の設定と一致しません。\n予約：{command}\n現在：{plan.Executable}");
            if(arguments!=plan.Arguments)return new StartupState(mode,"要対応",$"予約の起動引数が現在の設定と一致しません（参照先・設定先等）。\n予約：{arguments}\n現在：{plan.Arguments}");
            return new StartupState(mode,"要対応","予約の有効設定・トリガー・実行条件が一致しません。");
        }
        catch(Exception ex){return new StartupState(null,"確認できない",ex.Message);}
    });
    internal static bool HasReservation(HostSettings settings, ToolDefinition tool) =>
        settings.StartupModes.GetValueOrDefault(tool.Id, "none") != "none" || settings.OwnedTasks.ContainsKey(tool.Id);

    internal bool CanStartAutomatically(ToolDefinition tool) =>
        ModeAvailability(tool,"via_kotorintoys").Enabled || ModeAvailability(tool,"direct_task").Enabled;

    internal ToolDefinition[] NewCandidates(IEnumerable<ToolDefinition> tools)
    {
        try
        {
            if (store.RemovalPending || store.Journal != null) return [];
            var saved = store.Load();
            return tools.Where(t => !HasReservation(saved,t) && CanStartAutomatically(t)).DistinctBy(t => t.Id).ToArray();
        }
        // 自動起動の設定が壊れていても、完了済みのインストールを失敗扱いにしない。
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { return []; }
    }

    public Task<StartupResult> SetMode(ToolDefinition tool,string mode, bool newOnly = false)
    {
        if (newOnly && mode == "none") return Task.FromResult(new StartupResult(false, "自動起動方式を選択してください。"));
        // 解除は消えたEXEや他の壊れた対象に妨げられない。所有条件は削除側で再照合する。
        if(mode=="none")return Task.Run(()=>
        {
            var known=manager.KnownTools().SingleOrDefault(t=>t.Id==tool.Id);
            if(tool.Id=="host" || known==null || known.Name!=tool.Name || known.AppId!=tool.AppId)
                return new StartupResult(false,"自動起動を解除する対象の識別が一致しません。");
            return new RemovalReservations(store,gateway,taskPrefix,manager.KnownTools()).Remove(tool.Id);
        });
        return Change(tool.Id,before=>
        {
            var available = ModeAvailability(tool, mode);
            if (!available.Enabled) throw new IOException(available.Reason);
            if (newOnly)
            {
                if (HasReservation(before,tool))
                    throw new IOException("自動起動の設定が変更されました。本体設定で確認してください。");
                EnsureNoExternal(() => Detect(tool).Executable ?? throw new IOException("実行先がありません。"));
                if (mode == "via_kotorintoys" && !before.OwnedTasks.ContainsKey("host"))
                    EnsureNoExternal(() => hostExecutable);
            }
            var modes=new Dictionary<string,string>(before.StartupModes){[tool.Id]=mode};return before with{StartupModes=modes};
        });
    }
    void EnsureNoExternal(Func<string> executable)
    {
        var reservations = ReadExternal(executable);
        if (reservations.Any(e => e.State == "有効"))
            throw new IOException("外部で自動起動が設定済みです。二重登録を防ぐため追加しません。");
        if (reservations.Any(e => e.State is not ("無効" or "対象外")))
            throw new IOException("外部の自動起動を確認できません。本体設定で確認してください。");
    }
    internal StartupResult OfferHostStartup(Func<bool> confirm)
    {
        static bool Reserved(HostSettings settings) => settings.HostStartup || settings.OwnedTasks.ContainsKey("host") ||
            settings.StartupModes.Values.Contains("via_kotorintoys");

        try
        {
            if (store.RemovalPending || store.Journal != null || Reserved(store.Load()))
                return new(true, "既存の自動起動設定・処理を保持します。");
            if (HostAvailability(true) is { Enabled: false } unavailable) return new(false, unavailable.Reason);
            var external = ReadExternal(() => hostExecutable);
            if (gateway.Read(Name("host")) != null || external.Any(e => e.State == "有効"))
                return new(true, "既存の外部予約を保持します。");
            if (external.Any(e => e.State is not ("無効" or "対象外")))
                return new(false, "外部の自動起動を確認できません。");
            // 応答待ちの間は操作ロックを持たない。承諾後にロック内で再照合する。
            if (!confirm()) return new(true, "自動起動を設定しませんでした。");
            return Change("host", before =>
            {
                if (Reserved(before)) throw new IOException("確認中に本体の自動起動設定が変わりました。");
                EnsureNoExternal(() => hostExecutable);
                return before with { HostStartup = true };
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex) { return new(false, ex.Message); }
    }

    public Task<StartupResult> SetHost(bool enabled,bool showDashboard)=>Change("host",before=>
    {
        if(!enabled && before.StartupModes.Values.Contains("via_kotorintoys"))
            throw new IOException("経由起動の対象があります。各ツールを別の方式へ変更してから本体予約を解除してください。");
        return before with{HostStartup=enabled,ShowDashboardAtLogon=showDashboard};
    });
    Task<StartupResult> Change(string id,Func<HostSettings,HostSettings> update)=>Task.Run(()=>
    {
        try
        {
            using var lease=store.AcquireLease();
            if(store.Journal!=null || store.RemovalPending)return new StartupResult(false,"未完了の操作記録があります。先に復旧してください。");
            var before=store.Load();var after=update(before);var plans=Plans(after);
            var originals=new Dictionary<string,TaskOwnership>();
            foreach(var pair in before.OwnedTasks)
            {
                if(pair.Value.Name!=Name(pair.Key))throw new IOException("所有記録の予約名が一致しません。");
                var actual=gateway.Read(pair.Value.Name);if(actual==null)continue;
                if(actual.Fingerprint!=pair.Value.Fingerprint)throw new IOException("予約の外部変更を検出しました。変更しません。");
                originals[pair.Key]=pair.Value with{Xml=actual.Xml};
            }
            foreach(var pair in plans)
            {
                var actual=gateway.Read(pair.Value.Name);
                if(actual!=null && !originals.ContainsKey(pair.Key))throw new IOException("同名の外部予約があります。上書きしません。");
            }
            before=before with{OwnedTasks=originals};store.Save(before);
            var journal=new StartupJournal(Guid.NewGuid().ToString("N"),id,before,"開始",new(),new());
            store.SaveJournal(journal);
            try
            {
                var owned=new Dictionary<string,TaskOwnership>();
                foreach(var pair in originals)
                {
                    var actual=gateway.Read(pair.Value.Name)!;
                    if(plans.TryGetValue(pair.Key,out var plan) && TaskSchedulerGateway.Matches(actual,plan)) {owned[pair.Key]=pair.Value;continue;}
                    store.SaveJournal(journal with{Phase="解除:"+pair.Key});gateway.Delete(pair.Value.Name,pair.Value.Fingerprint);
                }
                foreach(var pair in plans)
                {
                    if(owned.ContainsKey(pair.Key))continue;
                    journal.PlannedTasks[pair.Key]=pair.Value;store.SaveJournal(journal with{Phase="登録:"+pair.Key});
                    var actual=gateway.Create(pair.Value);
                    var ownership=new TaskOwnership(actual.Name,actual.Fingerprint,actual.Xml,actual.SecurityDescriptor);
                    journal.CreatedTasks[pair.Key]=ownership;store.SaveJournal(journal with{Phase="照合:"+pair.Key});
                    if(!TaskSchedulerGateway.Matches(actual,pair.Value))throw new IOException("予約の登録後照合に失敗しました。");
                    owned[pair.Key]=ownership;
                }
                foreach(var pair in owned)
                    if(gateway.Read(pair.Value.Name)?.Fingerprint!=pair.Value.Fingerprint)throw new IOException("確定前に予約が変更されました。");
                store.Save(after with{OwnedTasks=owned});store.CompleteJournal();return new StartupResult(true,"希望と実予約の照合・保存が完了しました。");
            }
            catch(Exception ex)
            {
                var restored=Rollback(journal);
                return new StartupResult(false,ex.Message+" / "+restored.Detail);
            }
        }
        catch(Exception ex){return new StartupResult(false,ex.Message);}
    });
    public Task<StartupResult> Recover()=>Task.Run(()=>
    {
        if(store.RemovalPending)return new RemovalReservations(store,gateway,taskPrefix).Recover();
        try{using var lease=store.AcquireLease();var journal=store.Journal;return journal==null?new StartupResult(true,"未完了の操作はありません。"):Rollback(journal);}
        catch(Exception ex){return new StartupResult(false,ex.Message);}
    });
    StartupResult Rollback(StartupJournal journal)
    {
        try
        {
            if (journal.SingleToolOperation)
                return StandaloneStartup.Restore(store, gateway, journal, taskPrefix,
                    ProductIdentity.FromId(journal.ToolId) == null ? manager.KnownTools() : null);
            var beforePlans=Plans(journal.Before);
            foreach(var pair in journal.Before.OwnedTasks)
            {
                var recorded=new ScheduledTaskState(pair.Value.Name,pair.Value.Xml,pair.Value.SecurityDescriptor);
                if(!beforePlans.TryGetValue(pair.Key,out var expected) || recorded.Fingerprint!=pair.Value.Fingerprint || !TaskSchedulerGateway.Matches(recorded,expected))
                    throw new IOException("復元記録の所有条件または定義が一致しません。");
            }
            foreach(var pair in journal.PlannedTasks)
            {
                if(pair.Value.Name!=Name(pair.Key) || pair.Value.Sid!=sid || pair.Value.Marker!=Marker(journal.Before,pair.Key))
                    throw new IOException("新規予約の操作記録が不正です。");
                var actual=gateway.Read(pair.Value.Name);if(actual==null)continue;
                var expected=journal.CreatedTasks.GetValueOrDefault(pair.Key)?.Fingerprint;
                if(expected!=null ? actual.Fingerprint!=expected : !TaskSchedulerGateway.Matches(actual,pair.Value))
                    throw new IOException("新規予約に外部変更があり、自動復元しません。");
                gateway.Delete(actual.Name,actual.Fingerprint);
            }
            var restored=new Dictionary<string,TaskOwnership>();
            foreach(var pair in journal.Before.OwnedTasks)
            {
                var actual=gateway.Read(pair.Value.Name);
                if(actual!=null && actual.Fingerprint!=pair.Value.Fingerprint)throw new IOException("旧予約に外部変更があり復元できません。");
                actual??=gateway.Restore(pair.Value.Name,pair.Value.Xml,pair.Value.SecurityDescriptor);
                if(actual.Fingerprint!=pair.Value.Fingerprint)throw new IOException("旧予約の復元後照合に失敗しました。");
                restored[pair.Key]=pair.Value;
            }
            store.Save(journal.Before with{OwnedTasks=restored});store.CompleteJournal();return new(true,"変更前の設定と予約へ復元しました。");
        }
        catch(Exception ex){store.SaveJournal(journal with{Phase="要対応"});return new(false,"復元未確認："+ex.Message);}
    }
    bool HostMatchesRegistration()
    {
        var host = new ToolDefinition("host", "KotorinToys", "KotorinToys.exe", "README.md",
            AppId: "KotorinToys", InstalledExecutable: "KotorinToys.exe");
        var installed = installationDetector != null ? installationDetector(host) : new InstallationDetector().Detect(host);
        return allowDevelopment || installed.State == "導入済み" &&
            string.Equals(installed.Executable, hostExecutable, StringComparison.OrdinalIgnoreCase);
    }

    Dictionary<string, TaskPlan> Plans(HostSettings settings)
    {
        var plans = new Dictionary<string, TaskPlan>();
        var tools = manager.KnownTools().ToDictionary(t => t.Id);
        foreach (var (id, mode) in settings.StartupModes)
        {
            if (!tools.TryGetValue(id, out var tool)) throw new IOException("登録されていない自動起動対象です。");
            if (mode == "none") continue;

            // 1回の計画作成中は、同じ照合結果から導入状態と実行先を取り出す。
            string? registeredPath = null;
            if (!allowDevelopment)
            {
                var installed = Detect(tool);
                if (installed.State != "導入済み" || !Exists(installed.Executable))
                    throw new IOException(tool.Name + "：自動起動には正式導入済みの安定起動先が必要です。インストール状態を確認してください。");
                registeredPath = installed.Executable;
            }
            if (mode != "direct_task") continue;
            if (tool.Msix != null) throw new IOException("MSIX版の実行ファイルは直接予約できません。KotorinToys経由を選択してください。");
            var executable = registeredPath ?? manager.Executable(tool);
            if (!Exists(executable)) throw new IOException(tool.Name + "：起動先がありません。");
            plans[id] = new(Name(id), executable, "--startup --launch-origin direct_task", Path.GetDirectoryName(executable)!, sid, Marker(settings, id));
        }
        if(settings.HostStartup || settings.StartupModes.Values.Contains("via_kotorintoys"))
        {
            if(!Exists(hostExecutable))throw new IOException("本体の起動先がありません。");
            if (!HostMatchesRegistration())
                throw new IOException("本体予約には登録済みの正式導入先が必要です。開発用予約はテスト専用です。");
            var arguments="--startup --launch-origin via_kotorintoys --root "+Quote(manager.Root)+" --settings-dir "+Quote(store.DirectoryPath);
            plans["host"]=new(Name("host"),hostExecutable,arguments,Path.GetDirectoryName(hostExecutable)!,sid,Marker(settings,"host"));
        }
        return plans;
    }
    internal static string Quote(string value)=>"\""+value.Replace("\"","\\\"")+"\"";
    public async Task StartViaTargets(CancellationToken cancellation=default, StartupTrace? trace=null)
    {
        var settings=store.Load();var results=new List<StartupAttemptItem>();
        var targets = settings.StartupModes.Where(pair => pair.Value == "via_kotorintoys").Select(pair => pair.Key).ToHashSet();
        trace?.Write($"Toys経由の設定 {targets.Count}件　{string.Join(", ", targets)}");
        bool incomplete=store.Journal!=null || store.RemovalPending;
        var tools = manager.KnownTools();
        foreach (var missing in targets.Except(tools.Select(tool => tool.Id)))
            trace?.Write($"{missing}　見送り　ツール一覧に定義がありません。");
        foreach(var tool in tools)
        {
            cancellation.ThrowIfCancellationRequested();
            if(!targets.Contains(tool.Id))continue;
            trace?.Write($"{tool.Id}　予約の照合開始");
            try
            {
                if(incomplete){Record(new(tool.Id,"見送り","未完了の予約操作があります。復旧が必要です。"));continue;}
                var state=await State(tool);
                if(state.ActualState!="登録済み"){Record(new(tool.Id,"見送り",state.ActualState+"："+state.Detail));continue;}
                // サインインの瞬間に方式切替が始まっていれば対象を再起動しない。
                using var lease=store.AcquireLease();
                var current=store.Load();
                if(store.Journal!=null || store.RemovalPending || current.StartupModes.GetValueOrDefault(tool.Id)!="via_kotorintoys")
                {Record(new(tool.Id,"見送り","開始直前に予約操作または希望方式が変更されました。"));continue;}
                trace?.Write($"{tool.Id}　予約照合済み・起動状態の確認開始");
                var started = startTarget != null ? await startTarget(tool, cancellation) :
                    await manager.Start(tool, false, "via_kotorintoys", cancellation,
                        trace == null ? null : message => trace.Write($"{tool.Id}　{message}"));
                var result = started.IsAdministrator ? "見送り" : started.State == "実行中" ? "準備完了" : "未完了";
                Record(new(tool.Id,result,started.Detail,started.Pid));
            }
            catch(Exception ex) when(ex is not OperationCanceledException){Record(new(tool.Id,"失敗",ex.Message));}
        }
        store.RecordAttempt(results.ToArray());

        void Record(StartupAttemptItem item)
        {
            results.Add(item);
            trace?.Write($"{item.ToolId}　{item.Result}　PID={item.Pid}　{(item.Result == "準備完了" ? "" : item.Detail)}");
        }
    }
}
