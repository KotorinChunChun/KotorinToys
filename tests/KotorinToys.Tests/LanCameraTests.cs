using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KotorinToys;

internal static class LanCameraTests
{
    public static void Registration(string root, Action<bool, string> check)
    {
        var manager = new ToolManager(root);
        var tool = manager.Load().Single(t => t.Id == "lan-camera");
        var bundled = OnlineToolCatalog.Parse(File.ReadAllBytes(Path.Combine(root, OnlineToolCatalog.RelativePath)), root)
            .Single(t => t.Id == tool.Id);
        check(JsonSerializer.Serialize(tool with { ToolRoot = tool.ToolRoot.Replace('\\', '/') }) == JsonSerializer.Serialize(bundled),
            "LanCamera の開発用定義と同梱定義が一致");
        check(tool is { Name: "LanCamera", AppId: "KotorinToys.LanCamera", InstalledExecutable: "LanCamera.exe",
                DistributionStatus: "published" } && ToolActionPolicy.InstallEntry(bundled).Enabled &&
            ProductIdentity.FromTool(bundled)?.Repository == "LanCamera" &&
            ToolInstallationRunner.PackageKind(bundled) == "inno" &&
            ToolRepository.Find(bundled)?.AbsoluteUri == "https://github.com/KotorinChunChun/LanCamera",
            "LanCamera の管理用セットアップと公開先を照合");
        var child = manager.DevelopmentRoot(tool);
        check(File.Exists(PathSafety.Resolve(child, tool.Manual)) &&
            File.ReadAllText(Path.Combine(child, "src/LanCamera.App/ManagementEndpoint.cs")).ReplaceLineEndings() ==
            File.ReadAllText(Path.Combine(root, "contracts/ManagementEndpoint.Resilient.cs")).ReplaceLineEndings(),
            "LanCamera の使い方と共通管理窓口を確認");
    }

    public static async Task<int> Online()
    {
        var root = KotorinToys.Program.FindRoot();
        using var source = new ToolCatalogClient();
        var tool = OnlineToolCatalog.Parse(await source.Fetch(), root).Single(t => t.Id == "lan-camera");
        var local = ToolCatalog.Load(root).Single(t => t.Id == tool.Id);
        if (tool.Version != local.Version || tool.AppId != local.AppId || !ToolActionPolicy.InstallEntry(tool).Enabled ||
            ProductIdentity.FromTool(tool)?.Repository != "LanCamera") throw new IOException("公開先の不一致");
        var output = Path.Combine(root, "dev/history/v0.1.28/logs", "lan-camera-download-" + Guid.NewGuid().ToString("N"));
        using var client = new PublicReleaseClient(cache: new PublicReleaseCache(Path.Combine(output, "cache")));
        var release = await client.Check(tool, null);
        if (!release.Confirmed || release.Package is not { PublishedAt: not null } item || item.Package.Version != tool.Version)
            throw new IOException("公開台帳を照合できません。" + release.Detail);
        using var downloader = new ReleaseDownloader();
        var catalog = await downloader.Prepare(new(1, [item]), [tool], output);
        Console.WriteLine("公開一覧・製品別台帳・インストーラーの取得と照合成功 " + catalog);
        return 0;
    }

