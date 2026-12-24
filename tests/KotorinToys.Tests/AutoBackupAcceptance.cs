using System.Diagnostics;
using KotorinToys;

internal static class AutoBackupAcceptance
{
    internal static async Task<int> InstallPublic(string root)
    {
        using var source = new ToolCatalogClient();
        var tool = OnlineToolCatalog.Parse(await source.Fetch(), root).Single(t => t.Id == "auto-backup");
        var local = ToolCatalog.Load(root).Single(t => t.Id == tool.Id);
        Require(tool.AppId == local.AppId && tool.Version == local.Version &&
            ProductIdentity.FromTool(tool)?.Repository == "AutoBackup", "公開一覧の識別が一致しません。");
        var manager = new ToolManager(root, fixedTools: [tool]);
        Require(manager.Installation(tool).State == "未導入" && Process.GetProcessesByName(tool.Name).Length == 0,
            "既存の導入・稼働があります。");
        var run = Path.Combine(root, "dev/history/v0.1.29/logs", "public-backup-" + Guid.NewGuid().ToString("N"));
        using var client = new PublicReleaseClient(cache: new PublicReleaseCache(Path.Combine(run, "cache")));
        var release = await client.Check(tool, null);
        if (!release.Confirmed || release.Package is not { PublishedAt: not null } item || item.Package.Version != tool.Version)
            throw new IOException("公開台帳を照合できません。" + release.Detail);
        var result = (await new ToolInstallationRunner(manager, newInstallationOnly:true)
            .Run([tool], "install", new(1,[item]), null)).Single();
        Require(result.State == "成功" && result.NewInstallation, result.Detail);
        var installed = manager.Installation(tool);
        Require(installed.State == "導入済み" && installed.Version == tool.Version && installed.Uninstaller != null,
            "正式導入を確認できません。" + installed.Detail);
        Console.WriteLine($"PASS: 公開台帳・実導入 {installed.Executable} {installed.Version}");
        var state = await manager.Start(tool, false);
        Require(state.State == "実行中" && state.Version == tool.Version && state.LaunchOrigin == "host_manual", state.Detail);
        Require((await manager.Stop(tool, expected:state)).State == "停止中", "管理終了できません。");
        Console.WriteLine("PASS: 正式導入後の起動・停止");
        return 0;
    }

