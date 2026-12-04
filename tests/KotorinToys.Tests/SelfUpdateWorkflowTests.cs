using System.Security.Cryptography;
using System.Text.Json;
using KotorinToys;

internal static class SelfUpdateWorkflowTests
{
    public static async Task Run(string fixtures, Action<bool, string> check)
    {
        HostSelfUpdateEligibilityTests.Run(fixtures, check);
        await SelfUpdateBackupTests.Run(fixtures, check);
        var settings = Path.Combine(fixtures, "self-update-profile");
        var root = Path.Combine(fixtures, "self-update-installed");
        var bytes = "インストーラーではないfixture"u8.ToArray();
        var package = new LocalPackage("host", "KotorinToys", "0.1.1", "KotorinToys", "KotorinToys-0.1.1-setup.exe",
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), "unsigned-public-build");
        await InstallWithMissingChild(root, fixtures, package, bytes, check);
        SelfUpdatePlan NewPlan(LocalPackage? target = null) => new(1, Guid.NewGuid().ToString("N"), root, settings, 12345, DateTime.UtcNow.Ticks,
            "0.1.0", new(target ?? package, bytes.Length), "download-" + new string('0', 32) + "/packages.json");
        async Task Scenario(string name, bool stop = true, string installState = "成功", bool restart = true,
            bool corrupt = false, bool wrongCatalog = false, bool wrongParent = false, bool wrongRoot = false,
            bool readyFailure = false, bool installFailure = false, bool cancel = false, bool wrongInstalledVersion = false, bool checkLocks = false, bool correction = false)
        {
            var target = correction ? package with { Version = "0.1.0.1", File = "KotorinToys-0.1.0.1-setup.exe" } : package;
            var plan = NewPlan(target); var job = PathSafety.Resolve(settings, "updates/" + plan.Id);
            var catalog = PathSafety.Resolve(job, plan.Catalog); Directory.CreateDirectory(Path.GetDirectoryName(catalog)!);
            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(catalog)!, target.File), corrupt ? [1] : bytes);
            SelfUpdateFiles.Write(catalog, new PackageCatalog(1, "published", [wrongCatalog ? target with { Version = "0.1.2", File = "KotorinToys-0.1.2-setup.exe" } : target]));
            var order = new List<string>(); var results = new List<SelfUpdateResult>(); string version = "0.1.0";
            using var cancellation = new CancellationTokenSource();
            var operations = new SelfUpdateOperations(
                () => new("導入済み", version, wrongRoot ? fixtures : root, Path.Combine(root, "KotorinToys.exe")),
                _ => { order.Add("parent"); if (wrongParent && order.Count(x => x == "parent") == 2) throw new IOException("PID再利用相当"); },
                () =>
                {
                    order.Add("ready");
                    if (checkLocks)
                        foreach (var lockedPath in new[] { catalog, Path.Combine(Path.GetDirectoryName(catalog)!, target.File) })
                        {
                            bool blocked = false;
                            try { using var edit = new FileStream(lockedPath, FileMode.Open, FileAccess.Write, FileShare.Read); }
                            catch (IOException) { blocked = true; }
                            check(blocked, "承認待ちでも検証済み台帳・インストーラーを書き換えさせない");
                        }
                    if (readyFailure) throw new IOException("準備応答失敗");
                    if (cancel) cancellation.Cancel();
                    return Task.CompletedTask;
                },
                () => { order.Add("stop"); return Task.FromResult(stop); },
                _ =>
                {
                    order.Add("install"); if (installFailure) throw new IOException("導入失敗");
                    if (installState == "成功" && !wrongInstalledVersion) version = target.Version;
                    return Task.FromResult(new InstallResult("host", "install", installState, "fixture", installState == "成功" ? 0 : 3010));
                },
                () => { order.Add("restart"); return Task.FromResult(restart); },
                results.Add);
            var result = await SelfUpdateWorkflow.Run(plan, job, operations, cancellation.Token);
            if (corrupt || wrongCatalog || wrongRoot || readyFailure || wrongParent || cancel)
                check(!order.Contains("install") && !order.Contains("restart") && !order.Contains("stop") && result.State != "成功", name);
            else if (!stop)
                check(!order.Contains("install") && !order.Contains("restart") && result.State == "失敗", name);
            else if (installFailure || wrongInstalledVersion)
                check(order.IndexOf("stop") < order.IndexOf("install") && order.Contains("restart") && result.State == "失敗" && result.Restarted, name);
            else
                check(order.SequenceEqual(new[] { "parent", "ready", "parent", "stop", "install", "restart" }) &&
                    result.State == (restart ? installState : "要確認") && result.Restarted == restart &&
                    results.Count == 2 && results[0].Restarted == false && results[1] == result, name);
        }
        await Scenario("自己更新は再検証・準備承認・正常終了・導入・再起動の順序を守る");
        var savedSettings = Path.Combine(settings, "settings.json");
        var savedHistory = Path.Combine(settings, "history.json");
        File.WriteAllText(savedSettings, "isolated settings");
        File.WriteAllText(savedHistory, "isolated history");
        await Scenario("3成分版から訂正版への上書きで4成分版と再起動を確認", correction: true);
        check(File.ReadAllText(savedSettings) == "isolated settings" && File.ReadAllText(savedHistory) == "isolated history",
            "訂正版の自己更新試験で既存の設定と履歴を保持");
        await Scenario("正常終了拒否では導入・再起動を実行しない", stop: false);
        await Scenario("再検証hash不一致では本体を停止しない", corrupt: true);
        await Scenario("計画と台帳の不一致では本体を停止しない", wrongCatalog: true);
        await Scenario("準備完了の失敗では本体を停止しない", readyFailure: true);
        await Scenario("承認待ちの間に親が変わったら停止しない", wrongParent: true);
        await Scenario("正式導入先が変わったら停止しない", wrongRoot: true);
        await Scenario("開始承認前の取消は停止・導入をしない", cancel: true);
        await Scenario("導入例外でも既存本体の安全な再起動を試みる", installFailure: true);
        await Scenario("成功終了コードだけで版不一致を成功にしない", wrongInstalledVersion: true);
        await Scenario("3010は再起動待ちのまま記録しOSを再起動しない", installState: "再起動待ち");
        await Scenario("更新成功でも本体起動未確認は要確認にする", restart: false);
        await Scenario("検証済みファイルを実行終了まで固定して自己更新する", checkLocks: true);
        foreach (var invalid in new[] { NewPlan() with { SchemaVersion = 2 }, NewPlan() with { Id = "../bad" },
            NewPlan() with { ParentPid = 0 }, NewPlan() with { ParentStartUtcTicks = 0 }, NewPlan() with { Catalog = "../../installer.exe" },
            NewPlan() with { FromVersion = "0.1.1" }, NewPlan() with { Root = settings }, NewPlan() with { Root = "C:\\" } })
        {
            var job = Path.Combine(settings, "updates", invalid.Id);
            bool rejected = false; try { SelfUpdateFiles.Validate(invalid, job); } catch (IOException) { rejected = true; }
            check(rejected, "自己更新の形式・nonce・親識別・パス・版を検証");
        }
        var valid = NewPlan(); bool wrongJob = false;
        try { SelfUpdateFiles.Validate(valid, Path.Combine(settings, "updates", Guid.NewGuid().ToString("N"))); } catch (IOException) { wrongJob = true; }
        check(wrongJob, "別jobの計画を転用しない");
        var source = Path.Combine(fixtures, "clone-source"); var clone = Path.Combine(fixtures, "clone-job");
        Directory.CreateDirectory(Path.Combine(source, "maintenance", "nested"));
        File.WriteAllBytes(Path.Combine(source, "maintenance", "worker.dll"), bytes);
        File.WriteAllText(Path.Combine(source, "maintenance", "nested", "runtime.json"), "{}");
        await HostSelfUpdateService.CopyWorker(source, clone, default);
        check(File.ReadAllBytes(Path.Combine(clone, "worker", "worker.dll")).SequenceEqual(bytes) &&
            File.Exists(Path.Combine(clone, "worker", "nested", "runtime.json")), "更新プロセスの依存ファイルを導入先外へhash照合して複製");
        using var canceled = new CancellationTokenSource(); canceled.Cancel(); bool canceledCopy = false;
        try { await HostSelfUpdateService.CopyWorker(source, Path.Combine(fixtures, "canceled-clone"), canceled.Token); } catch (OperationCanceledException) { canceledCopy = true; }
        check(canceledCopy, "更新プロセスの準備にも取消を伝播");
        check(new HostSelfUpdateService(settings).BlockReason() != null, "開発プロセスは正式導入の本体を自己更新しない");
        var service = new HostSelfUpdateService(settings, Path.Combine(root, "KotorinToys.exe"));
        var receipt = new SelfUpdateResult(1, valid.Id, root, "0.1.0", "0.1.1", "成功", "test", true, 0, DateTimeOffset.UtcNow);
        SelfUpdateFiles.Write(Path.Combine(settings, "updates", "latest.json"), receipt);
        check(service.LastResult() == receipt, "次回起動時の更新結果を保存先から読める");
        SelfUpdateFiles.Write(Path.Combine(settings, "updates", "latest.json"), receipt with { Root = fixtures });
        check(service.LastResult() == null, "別配置の更新結果を表示しない");
    }

    static async Task InstallWithMissingChild(string root, string fixtures, LocalPackage package, byte[] bytes, Action<bool, string> check)
    {
        var legacyRoot = Path.Combine(root, "legacy");
        Directory.CreateDirectory(Path.Combine(legacyRoot, "catalog"));
        File.WriteAllText(Path.Combine(legacyRoot, "catalog", "tools.json"), """
            {"schemaVersion":2,"tools":[{"id":"script-sync","name":"ScriptSync","definition":"tools/ScriptSync/tool.json"}]}
            """);
        var manager = new ToolManager(legacyRoot);
        bool missingChild = false;
        try { manager.KnownTools(); }
        catch (DirectoryNotFoundException ex) { missingChild = ex.Message.Contains("ScriptSync", StringComparison.Ordinal); }
        check(missingChild, "旧版が失敗する子定義欠落を再現");
        var catalog = Path.Combine(fixtures, "host-only-packages.json");
        File.WriteAllText(catalog, JsonSerializer.Serialize(new PackageCatalog(1, "published", [package]), ToolCatalog.Json));
        File.WriteAllBytes(Path.Combine(fixtures, package.File), bytes);
        int launches = 0;
        var installer = new InstallerAdapter(manager, (_, args) =>
        {
            if (!args.Contains("/DIR=" + legacyRoot)) throw new IOException("正式導入先が維持されていません。");
            launches++;
            return Task.FromResult(0);
        }, _ => new("導入済み", package.Version, legacyRoot, Path.Combine(legacyRoot, "KotorinToys.exe")),
            Path.Combine(fixtures, "legacy-host-installer-logs"));
        var result = await installer.Install(HostProduct.Definition, catalog, legacyRoot);
        check(result.State == "成功" && launches == 1, "旧導入のScriptSync定義が欠けていても本体のインストーラーを実行できる");
    }
}