    public static async Task<int> Package(string catalog)
    {
        var root = KotorinToys.Program.FindRoot();
        var manager = new ToolManager(root);
        var tool = manager.Load().Single(t => t.Id == "lan-camera");
        var logs = Path.Combine(root, "dev", "history", "v0.1.28", "logs");
        catalog = Path.GetFullPath(catalog);
        if (!catalog.StartsWith(logs + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            InstallerAdapter.Load(catalog, [tool]).Packages.Single().Version != tool.Version ||
            manager.Installation(tool).State != "未導入" || Process.GetProcessesByName(tool.Name).Length != 0)
            throw new IOException("版別の試験用台帳、未導入、停止中の条件を確認してください。");
        var output = Path.Combine(logs, "lan-camera-install-" + Guid.NewGuid().ToString("N")[..10]);
        var target = Path.Combine(output, "app");
        var adapter = new InstallerAdapter(manager, diagnosticDirectory: output);
        bool OwnsInstallation() => manager.Installation(tool) is { State: "導入済み", Directory: string dir } &&
            string.Equals(target, Path.TrimEndingDirectorySeparator(dir), StringComparison.OrdinalIgnoreCase);
        try
        {
            foreach (var stage in new[] { "新規導入", "再導入" })
            {
                var result = await adapter.Install(tool, catalog, target);
                if (result.State != "成功" || !OwnsInstallation())
                    throw new IOException(stage + "に失敗しました。" + result.Detail + " " + output);
                Console.WriteLine("PASS: " + stage + " " + tool.Version);
                if (stage == "新規導入") await Integration(installed: true);
            }
            var started = await manager.Start(tool, false);
            if (started.State != "実行中" || started.Version != tool.Version)
                throw new IOException("正式な管理窓口の起動失敗 " + started.Detail);
            if ((await manager.Stop(tool, expected: started)).State != "停止中")
                throw new IOException("管理停止失敗");
        }
        finally
        {
            if (OwnsInstallation() && Process.GetProcessesByName(tool.Name).Length == 0)
            {
                var removed = await adapter.Uninstall(tool);
                if (removed.State != "成功") throw new IOException(removed.Detail);
            }
        }
        if (manager.Installation(tool).State != "未導入" || File.Exists(Path.Combine(target, tool.InstalledExecutable)))
            throw new IOException("試験用の導入が残っています。" + output);
        Console.WriteLine("PASS: 正式な管理起動・停止と試験配置の削除");
        return 0;
    }

    public static async Task<int> Integration(bool installed = false)
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new IOException(message);
            Console.WriteLine("PASS: " + message);
        }
        var root = KotorinToys.Program.FindRoot();
        Registration(root, Check);
        var original = ToolCatalog.Load(root).Single(t => t.Id == "lan-camera");
        var local = new ToolManager(root);
        var exe = local.Executable(original);
        Check(local.Installation(original).State == (installed ? "導入済み" : "未導入") && File.Exists(exe) &&
            Process.GetProcessesByName(original.Name).Length == 0, "停止中の試験対象だけを起動");
        // 一時的な試験端末の鍵はリポジトリ・版別ログに残さない。
        var profile = Directory.CreateTempSubdirectory("LanCamera-");
        var data = profile.FullName;
        void Isolate(ProcessStartInfo start)
        {
            start.ArgumentList.Add("--test");
            start.ArgumentList.Add("--data");
            start.ArgumentList.Add(data);
        }
        var manager = new ToolManager(root, (_, start) => Isolate(start));
        var suffix = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(data.ToLowerInvariant())))[..16];
        // 試験端末の窓口を使い、検出済みの対象 EXE に限定する。
        var tool = original with { Id = "lan-camera-test-" + suffix, AppId = "KotorinToys.LanCameraTest" + suffix,
            ToolRoot = "", Executable = Path.GetRelativePath(root, exe) };
        var title = $"メイン - LanCamera - v{tool.Version}";
        var file = Path.Combine(data, "profile.json");
        ToolState? owned = null;
        try
        {
            owned = await manager.Start(tool, showWindow: false);
            Check(owned is { State: "実行中", ProtocolVersion: 2, LaunchOrigin: "host_manual", Pid: not null } &&
                owned.Version == tool.Version, "管理契約 2、実行版、手動起動経路を確認 " + owned.Detail);
            using var process = Process.GetProcessById(owned.Pid!.Value);
            bool Visible() => AddedToolIntegrationTests.IsWindowVisible(AddedToolIntegrationTests.FindWindow(process, title));
            var duplicate = new ProcessStartInfo(exe) { UseShellExecute = false };
            Isolate(duplicate);
            duplicate.ArgumentList.Add("--startup");
            using var second = Process.Start(duplicate)!;
            await second.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Check(second.ExitCode == 0 && !Visible() && !File.Exists(file), "二重の無表示起動でも撮影用プロファイルを作らない");
            // 自動割り当てポートとループバックを使用。実カメラ、仮想カメラ登録、外部配信は無効。
            File.WriteAllText(file, """{"TestProfile":true,"ControlPort":0,"MediaPort":0,"PhysicalCamerasEnabled":false,"RegisterVirtualCamera":false,"OutputChannel":null}""");
            var shown = await manager.Start(tool);
            for (int i = 0; i < 150 && !Visible() && !process.HasExited; i++) await Task.Delay(100);
            Check(shown.Pid == process.Id && Visible(), "同じ PID のメイン画面を表示");
            Check((await manager.Stop(tool, expected: owned)).State == "停止中" && process.HasExited,
                "画面表示後に本体が停止を確認し、対象 PID が終了");
            owned = await manager.Start(tool, showWindow: false, launchReason: "via_kotorintoys");
            Check(owned is { State: "実行中", LaunchOrigin: "via_kotorintoys" } &&
                (await manager.Stop(tool, expected: owned)).State == "停止中", "本体経由の無表示再起動と正常終了");
            return 0;
        }
        finally
        {
            var state = await manager.Status(tool);
            if (owned?.Pid != null && state.Pid == owned.Pid)
                state = await manager.Stop(tool, expected: owned);
            if (state.State == "停止中") profile.Delete(recursive: true);
        }
    }
}