    internal static async Task<int> Run(string root, string catalog, string hostPath)
    {
        var run = Path.Combine(root, "dev/history/v0.1.29/logs", "backup-" + Guid.NewGuid().ToString("N"));
        catalog = Path.GetFullPath(catalog);
        var logs = Path.GetFullPath(Path.Combine(root, "tools/AutoBackup/dev/history/v1.2.7/logs"));
        Require(Path.GetFileName(catalog) == "AutoBackup-packages.json" && catalog.StartsWith(logs + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
            "AutoBackup の試験台帳を指定してください。");
        Directory.CreateDirectory(run);
        var destination = Path.GetFullPath(Path.Combine(run, "app"));
        var tool = OnlineToolCatalog.Parse(File.ReadAllBytes(Path.Combine(root, OnlineToolCatalog.RelativePath)), root)
            .Single(item => item.Id == "auto-backup");
        var manager = new ToolManager(root, fixedTools: [tool]);
        var adapter = new InstallerAdapter(manager, diagnosticDirectory: run);
        Require(manager.Installation(tool).State == "未導入" && (await manager.Status(tool)).State == "停止中",
            "既存の正式導入または稼働中のアプリがあります。試験を開始しません。");
        var settings = Path.Combine(destination, "config.json");
        var host = Path.GetFullPath(hostPath);
        var gateway = new StartupTests.FakeGateway();
        var store = new HostSettingsStore(Path.Combine(run, "settings"));
        var startup = new StartupCoordinator(store, gateway, manager, host);
        Require(!startup.ModeAvailability(tool,"direct_task").Enabled, "導入前に登録できます。");
        try
        {
            var result = await adapter.Install(tool, catalog, destination);
            Require(result.State == "成功", result.Detail);
            var installed = manager.Installation(tool);
            Require(installed.Directory == destination && installed.Version == tool.Version && installed.Uninstaller != null,
                "導入先・版・削除プログラムが一致しません。");
            Require(File.Exists(Path.Combine(manager.DocumentRoot(tool), tool.Manual)), "同梱の説明書がありません。");
            Console.WriteLine("PASS: 正式登録・インストール先・版・説明書");

            Require(store.Load().StartupModes.Count == 0 && gateway.Tasks.Count == 0, "初期値がOFFではありません。");
            foreach (var mode in new[] {"direct_task", "via_kotorintoys"})
            {
                var applied = await startup.SetMode(tool, mode);
                Require(applied.Success && (await startup.State(tool)).ActualState == "登録済み", applied.Detail);
                if (mode == "via_kotorintoys") await startup.StartViaTargets();
                else
                {
                    var xml = System.Xml.Linq.XDocument.Parse(gateway.Tasks.Values.Single().Xml);
                    string Read(string key) => xml.Descendants().Single(n => n.Name.LocalName == key).Value;
                    Require(Read("Command") == installed.Executable && Read("Arguments") == "--startup --launch-origin direct_task", "直接起動引数不一致");
                    using var direct = Process.Start(new ProcessStartInfo(Read("Command"), Read("Arguments")) { UseShellExecute = false });
                    for (int i=0;i<50 && (await manager.Status(tool)).State != "実行中";i++) await Task.Delay(100);
                }
                var status = await manager.Status(tool);
                Require(status.State == "実行中" && status.LaunchOrigin == mode && status.Pid != null, mode + status.Detail);
                using var proc = Process.GetProcessById(status.Pid!.Value);
                Require(proc.MainWindowHandle == IntPtr.Zero && !File.Exists(settings), "自動起動で画面表示または設定生成");
                Require((await manager.Stop(tool, expected:status)).State == "停止中", "非表示の停止に失敗");
                Require((await startup.SetMode(tool,"none")).Success && gateway.Tasks.Count == 0, "解除に失敗");
                Console.WriteLine("PASS: 模擬予約・実プロセスの起動と解除 " + mode);
            }
            var running = await manager.Start(tool, showWindow: false);
            Require(running is { State: "実行中", Pid: not null, ProtocolVersion: 2 } &&
                running.Version == tool.Version && running.LaunchOrigin == "host_manual",
                "非表示の管理起動に失敗しました。" + running.Detail);
            using var process = Process.GetProcessById(running.Pid!.Value);
            var settingsTitle = $"AutoBackup - ver {tool.Version}";
            bool SettingsVisible() => AddedToolIntegrationTests.IsWindowVisible(
                AddedToolIntegrationTests.FindWindow(process, settingsTitle));
            Require(!SettingsVisible(), "非表示の管理起動で設定画面が表示されました。");
            var shown = await manager.Start(tool, showWindow: true);
            Require(shown.State == "実行中" && shown.Pid == running.Pid, "設定画面の表示に失敗しました。" + shown.Detail);
            for (var attempt = 0; attempt < 50 && !SettingsVisible(); ++attempt)
                await Task.Delay(100);
            Require(SettingsVisible(), "同じPIDで設定画面を表示できません。");
            Require((await manager.Stop(tool)).State == "停止中", "管理窓口から正常終了できません。");
            File.WriteAllText(settings, "{}");
            Console.WriteLine("PASS: 無表示の管理起動・同じPIDで設定画面表示・正常停止");
        }
        finally
        {
            if (manager.Installation(tool).Directory == destination)
            {
                var result = await adapter.Uninstall(tool);
                Require(result.State == "成功" && manager.Installation(tool).State == "未導入", result.Detail);
            }
        }
        Require(File.ReadAllText(settings) == "{}", "削除時に設定が失われました。");
        Console.WriteLine("PASS: 一時導入の解除・設定保持");
        return 0;
    }

    static void Require(bool condition, string message)
    {
        if (!condition) throw new IOException(message);
    }
}
