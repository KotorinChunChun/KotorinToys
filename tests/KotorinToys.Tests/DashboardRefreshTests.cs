using KotorinToys;

internal static class DashboardRefreshTests
{
    static void Pump(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!task.IsCompleted && DateTime.UtcNow < deadline) { Application.DoEvents(); Thread.Sleep(1); }
        if (!task.IsCompleted) throw new TimeoutException("更新画面の試験が完了しません。");
        task.GetAwaiter().GetResult();
    }

    public static void Run(string root, Action<bool, string> check)
    {
        var tools = ToolCatalog.Load(root); int requests = 0, dialogs = 0;
        bool failure = false, newer = true;
        string? selected = null; ReleaseCatalog? offered = null;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<PublicRelease> Fetch(ToolDefinition tool, ReleasePackage? fallback, CancellationToken token)
        {
            requests++; await gate.Task.WaitAsync(token);
            if (failure) throw new IOException("照合失敗の注入");
            if (fallback is null) return new(null, false, false, "未公開");
            return new(newer ? new(fallback.Package with { Version = "9.0.0", File = tool.Name + "-9.0.0-setup.exe" }, fallback.Length) : fallback,
                true, false, "最新照合");
        }
        using var form = new Dashboard(root, releaseCheck: Fetch,
            showToolInstaller: (_, _, _) => throw new InvalidOperationException("更新画面を開きました。"),
            runUpdates: (targets, catalog, _, _) =>
            {
                dialogs++; selected = targets.Single().Id; offered = catalog;
                return Task.FromResult<InstallResult[]>([new(selected, "update", "成功", "検証済み")]);
            },
            detectInstallation: tool => new("導入済み", tool.Version, null, "fixture.exe"), notify: _ => { }, fileExists: _ => true,
            executionCheck: (_, _) => Task.FromResult(new ToolState("停止中")));
        form.CreateControl(); form.PerformLayout();
        var grid = (DataGridView)form.Controls.Find("toolTable", true).Single();
        var selectedRow = form.Controls.Find("selectedActions", true).Single();
        var hostRow = form.Controls.Find("hostActions", true).Single();
        var update = (Button)form.Controls.Find("updateSelected", true).Single();
        check(form.Controls.Find("start", true).Single().Text == "起動 / 設定を開く" && form.Controls.Find("stop", true).Single().Text == "停止させる" &&
            form.Controls.Find("manual", true).Single().Text == "使い方を開く" && update.Text == "アップデート", "選択ツールの操作名を追加依頼どおり変更");
        check(!selectedRow.Controls.Cast<Control>().Concat(hostRow.Controls.Cast<Control>()).Any(c => c.Text == "公開版を確認"), "独立した公開版確認ボタンを削除");
        var updateAll = form.Controls.Find("updateAll", true).Single();
        check(form.Controls.Find("refresh", true).Length == 0 && updateAll.Text == "すべてのツールをアップデート",
            "手動の状態更新ボタンを削除し、一括アップデートの操作名を表示");
        check(form.Controls.Find("start", true).Single().Parent == selectedRow && update.Parent == selectedRow &&
            updateAll.Parent == hostRow && selectedRow.Bottom <= hostRow.Top, "選択アプリ操作と本体全体操作は別行");
        grid.CurrentCell = grid.Rows[1].Cells[0];
        check(!update.Enabled, "公開版未照合のアップデートは無効");
        var first = form.RefreshReleases(); var second = form.RefreshReleases();
        check(ReferenceEquals(first, second) && requests == tools.Length, "同時の公開照合要求を一つの通信へ集約");
        gate.SetResult(); Pump(first);
        Pump(form.RefreshAll());
        gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int before = requests;
        var updating = form.OpenInstallation(true);
        check(!selectedRow.Enabled && !hostRow.Enabled, "更新処理中は選択操作と本体操作の両方を抑止");
        var duplicate = form.OpenInstallation(true);
        check(duplicate.IsCompletedSuccessfully && requests == before + tools.Length && dialogs == 0, "処理中の再操作で照合と更新を重複しない");
        grid.CurrentCell = grid.Rows[2].Cells[0]; // 通信中の選択変更を模擬。
        gate.SetResult(); Pump(updating);
        check(requests == before + tools.Length && dialogs == 1, "更新は公開情報を再取得してから画面を開かずに実行する");
        check(selected == tools[1].Id && offered?.Packages.Single(p => p.Package.Id == selected).Package.Version == "9.0.0", "途中で行を変えても押した製品の最新台帳を渡す");
        check(selectedRow.Enabled && hostRow.Enabled, "更新処理後に両操作行を復旧");
        newer = false; grid.CurrentCell = grid.Rows[1].Cells[0];
        Pump(form.OpenInstallation(true));
        check(dialogs == 1 && !update.Enabled, "同じ公開版なら導入せずアップデートを無効にする");
        newer = true; Pump(form.RefreshAll());
        failure = true;
        Pump(form.OpenInstallation(true));
        check(dialogs == 1 && grid.Rows[1].Cells["update"].Value?.ToString() == "未対応", "照合例外時に古い確認済み情報で更新しない");
        check(grid.Rows[1].Cells["detail"].ToolTipText.Contains("照合失敗の注入") == true, "下部表示を削除しても公開照合の具体的な失敗を表へ残す");
        check(selectedRow.Enabled && hostRow.Enabled && !update.Enabled, "照合失敗後はアップデートを無効にし状態更新で再確認できる");
        failure = false; before = requests;
        Pump(form.RefreshAll());
        check(requests == before + tools.Length, "状態更新にも公開版の再取得を含む");
        CheckClosingDuringRefresh(root, tools.Length, check);
        CheckVisibleRefresh(root, tools.Length, check);
        CheckDisplayStates(root, check);
        RepositoryButtonTests.Run(root, check);
    }

    static void CheckDisplayStates(string root, Action<bool, string> check)
    {
        var manager = new ToolManager(root);
        var id = "idle-" + Guid.NewGuid().ToString("N");
        var absent = new ToolDefinition(id, id, id + ".exe", "README.md");
        var missing = new InstallationState("導入済み", "1.0.0", root, Path.Combine(root, id + ".exe"));
        var stopped = manager.DisplayStates([absent], [missing], default);
        check(stopped.IsCompletedSuccessfully && stopped.Result.Single() is { State: "停止中", Detail: "実行ファイルがありません。" },
            "プロセスと管理窓口がない場合は接続待ちせず停止中を返す");

        // 実行名が異なる開発版も、管理窓口があるときは従来どおり実行先を検証する。
        using var control = new Control();
        using var endpoint = new KotorinToys.Integration.ManagementEndpoint(id, control, () => { }, () => { });
        var running = missing with { Executable = Environment.ProcessPath };
        var active = manager.DisplayStates([absent], [running], default);
        Pump(active);
        check(active.Result.Single() is { State: "実行中" } state && state.Pid == Environment.ProcessId,
            "同名プロセスがあれば管理窓口と実行先を照合する");
        var deadline = DateTime.UtcNow.AddSeconds(3);
        Task<ToolState[]> other;
        do
        {
            Application.DoEvents();
            Thread.Sleep(10);
            other = manager.DisplayStates([absent], [missing], default);
            Pump(other);
        } while (other.Result.Single().State == "停止中" && DateTime.UtcNow < deadline);
        check(other.Result.Single() is { State: "確認できない", RunningExecutable: not null } alternate &&
            alternate.Pid == Environment.ProcessId && alternate.ExpectedExecutable == missing.Executable,
            "同名プロセスがなくても別配置で応答するアプリを停止中と誤認しない");
    }

    static void CheckVisibleRefresh(string root, int toolCount, Action<bool, string> check)
    {
        var clock = new RefreshClock();
        int requests = 0, probes = 0;
        using var form = new Dashboard(root, refreshClock: clock,
            detectInstallation: _ => new("未導入", null, null, null),
            executionCheck: (_, _) => { probes++; return Task.FromResult(new ToolState("停止中")); },
            releaseCheck: (_, package, _) =>
            {
                requests++;
                return Task.FromResult(new PublicRelease(package, package != null, false, "検証用"));
            },
            runUpdates: (_, _, _, _) => Task.FromResult<InstallResult[]>([]));

        form.StartMonitoring();
        Pump(form.RefreshDisplayedList());
        check(!form.Monitoring && probes == 0 && requests == 0, "トレイ起動では定期監視も公開照合も開始しない");
        form.Show();
        check(form.Monitoring && probes == toolCount && requests == toolCount, "初回表示で監視を開始し公開情報と端末状態を一度取得");
        clock.Advance(TimeSpan.FromMinutes(9));
        Pump(form.RefreshDisplayedList());
        check(probes == 2 * toolCount && requests == toolCount, "表示中の定期確認は端末状態だけ更新");
        form.Hide();
        Pump(form.RefreshDisplayedList());
        check(!form.Monitoring && probes == 2 * toolCount, "格納後は遅れて届いたタイマーでも照合しない");
        form.Show();
        check(form.Monitoring && probes == 3 * toolCount && requests == toolCount, "10分以内に開き直すと即時に端末状態だけ再確認");
        clock.Advance(TimeSpan.FromMinutes(1));
        Pump(form.RefreshVisibleDashboard());
        Pump(form.RefreshVisibleDashboard());
        check(requests == 2 * toolCount, "表示中は10分経過後に一度だけ情報を取得する");
        form.Hide();
        clock.Advance(TimeSpan.FromHours(1));
        Pump(form.RefreshVisibleDashboard());
        check(requests == 2 * toolCount, "トレイ格納中は間隔を過ぎても通信しない");
        form.Show();
        check(requests == 3 * toolCount, "間隔を過ぎてトレイから開いたときに情報を取得する");
    }

    sealed class RefreshClock : TimeProvider
    {
        long timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => timestamp;
        public void Advance(TimeSpan elapsed) => timestamp += elapsed.Ticks;
    }

    static void CheckClosingDuringRefresh(string root, int toolCount, Action<bool, string> check)
    {
        int started = 0, canceled = 0;
        async Task<PublicRelease> Wait(ToolDefinition tool, ReleasePackage? fallback, CancellationToken token)
        {
            started++;
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { if (token.IsCancellationRequested) canceled++; }
            return new(fallback, false, false, "待機終了");
        }
        using var closing = new Dashboard(root, releaseCheck: Wait);
        var pending = closing.RefreshReleases();
        closing.Dispose(); Pump(pending);
        check(started == toolCount && canceled == toolCount && closing.IsDisposed, "画面破棄で全照合を中止し破棄済み画面を更新しない");
        Pump(closing.RefreshReleases()); Pump(closing.RefreshAll());
        check(started == toolCount, "破棄後の更新要求は新しい通信を開始しない");
    }
}
