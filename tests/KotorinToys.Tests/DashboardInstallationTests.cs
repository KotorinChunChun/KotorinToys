using KotorinToys;

internal static class DashboardInstallationTests
{
    static void Pump(Task task)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!task.IsCompleted && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(1); }
        if (!task.IsCompleted) throw new TimeoutException("メイン導入操作の試験が完了しません。");
        task.GetAwaiter().GetResult();
    }
    public static void Run(string root, Action<bool, string> check)
    {
        var tools = ToolCatalog.Load(root); var catalog = ReleaseDownloader.Load(root);
        var actual = tools.ToDictionary(t => t.Id, _ => new InstallationState("未導入", null, null, null));
        int requests = 0, advanced = 0; var notices = new List<string>();
        string? clipboard = null;
        bool clipboardBusy = false;
        var calls = new List<(string Id, string Operation, ReleaseCatalog? Catalog)>();
        var batches = new List<string[]>();
        TaskCompletionSource? gate = null;
        TaskCompletionSource<InstallResult[]>? worker = null;
        async Task<PublicRelease> Fetch(ToolDefinition tool, ReleasePackage? fallback, CancellationToken token)
        {
            requests++; if (gate != null) await gate.Task.WaitAsync(token);
            return new(fallback, fallback != null, false, "fixture");
        }
        using var form = new Dashboard(root, releaseCheck: Fetch, detectInstallation: t => actual[t.Id],
            showToolInstaller: (id, operation, releases) => calls.Add((id, operation, releases)),
            runUpdates: (targets, releases, _, _) =>
            {
                calls.Add((targets.Single().Id, "update", releases));
                return Task.FromResult<InstallResult[]>([new(targets.Single().Id, "update", "成功", "検証済み")]);
            },
            runInstalls: (targets, releases, _) =>
            {
                var ids = targets.Select(tool => tool.Id).ToArray();
                check(ids.SequenceEqual(releases.Packages.Select(p => p.Package.Id)), "インストール対象に対応する固定配布だけを渡す");
                batches.Add(ids);
                return worker?.Task ?? Task.FromResult(ids.Select(id => new InstallResult(id, "install", "成功", "検証済み")).ToArray());
            },
            showInstaller: (_, _) => advanced++, notify: notices.Add, fileExists: _ => true,
            copyToClipboard: value =>
            {
                if (clipboardBusy) throw new System.Runtime.InteropServices.ExternalException();
                clipboard = value;
            },
            executionCheck: (_, _) => Task.FromResult(new ToolState("停止中")));
        form.CreateControl(); form.PerformLayout();
        var grid = (DataGridView)form.Controls.Find("toolTable", true).Single();
        Pump(form.RefreshAll()); grid.CurrentCell = grid.Rows[0].Cells[0];
        check(form.Controls.Find("installSelected", true).Single().Enabled && !form.Controls.Find("updateSelected", true).Single().Enabled,
            "メインで未導入の公開製品はインストールだけ可能");
        grid.Rows[1].Selected = true;
        Pump(form.RefreshAll());
        check(grid.SelectedRows.Count == 2 && form.Controls.Find("installSelected", true).Single().Enabled &&
            !form.Controls.Find("start", true).Single().Enabled && !form.Controls.Find("uninstallSelected", true).Single().Enabled,
            "状態更新後も複数選択を保持し、単体操作を無効にする");
        worker = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var batch = form.OpenToolInstallation("install");
        var started = DateTime.UtcNow.AddSeconds(10);
        while (batches.Count == 0 && !batch.IsCompleted && DateTime.UtcNow < started) { Application.DoEvents(); Thread.Sleep(1); }
        check(batches.Count == 1 && batches[0].SequenceEqual(tools.Take(2).Select(t => t.Id)) && calls.Count == 0 && advanced == 0,
            "一覧から選んだ2件を導入画面を開かずまとめて渡す");
        var status = form.Controls.Find("toolUpdateStatus", true).Single();
        check(!batch.IsCompleted && grid.Enabled && !form.Controls.Find("installSelected", true).Single().Enabled &&
            status.Text.Contains("バックグラウンドでインストール中"), "処理中も一覧の選択を許可し、二重処理は無効にする");
        grid.CurrentCell = grid.Rows[2].Cells[0];
        Pump(form.OpenToolInstallation("install"));
        worker.SetResult([new(tools[0].Id, "install", "失敗", "終了コード：7"), new(tools[1].Id, "install", "成功", "検証済み")]);
        Pump(batch); worker = null;
        check(batches.Count == 1 && status.Text.Contains("失敗 1件 / 成功 1件") &&
            grid.Rows[0].Cells["detail"].ToolTipText.Contains("終了コード：7"), "個別の失敗理由と全体結果を一覧に表示する");
        var copy = (Button)form.Controls.Find("copyFailureLog", true).Single();
        var click = typeof(Control).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        grid.CurrentCell = grid.Rows[1].Cells[0];
        click.Invoke(copy, [EventArgs.Empty]);
        check(!copy.Enabled && clipboard == null, "成功した行からは失敗ログをコピーしない");
        grid.CurrentCell = grid.Rows[0].Cells[0];
        click.Invoke(copy, [EventArgs.Empty]);
        check(copy.Enabled && clipboard is { } text && text.Contains(tools[0].Name) && text.Contains("インストール 失敗") &&
            text.Contains("終了コード：7") && status.Text.Contains("失敗 1件"), "選択した失敗行では終了コードをコピーでき、一覧の結果も残る");
        clipboardBusy = true;
        click.Invoke(copy, [EventArgs.Empty]);
        check(notices.Last().Contains("クリップボードを使用できません"), "クリップボードが使用中なら再試行を案内する");
        clipboardBusy = false;
        grid.CurrentCell = grid.Rows[0].Cells[0];
        gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = form.OpenToolInstallation("install");
        Pump(form.OpenToolInstallation("install")); grid.CurrentCell = grid.Rows[1].Cells[0];
        gate.SetResult(); Pump(pending); gate = null;
        check(batches.Count == 2 && batches[1].SequenceEqual([tools[0].Id]) && calls.Count == 0 && advanced == 0,
            "インストールは通信中の選択変更・二重操作に影響されず元の1件へ進む");
        grid.CurrentCell = grid.Rows[0].Cells[0];
        actual[tools[0].Id] = new("導入済み", "0.0.1", null, "fixture.exe", "test-uninstaller.exe");
        Pump(form.RefreshAll());
        grid.Rows[1].Selected = true;
        check(!form.Controls.Find("installSelected", true).Single().Enabled, "導入済みと未導入の混在時は一括インストールを無効にする");
        Pump(form.OpenToolInstallation("install"));
        check(batches.Count == 2, "混在した選択を暗黙に更新または導入しない");
        grid.Rows[1].Selected = false;
        check(form.Controls.Find("updateSelected", true).Single().Enabled && form.Controls.Find("uninstallSelected", true).Single().Enabled,
            "導入済み・新公開版ありでアップデートと削除が有効");
        Pump(form.OpenToolInstallation("update"));
        check(calls.Count == 1 && calls[0].Operation == "update", "メインのアップデートは選択アプリを更新する");
        int before = requests;
        Pump(form.OpenToolInstallation("uninstall"));
        check(calls.Count == 2 && calls[1].Operation == "uninstall" && requests == before, "削除は公開版取得不要で選択製品の削除へ進む");
        actual[tools[0].Id] = actual[tools[0].Id] with { Uninstaller = null };
        Pump(form.OpenToolInstallation("uninstall"));
        check(calls.Count == 2 && !form.Controls.Find("uninstallSelected", true).Single().Enabled, "削除プログラムが消えた場合は実行前の再検出で中止");
        actual[tools[0].Id] = actual[tools[0].Id] with { Version = catalog.Packages[0].Package.Version };
        Pump(form.RefreshAll()); before = requests;
        Pump(form.OpenToolInstallation("update"));
        check(calls.Count == 2 && requests == before && !form.Controls.Find("updateSelected", true).Single().Enabled,
            "同版の無効ボタン相当の直接呼出しでも更新を開始しない");
        grid.CurrentCell = grid.Rows[3].Cells[0];
        Pump(form.OpenToolInstallation("install"));
        check(calls.Count == 2 && notices.Last().Contains("未公開") && grid.Rows[3].Cells["detail"].ToolTipText.Contains("未公開") == true, "未公開の導入拒否理由は通知と対象行の詳細で確認できる");
        Pump(form.OpenInstallation(false));
        check(advanced == 1 && calls.Count == 2, "詳細設定は単体操作と別の入口へ接続");
        var selected = form.Controls.Find("selectedActions", true).Single();
        var host = form.Controls.Find("hostActions", true).Single();
        check(new[] { "installSelected", "updateSelected", "uninstallSelected", "manual" }.All(name => form.Controls.Find(name, true).Single().Parent == selected) &&
            form.Controls.Find("advancedSettings", true).Single().Parent == host, "単体操作と本体の詳細設定は別行に配置");
        CheckBatchUpdates(root, tools, catalog, check);
        CheckWheel(check);

        var candidate = tools[0]; var fallback = catalog.Packages.Single(p => p.Package.Id == candidate.Id);
        var previous = new InstallationState("未導入", null, null, null); var operations = new List<string>(); int autoChecks = 0;
        var runningElsewhere = new ToolState("確認できない", 123, "別の配置", RunningExecutable: @"C:\開発\LiveTextMarker.exe");
        using var replace = new Dashboard(root, detectInstallation: _ => previous, executionCheck: (_, _) => Task.FromResult(runningElsewhere),
            releaseCheck: (_, package, _) => { autoChecks++; return Task.FromResult(new PublicRelease(package, package != null, false, "fixture")); },
            runInstalls: (targets, _, _) =>
            {
                operations.Add("install");
                return Task.FromResult<InstallResult[]>([new(targets.Single().Id, "install", "成功", "検証済み")]);
            },
            runUpdates: (targets, _, _, _) =>
            {
                operations.Add("update");
                return Task.FromResult<InstallResult[]>([new(targets.Single().Id, "update", "成功", "検証済み")]);
            }, notify: notices.Add, fileExists: _ => true);
        replace.CreateControl(); var replaceGrid = (DataGridView)replace.Controls.Find("toolTable", true).Single();
        replaceGrid.CurrentCell = replaceGrid.Rows[0].Cells[0];
        check(replace.Controls.Find("installSelected", true).Single().Enabled, "未確認の実行状態と公開版でも導入の自動確認を開始できる");
        Pump(replace.OpenToolInstallation("install"));
        check(autoChecks == tools.Length && operations.SequenceEqual(["install"]), "状態更新ボタンなしで別配置・未導入の公開版を自動確認する");
        previous = new("導入済み", "0.0.1", root, "fixture.exe");
        replace.ApplySnapshot(tools.Select(_ => previous).ToArray(), tools.Select(_ => runningElsewhere).ToArray(),
            tools.Select(_ => new PublicRelease(fallback, false, false, "未確認")).ToArray());
        Pump(replace.OpenToolInstallation("install"));
        check(operations.SequenceEqual(["install", "update"]), "外部から正式導入済みの場合は自動確認後に更新へ切り替える");
        previous = previous with { Version = fallback.Package.Version };
        Pump(replace.OpenToolInstallation("install"));
        check(operations.Count == 2 && notices.Last().Contains("新しい公開版"), "同じ版なら自動確認後も上書き更新しない");
    }

    static void CheckWheel(Action<bool, string> check)
    {
        using var grid = new SingleRowWheelGrid { Size = new(200, 120), AllowUserToAddRows = false };
        grid.Columns.Add("tool", "ツール");
        grid.Rows.Add(20);
        _ = grid.Handle;
        grid.Rows[1].Visible = false;
        grid.FirstDisplayedScrollingRowIndex = 0;
        var wheel = typeof(SingleRowWheelGrid).GetMethod("OnMouseWheel",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        void Scroll(int delta) => wheel.Invoke(grid, [new HandledMouseEventArgs(MouseButtons.None, 0, 10, 30, delta)]);
        Scroll(-60);
        check(grid.FirstDisplayedScrollingRowIndex == 0, "ホイールの半刻みだけでは行を動かさない");
        Scroll(-60);
        check(grid.FirstDisplayedScrollingRowIndex == 2, "ホイール1刻みで非表示行を飛ばして表示中の1行だけ進む");
        Scroll(120);
        check(grid.FirstDisplayedScrollingRowIndex == 0, "逆方向もホイール1刻みで1行戻る");
    }

    static void CheckBatchUpdates(string root, ToolDefinition[] tools, ReleaseCatalog catalog, Action<bool, string> check)
    {
        var actual = tools.Select(_ => new InstallationState("未導入", null, null, null)).ToArray();
        actual[0] = new("導入済み", "0.0.1", null, "fixture.exe");
        actual[1] = actual[0] with { Version = catalog.Packages.Single(p => p.Package.Id == tools[1].Id).Package.Version };
        actual[2] = actual[0];
        var batches = new List<string[]>();
        var notices = new List<string>();
        var installerDialogs = 0;
        var confirmations = new List<string>();
        string? clipboard = null;
        bool approve = false;
        using var form = new Dashboard(root,
            detectInstallation: tool => actual[Array.FindIndex(tools, t => t.Id == tool.Id)],
            releaseCheck: (_, package, _) => Task.FromResult(new PublicRelease(package, package != null, false, "fixture")),
            executionCheck: (_, _) => Task.FromResult(new ToolState("停止中")), fileExists: _ => true,
            showToolInstaller: (_, _, _) => installerDialogs++, notify: notices.Add,
            copyToClipboard: value => clipboard = value,
            confirmUpdates: message => { confirmations.Add(message); return approve; },
            runUpdates: (targets, _, _, _) =>
            {
                batches.Add(targets.Select(t => t.Id).ToArray());
                return Task.FromResult(targets.Reverse().Select(t => t.Id == tools[0].Id
                    ? new InstallResult(t.Id, "update", "失敗", "検証用終了コード：7")
                    : new InstallResult(t.Id, "update", "成功", "検証用更新完了")).ToArray());
            });
        form.CreateControl();
        Pump(form.RefreshAll());
        var grid = (DataGridView)form.Controls.Find("toolTable", true).Single();
        var update = form.Controls.Find("updateSelected", true).Single();
        var all = form.Controls.Find("updateAll", true).Single();
        var filter = (ComboBox)form.Controls.Find("viewFilter", true).Single();
        grid.CurrentCell = grid.Rows[0].Cells[0];
        grid.Rows[1].Selected = grid.Rows[3].Selected = true;
        check(update.Enabled && all.Enabled, "最新版・未導入が混在しても更新対象があれば操作可能");
        Pump(form.OpenToolInstallation("update"));
        check(batches.Count == 0 && confirmations.Count == 1, "一括確認を取り消すと更新を開始しない");
        approve = true;
        confirmations.Clear();
        Pump(form.OpenToolInstallation("update"));
        check(batches.Single().SequenceEqual([tools[0].Id]) && confirmations.Count == 1 &&
            confirmations[0].Contains(tools[0].Name) && !confirmations[0].Contains(tools[1].Name),
            "選択更新は最新版と未導入を除外し、実際の対象を1回だけ確認する");
        filter.SelectedIndex = 3;
        check(!grid.Rows[0].Visible && !grid.Rows[2].Visible, "すべて更新の試験で導入済み行を絞り込みから除外");
        Pump(form.UpdateTools(all: true));
        check(batches.Count == 2 && batches[1].SequenceEqual([tools[0].Id, tools[2].Id]) && confirmations.Count == 2 &&
            confirmations[1].Contains(tools[0].Name) && confirmations[1].Contains(tools[2].Name) && installerDialogs == 0 && notices.Count == 0,
            "すべて更新は表示条件に関わらず新しい公開版がある導入済みアプリだけを画面なしで順に処理");
        check(form.Controls.Find("toolUpdateStatus", true).Single().Text.Contains("失敗 1件 / 成功 1件") &&
            grid.Rows[0].Cells["detail"].ToolTipText.Contains("終了コード：7"), "結果件数と個別の失敗理由を一覧に表示");
        var status = (LinkLabel)form.Controls.Find("toolUpdateStatus", true).Single();
        var show = (Button)form.Controls.Find("showToolResults", true).Single();
        check(status.Text.Contains(tools[0].Name) && status.Links.Count > 0 && status.TabStop &&
            show.Text == "結果を見る" && grid.Rows[0].Cells["detail"] is DataGridViewLinkCell,
            "失敗したアプリ名とリンク、結果ボタン、詳細列のリンクで結果を案内");
        bool opened = false, firstFailure = false, successNoRetry = false;
        using var timer = new System.Windows.Forms.Timer { Interval = 60 };
        timer.Tick += (_, _) =>
        {
            if (Application.OpenForms.OfType<JobResultsForm>().FirstOrDefault() is not { } dialog) return;
            timer.Stop();
            try
            {
                opened = true;
                var rows = (DataGridView)dialog.Controls.Find("jobRows", true).Single();
                var reason = dialog.Controls.Find("jobReason", true).Single();
                var retry = (Button)dialog.Controls.Find("retryUpdate", true).Single();
                firstFailure = rows.RowCount == 2 && rows.CurrentRow?.Index == 0 && retry.Visible &&
                    reason.Text.Contains(tools[0].Name) && reason.Text.Contains("終了コード：7") &&
                    !dialog.Controls.Find("showJobLog", true).Single().Visible;
                ((Button)dialog.Controls.Find("copyJobLog", true).Single()).PerformClick();
                if (Environment.GetEnvironmentVariable("KOTORINTOYS_TEST_RESULTS_IMAGE") is { Length: > 0 } file)
                {
                    using var bitmap = new Bitmap(dialog.Width, dialog.Height);
                    dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, dialog.Size));
                    bitmap.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                }
                rows.CurrentCell = rows.Rows[1].Cells[0];
                successNoRetry = !retry.Visible && reason.Text.Contains("検証用更新完了");
                rows.CurrentCell = rows.Rows[0].Cells[0];
                retry.PerformClick();
            }
            finally { dialog.Close(); }
        };
        timer.Start();
        typeof(LinkLabel).GetMethod("OnLinkClicked", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(status, [new LinkLabelLinkClickedEventArgs(status.Links[0])]);
        var timeout = DateTime.UtcNow.AddSeconds(5);
        while (batches.Count < 3 && DateTime.UtcNow < timeout) { Application.DoEvents(); Thread.Sleep(10); }
        check(opened && firstFailure && successNoRetry && clipboard?.Contains("検証用終了コード：7") == true,
            "非表示の失敗をメッセージから開き、失敗を先頭に表示。詳細をコピーでき、成功行には再試行を表示しない");
        check(batches.Count == 3 && batches[2].SequenceEqual([tools[0].Id]) &&
            confirmations.Count == 2 && filter.SelectedIndex == 3, "失敗した1件だけ再確認して更新し、絞り込みを保持");
        clipboard = null;
        filter.SelectedIndex = 0;
        grid.CurrentCell = grid.Rows[0].Cells[0];
        grid.ClearSelection();
        grid.Rows[0].Selected = true;
        var copy = (Button)form.Controls.Find("copyFailureLog", true).Single();
        typeof(Control).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(copy, [EventArgs.Empty]);
        check(copy.Enabled && clipboard is { } text && text.Contains("アップデート 失敗") && text.Contains("検証用終了コード：7"),
            "アップデート後も失敗したアプリを選び直せば今回の理由をコピーできる");
    }
}
