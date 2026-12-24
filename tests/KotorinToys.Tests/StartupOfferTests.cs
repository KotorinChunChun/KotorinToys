using KotorinToys;

internal static class StartupOfferTests
{
    static void Pump(Task task)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!task.IsCompleted && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(1); }
        if (!task.IsCompleted) throw new TimeoutException("自動起動の提案画面が応答しません。");
        task.GetAwaiter().GetResult();
        Application.DoEvents();
    }

    static T ControlOf<T>(Form form, string name) where T : Control => (T)form.Controls.Find(name, true).Single();
    static void Click(Button button) => typeof(Button).GetMethod("OnClick",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(button, [EventArgs.Empty]);

    public static void Run(string root, string fixtures, Action<bool, string> check)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        try { RunTools(root, fixtures, check); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    static void RunTools(string root, string fixtures, Action<bool, string> check)
    {
        var store = new HostSettingsStore(Path.Combine(fixtures, "offer-tools"));
        store.Save(store.Load());
        var gateway = new StartupTests.FakeGateway();
        var manager = new ToolManager(root);
        var tools = manager.Load().Take(3).ToArray();
        var installed = new HashSet<string> { "host" };
        InstallationState Detect(ToolDefinition t) => !installed.Contains(t.Id) ? new("未導入", null, null, null) :
            new("導入済み", "1.0.0", root, t.Id == "host" ? Environment.ProcessPath! : Path.Combine(root, t.Name + ".exe"));
        ExternalStartupState[] external = [];
        var coordinator = new StartupCoordinator(store, gateway, manager, Environment.ProcessPath!,
            installationDetector: Detect, fileExists: _ => true, externalDetector: _ => external);
        InstallResult Install(ToolDefinition t)
        {
            installed.Add(t.Id);
            return new(t.Id, "install", "成功", "新規導入", NewInstallation: true);
        }
        byte[] Snapshot() => File.ReadAllBytes(Path.Combine(store.DirectoryPath, "settings.json"));
        var original = Snapshot();
        using var dashboard = new Dashboard(root, store, coordinator,
            releaseCheck: (_, package, _) => Task.FromResult(new PublicRelease(package, package != null, false, "fixture")),
            detectInstallation: Detect, executionCheck: (_, _) => Task.FromResult(new ToolState("停止中")),
            fileExists: _ => true, startupCheck: (_, _) => Task.FromResult(new StartupOverview("なし", "")),
            runInstalls: (targets, _, _) => Task.FromResult(targets.Select(Install).ToArray()), notify: _ => { });
        dashboard.CreateControl();
        Pump(dashboard.RefreshAll());
        var grid = ControlOf<DataGridView>(dashboard, "toolTable");
        grid.CurrentCell = grid.Rows[0].Cells[0];
        grid.Rows[1].Selected = true;
        Pump(dashboard.OpenToolInstallation("install"));
        var button = ControlOf<StartupOfferButton>(dashboard, "offerStartup");
        var offered = button.Candidates.ToArray();
        check(offered.Select(t => t.Id).SequenceEqual(tools.Take(2).Select(t => t.Id)) &&
            gateway.Tasks.Count == 0 && original.SequenceEqual(Snapshot()),
            "一覧の一括導入成功時は新規2件を提案し、登録や設定の保存をしない");
        var reportPath = Path.Combine(fixtures, "install-result.json");
        SelfUpdateFiles.Write(reportPath, new ToolUpdateReport("fixture", true,
            [Install(tools[0]), Install(tools[1]), new(tools[2].Id, "install", "失敗", "導入中止")], "install"));
        var report = SelfUpdateFiles.Read<ToolUpdateReport>(reportPath, 65536);
        button.Offer(coordinator, tools, report.Results);
        check(button.Candidates.Count == 2 && report.Results[0].NewInstallation,
            "別プロセスから読み戻した混在結果でも成功した新規導入だけを提案する");
        using (var dialog = new StartupSettingsForm(store, coordinator, offered, newOnly: true))
        {
            dialog.CreateControl();
            Pump(dialog.Reload());
            var mode = ControlOf<ComboBox>(dialog, "startupMode");
            check(ControlOf<DataGridView>(dialog, "startupTools").SelectedRows.Count == 2 &&
                mode.Text == "自動起動なし" && !ControlOf<Button>(dialog, "applyToolStartup").Enabled,
                "新規分だけを選択して開始し、既定では登録しない");
            mode.SelectedIndex = mode.FindStringExact("Toys経由");
            dialog.Close();
        }
        check(gateway.Tasks.Count == 0 && original.SequenceEqual(Snapshot()), "方式を選んでも適用前に閉じれば変更なし");
        using (var dialog = new StartupSettingsForm(store, coordinator, offered, newOnly: true))
        {
            dialog.CreateControl();
            Pump(dialog.Reload());
            var mode = ControlOf<ComboBox>(dialog, "startupMode");
            mode.SelectedIndex = mode.FindStringExact("Toys経由");
            Pump(dialog.ApplySelectedSettings());
            check(gateway.Tasks.Count == 1 && store.Load().StartupModes.Count == 2 &&
                ControlOf<DataGridView>(dialog, "startupTools").Rows.Count == 0,
                "Toys経由の適用で2件が本体予約を共有し、登録済みは候補から外れる");
        }
        var saved = Snapshot();
        check(!coordinator.SetMode(tools[0], "direct_task", newOnly: true).GetAwaiter().GetResult().Success &&
            saved.SequenceEqual(Snapshot()), "提案中に別経路で設定された予約を上書きしない");
        var third = tools[2];
        using var advanced = new InstallationForm(manager, releases: ReleaseDownloader.Load(root), confirm: _ => true,
            execute: (selected, _, _, _, _, _, _) => Task.FromResult(selected.Select(Install).ToArray()),
            detectInstallation: Detect, executionState: _ => Task.FromResult(new ToolState("停止中")),
            fileExists: _ => true, settings: store, startup: coordinator);
        advanced.CreateControl();
        Pump(advanced.RefreshAvailability());
        ControlOf<CheckedListBox>(advanced, "installationTargets").SetItemChecked(2, true);
        Click(ControlOf<Button>(advanced, "batchInstall"));
        Application.DoEvents();
        var extra = ControlOf<StartupOfferButton>(advanced, "offerStartup");
        check(extra.Candidates.Select(t => t.Id).SequenceEqual([third.Id]) && saved.SequenceEqual(Snapshot()),
            "詳細設定の一括インストールボタンからも、成功した新規アプリを提案");
        button.Offer(coordinator, tools, [
            Install(tools[0]), new(third.Id, "install", "成功", "旧形式または上書き"),
            new(third.Id, "install", "失敗", "", NewInstallation: true),
            new(third.Id, "install", "未実行", "", NewInstallation: true),
            new(third.Id, "update", "成功", "", NewInstallation: true),
            new(third.Id, "repair", "成功", "", NewInstallation: true)]);
        check(button.Candidates.Count == 0, "既存予約・旧結果・上書き・失敗・中断・更新・修復を提案しない");
        using var direct = new StartupSettingsForm(store, coordinator, [third], newOnly: true);
        direct.CreateControl();
        Pump(direct.Reload());
        var choice = ControlOf<ComboBox>(direct, "startupMode");
        choice.SelectedIndex = choice.FindStringExact("OSから直接");
        external = [new("Run", "別の予約", "サインイン")];
        Pump(direct.ApplySelectedSettings());
        check(saved.SequenceEqual(Snapshot()) && gateway.Tasks.Count == 1, "同意直前に外部登録が増えても重複登録しない");
        external = [];
        Pump(direct.ApplySelectedSettings());
        check(gateway.Tasks.Count == 2 && store.Load().StartupModes.GetValueOrDefault(third.Id) == "direct_task",
            "OSから直接の明示選択で当該アプリだけの予約を作る");
    }
}
