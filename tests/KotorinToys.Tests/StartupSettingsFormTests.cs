using KotorinToys;

internal static class StartupSettingsFormTests
{
    static void Pump(Task task)
    {
        var until=DateTime.UtcNow.AddSeconds(15);
        while(!task.IsCompleted && DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(1);}
        if(!task.IsCompleted)throw new TimeoutException("自動起動フォームの応答がありません。");
        task.GetAwaiter().GetResult();Application.DoEvents();
    }
    public static void Run(string root,string fixtures,Action<bool,string> check)
    {
        var context=SynchronizationContext.Current;
        try
        {
            var store=new HostSettingsStore(Path.Combine(fixtures,"startup-form"));store.Save(store.Load());
            var manager=new ToolManager(root);var tools=manager.Load().Take(3).ToArray();
            bool exists=true;
            InstallationState Detect(ToolDefinition tool)=>tool.Id==tools[0].Id?new("未導入",null,null,null):
                new("導入済み","1.0.0",root,tool.Id=="host"?Environment.ProcessPath!:Path.Combine(root,"fixture.exe"));
            var gateway=new StartupTests.FakeGateway();
            var coordinator=new StartupCoordinator(store,gateway,manager,Environment.ProcessPath!,installationDetector:Detect,fileExists:_=>exists);
            var probes = 0;
            var isolated = new StartupCoordinator(new HostSettingsStore(Path.Combine(fixtures, "plan-reads")),
                new StartupTests.FakeGateway(), manager, Environment.ProcessPath!,
                installationDetector: t => { probes++; return Detect(t); }, fileExists: _ => true);
            var direct = isolated.SetMode(tools[1], "direct_task").GetAwaiter().GetResult();
            check(direct.Success && probes == 2, "直接予約は操作可否と登録計画で各1回ずつ導入先を確認");
            probes = 0;
            var verified = isolated.State(tools[1]).GetAwaiter().GetResult();
            check(verified.ActualState == "登録済み" && probes == 1, "予約再照合では前回結果を使い回さず導入先を1回確認");
            using var form=new StartupSettingsForm(store,coordinator,tools);form.CreateControl();Pump(form.Reload());form.PerformLayout();
            var grid=(DataGridView)form.Controls.Find("startupTools",true).Single();
            var mode=(ComboBox)form.Controls.Find("startupMode",true).Single();
            var apply=(Button)form.Controls.Find("applyToolStartup",true).Single();
            var recover=(Button)form.Controls.Find("recoverStartup",true).Single();
            void Select(params int[] indices)
            {
                grid.ClearSelection();
                foreach (int index in indices) grid.Rows[index].Selected = true;
            }
            void Choose(string label) => mode.SelectedIndex=mode.FindStringExact(label);
            check(grid.Columns.Cast<DataGridViewColumn>().All(c=>!string.IsNullOrWhiteSpace(c.HeaderCell.ToolTipText)) &&
                grid.Rows[1].Cells["mode"].ToolTipText.Contains("Toys経由") && grid.Rows[1].Cells["external"].ToolTipText.Contains("読取専用"),"全列とセルに自動起動の意味を説明するツールチップ");
            check(apply.AccessibleDescription!.Contains("選択した全ツール") && recover.AccessibleDescription!.Contains("再起動ボタンではありません"),"無効なボタンでも操作の目的と現在の可否を説明");
            check(grid.Rows[0].Cells["mode"].ReadOnly && grid.Rows[0].Cells["availability"].Value!.ToString()!.Contains("正式インストール"),"未導入行は方式をグレーアウトし理由を表示");
            check(!apply.Enabled && !recover.Enabled && recover.AccessibleDescription!.Contains("ありません"),"未変更の適用と不要な復旧を無効化");
            var before=File.ReadAllBytes(Path.Combine(store.DirectoryPath,"settings.json"));
            var rejected=coordinator.SetMode(tools[0],"via_kotorintoys").GetAwaiter().GetResult();
            check(!rejected.Success && rejected.Detail.Contains(tools[0].Name) && before.SequenceEqual(File.ReadAllBytes(Path.Combine(store.DirectoryPath,"settings.json"))) && gateway.Tasks.Count==0,"直接操作でも未導入対象を名前付き理由で拒否し設定・予約を保持");
            Select();
            check(!mode.Enabled && !apply.Enabled, "選択がなければ方式の指定と適用を無効化");
            Select(1,2);
            check(grid.ReadOnly && grid.MultiSelect && mode.Text=="自動起動なし" && !apply.Enabled, "共通の保存済み方式を初期表示");
            Choose("Toys経由");
            check(apply.Enabled && store.Load().StartupModes.Count==0, "方式を選んだ段階では保存しない");
            Pump(form.Reload());
            check(mode.Text=="Toys経由" && apply.Enabled, "状態再取得後も選択した方式を保持");
            Select(0,1,2);
            Choose("Toys経由");
            check(!apply.Enabled && apply.AccessibleDescription!.Contains(tools[0].Name), "選択に設定できないツールがある場合は名前付きで理由を表示");
            Pump(form.ApplySelectedSettings());
            check(store.Load().StartupModes.Count==0, "設定できないツールを含む選択は書込み前に拒否");
            Select(1,2);
            Choose("Toys経由");
            Pump(form.ApplySelectedSettings());
            check(store.Load().StartupModes.GetValueOrDefault(tools[1].Id)=="via_kotorintoys" &&
                store.Load().StartupModes.GetValueOrDefault(tools[2].Id)=="via_kotorintoys" &&
                !store.Load().StartupModes.ContainsKey(tools[0].Id) && gateway.Tasks.Count==1, "選択した2件を保存し共有予約だけを作成");
            Pump(form.Reload());
            check(grid.Rows[1].Cells["mode"].Value?.ToString()=="Toys経由" && grid.Rows[2].Cells["mode"].Value?.ToString()=="Toys経由" &&
                mode.Text=="Toys経由" && !apply.Enabled, "再取得で保存済み表示を揃え、再適用を無効にする");
            Select(2);
            Choose("OSから直接");
            Pump(form.ApplySelectedSettings());
            Select(1,2);
            check(mode.Text.Contains("方式が混在") && !apply.Enabled, "異なる設定の選択では混在を表示し方式指定を必須にする");
            Choose("OSから直接");
            Pump(form.ApplySelectedSettings());
            check(tools.Skip(1).All(tool=>store.Load().StartupModes.GetValueOrDefault(tool.Id)=="direct_task"),
                "混在状態でも指定方式へまとめて揃えられる");
            foreach (var msix in manager.Load().Where(t=>t.Msix!=null))
                check(!coordinator.ModeAvailability(msix,"direct_task").Enabled,msix.Name+"のMSIX直接タスクを設定前に拒否");
            exists=false;
            check(!coordinator.ModeAvailability(tools[1],"via_kotorintoys").Enabled && coordinator.ModeAvailability(tools[1],"none").Enabled,"EXE消失時は新規自動起動を拒否し解除の選択は残す");
            check(coordinator.SetMode(tools[1],"none").GetAwaiter().GetResult().Success && store.Load().StartupModes[tools[2].Id]=="direct_task","複数のEXEが消失しても選択対象だけを解除でき他の予約は保持");
            check(coordinator.SetMode(tools[2],"none").GetAwaiter().GetResult().Success && gateway.Tasks.Count==0,"最後の消失対象も所有条件を確認して解除できる");

            exists = true;
            Pump(form.Reload());
            var conflictName = $"KotorinToys.{System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value}.{tools[2].Id}";
            var external = new ScheduledTaskState(conflictName, "外部予約のfixture");
            gateway.Tasks.Add(conflictName, external);
            Select(1,2);
            Choose("OSから直接");
            Pump(form.ApplySelectedSettings());
            var status = form.Controls.Find("startupMessage",true).Single();
            check(store.Load().StartupModes.GetValueOrDefault(tools[1].Id)=="direct_task" &&
                store.Load().StartupModes.GetValueOrDefault(tools[2].Id)=="none" && gateway.Tasks[conflictName]==external &&
                status.Text.Contains("適用済み 1 件 / 未適用 1 件") && status.Text.Contains(tools[2].Name),
                "途中の予約衝突では適用済みと未適用を表示し、他者の予約を保持する");
            gateway.Tasks.Remove(conflictName);
            Pump(form.ApplySelectedSettings());
            check(store.Load().StartupModes.GetValueOrDefault(tools[2].Id)=="direct_task" && status.Text.Contains("1 件"),
                "再試行は保存済みのツールを飛ばし未適用の1件を保存する");

            var help=form.Controls.Find("startupButtonHelp",true).Single();
            check(new[]{"本体設定を適用：","選択したツールに適用：","未完了操作を復旧：","状態を再取得："}.All(help.Text.Contains),"画面内で4ボタンの意味を説明");
            form.Size=form.MinimumSize;form.PerformLayout();
            check(grid.Height>=180 && mode.Parent!.Top>=grid.Bottom && help.Height>=100 &&
                help.Bottom<=form.Controls.Find("startupMessage",true).Single().Top,"最小サイズでも一覧の下に一括設定と説明を表示");
        }
        finally{SynchronizationContext.SetSynchronizationContext(context);}
    }
}
