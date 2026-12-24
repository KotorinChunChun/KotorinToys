using KotorinToys;

internal static class ToolUpdateTests
{
    public static async Task Run(string root, string fixtures, Action<bool, string> check)
    {
        var tool = ToolCatalog.Load(root).Single(t => t.Id == "smart-paste");
        var catalog = Path.Combine(fixtures, "installer", "packages.json");
        var registered = new InstallationState("導入済み", "0.1.3", "C:/専用導入先/SmartPaste", "C:/専用導入先/SmartPaste/SmartPaste.exe");
        int stops = 0, starts = 0, installs = 0;
        ToolState before = new("実行中", 42, LaunchOrigin: "host_via");
        ToolState stopped = new("停止中"), restarted = new("実行中");
        InstallResult outcome = new(tool.Id, "install", "成功", "導入照合済み");
        var coordinator = new ToolUpdateCoordinator(_ => registered, _ => Task.FromResult(before),
            _ => { stops++; return Task.FromResult(stopped); },
            (_, origin) => { starts++; check(origin == "host_via", "更新後は元の起動経路を渡す"); return Task.FromResult(restarted); },
            (_, _, directory) => { installs++; check(directory == registered.Directory, "更新は登録されたカスタム導入先を維持"); return Task.FromResult(outcome); });
        var results = await new InstallationQueue(new InstallerAdapter(new(root)), coordinator).Run([tool], "install", catalog);
        check(results.Single() is { State: "成功", NewInstallation: false } && stops == 1 && starts == 1 && installs == 1,
            "一括導入から正常停止・更新・起動復帰へ接続し、上書き時は自動起動を再提案しない");
        var initial = new ToolUpdateCoordinator(_ => new("未導入",null,null,null), _ => Task.FromResult(new ToolState("停止中")),
            _ => throw new Exception(), (_,_) => throw new Exception(), (_,_,_) => Task.FromResult(outcome));
        check((await initial.Run(tool,catalog)).NewInstallation, "新規導入の成功にだけ自動起動の提案を付ける");
        outcome=outcome with { State="失敗" };
        check(!(await initial.Run(tool,catalog)).NewInstallation, "失敗した導入は提案しない");
        outcome=outcome with { State="成功" };
        stopped = new("停止処理中");
        var result = await coordinator.Run(tool, catalog);
        check(result.State == "失敗" && installs == 1 && starts == 1, "停止未確認では導入・再起動をしない");
        stopped = new("停止中"); before = new("停止中");
        result = await coordinator.Run(tool, catalog);
        check(result.State == "成功" && starts == 1, "元が停止中なら更新後も停止を維持");
        before = new("実行中", 42, LaunchOrigin: "host_via");
        outcome = new(tool.Id, "install", "失敗", "模擬失敗");
        result = await coordinator.Run(tool, catalog);
        check(result.State == "失敗" && starts == 2 && result.Detail.Contains("復帰しました"), "更新失敗時も以前の起動状態を復帰");
        outcome = new(tool.Id, "install", "成功", "照合済み"); restarted = new("確認できない");
        result = await coordinator.Run(tool, catalog);
        check(result.State == "要確認", "更新成功でも再起動未確認を全件成功にしない");
        registered = registered with { Version = "9.0.0" };
        int previousInstalls = installs, previousStops = stops;
        result = await coordinator.Run(tool, catalog);
        check(result.State == "失敗" && installs == previousInstalls && stops == previousStops, "導入済みより古い版への変更を停止前に拒否");
        var freshOnly = await new InstallationQueue(new InstallerAdapter(new(root)), coordinator)
            .Run([tool], "install", catalog, newInstallationOnly: true);
        check(freshOnly.Single() is { State: "スキップ", Operation: "install" } &&
            installs == previousInstalls && stops == previousStops, "キュー待ち中に導入された製品を停止・上書きしない");
        var missing = ToolCatalog.Load(root).Single(t => t.Id == "ss-capture");
        result = await coordinator.Run(missing, catalog);
        check(result.State == "失敗" && result.Detail.Contains("配布台帳に対象製品がありません") && installs == previousInstalls && stops == previousStops,
            "ローカル台帳の対象欠落も日本語の理由で停止前に拒否する");

        var old = new ToolState("実行中", 123, LaunchOrigin: "standalone", RunningExecutable: "C:/debug/SmartPaste.exe", ProcessStartedAtUtc: DateTime.UtcNow);
        var fresh = new InstallationState("未導入", null, null, null);
        var after = new InstallationState("導入済み", "0.1.4", "C:/installed", "C:/installed/SmartPaste.exe");
        var events = new List<string>(); bool conflict = false, denyStop = false, failInstall = false;
        var replace = new ToolUpdateCoordinator(_ => fresh, _ => Task.FromResult(old), _ => throw new Exception("通常停止は使用しない"),
            (_, origin) => { events.Add("restart:" + origin); return Task.FromResult(new ToolState("実行中")); },
            (_, _, directory) => { events.Add("install:" + (directory ?? "default")); fresh = after; return Task.FromResult(new InstallResult(tool.Id, "install", failInstall ? "失敗" : "成功", "結果")); },
            stopExpected: (_, expected) => { events.Add("stop:" + expected.Pid); return Task.FromResult(new ToolState(denyStop ? "確認できない" : "停止中", Detail: "終了不可")); },
            preserveSidecars: (_, source, target) => { events.Add("data:" + source + "->" + target); if (conflict) throw new IOException("設定が異なります"); });
        result = await replace.Run(tool, catalog);
        check(result.State == "成功" && events.SequenceEqual(["stop:123", "install:default", "data:C:/debug/SmartPaste.exe->C:/installed/SmartPaste.exe", "restart:standalone"]),
            "別配置を照合して停止後、正式導入・設定保全・元経路で起動する");
        fresh = new("未導入", null, null, null); events.Clear(); conflict = true;
        result = await replace.Run(tool, catalog);
        check(result.State == "要確認" && result.Detail.Contains("設定が異なります") && !events.Any(e => e.StartsWith("restart:")),
            "設定競合時は両方を保持して新アプリを自動起動しない");
        fresh = new("未導入", null, null, null); events.Clear(); conflict = false; denyStop = true;
        result = await replace.Run(tool, catalog);
        check(result.State == "失敗" && events.SequenceEqual(["stop:123"]) && result.Detail.Contains("終了不可"), "正常終了できない場合は導入しない");
        fresh = new("未導入", null, null, null); events.Clear(); denyStop = false; failInstall = true;
        result = await replace.Run(tool, catalog);
        check(result.State == "失敗" && !events.Any(e => e.StartsWith("restart:")) && result.Detail.Contains("元アプリは停止したまま"),
            "別配置の導入失敗時は別製品を自動起動しない");

        var published = InstallerAdapter.Load(catalog).Packages.Single(p => p.Id == tool.Id).Version;
        registered = registered with { Version = published };
        result = await coordinator.Run(tool, catalog, updateOnly: true);
        check(result.State == "スキップ" && installs == previousInstalls && stops == previousStops,
            "取得中に最新版になった製品は停止や再インストールをせずスキップ");
        registered = new("未導入", null, null, null);
        result = await coordinator.Run(tool, catalog, updateOnly: true);
        check(result.State == "失敗" && installs == previousInstalls && stops == previousStops,
            "取得中に削除された製品はアップデートから新規導入しない");
        registered = new("導入済み", "0.0.1", "C:/installed", "C:/installed/SmartPaste.exe");
        restarted = new("実行中");
        int previousStarts = starts;
        result = await coordinator.Run(tool with { Capabilities = ["status", "show", "stop", "start"] }, catalog, updateOnly: true);
        check(result.State == "成功" && installs == previousInstalls + 1 && starts == previousStarts + 1,
            "更新前に起動していた画面表示型のアプリは通常起動で復帰する");
        result = await coordinator.Run(tool with { Capabilities = ["status", "stop"] }, catalog, updateOnly: true);
        check(result.State == "要確認" && starts == previousStarts + 1 && result.Detail.Contains("手動で起動"),
            "起動能力のないアプリには未対応の起動引数を送らない");

        var observations = new Queue<ToolState>([new("起動処理中", 42), before, before, new("停止中")]);
        events.Clear();
        var delayed = new ToolUpdateCoordinator(_ => registered, _ => Task.FromResult(observations.Dequeue()),
            _ => throw new Exception("正常終了は照合したプロセスだけに要求する"),
            (_, _) => { events.Add("restart"); return Task.FromResult(restarted); },
            (_, _, _) => { events.Add("install"); return Task.FromResult(outcome); },
            stopExpected: (_, expected) => { events.Add("stop:" + expected.Pid); return Task.FromResult(new ToolState("停止処理中", 42)); },
            wait: () => Task.CompletedTask);
        result = await delayed.Run(tool with { Capabilities = ["status", "stop", "silent-start"] }, catalog, updateOnly: true);
        check(result.State == "成功" && observations.Count == 0 && events.SequenceEqual(["stop:42", "install", "restart"]),
            "バックグラウンド更新は準備を待ち、終了要求1回と停止確認の後だけ導入し、元のアプリを1回起動する");
        foreach (var uncertain in new[] { "失敗", "要確認", "再起動待ち" })
        {
            var installed = registered;
            var unsafeStart = new ToolUpdateCoordinator(_ => installed, _ => Task.FromResult(before), _ => Task.FromResult(new ToolState("停止中")),
                (_, _) => throw new Exception("不確かな更新後に起動してはいけません"),
                (_, _, _) => { installed = registered with { Version = published }; return Task.FromResult(outcome with { State = uncertain }); });
            result = await unsafeStart.Run(tool, catalog);
            check(result.State == uncertain && !result.Detail.Contains("再起動失敗") && result.Detail.Contains("しません"),
                "導入状態が不明なら復帰を試みない：" + uncertain);
        }

        events.Clear();
        var exception = new ToolUpdateCoordinator(_ => registered, _ => Task.FromResult(before),
            _ => Task.FromResult(new ToolState("停止中")),
            (_, origin) => { events.Add(origin); return Task.FromResult(restarted); },
            (_, _, _) => throw new IOException("導入時の例外"));
        result = await exception.Run(tool, catalog);
        check(result.State == "失敗" && result.Detail.Contains("導入時の例外") && events.SequenceEqual([before.LaunchOrigin]),
            "停止後に導入処理が例外で終わっても、元の登録を確認して一度だけ起動経路を復元");
    }
}
