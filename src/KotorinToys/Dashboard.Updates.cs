namespace KotorinToys;

internal sealed partial class Dashboard
{
    ActionAvailability UpdateAvailability(int[] selected, bool all)
    {
        if (busy || refreshingCatalog || BackgroundToolJobBusy) return ActionAvailability.Deny("処理中です。完了するまでお待ちください。");
        if (checkingReleases) return ActionAvailability.Deny("公開版を確認しています。");
        if (all)
            return Enumerable.Range(0, tools.Length).Any(i => MsixPolicy.Installed(installations[i]) && ToolActionPolicy.InstallEntry(tools[i]).Enabled)
                ? ActionAvailability.Allow("導入済みアプリの公開版を確認し、更新があるアプリを順にアップデートします。")
                : ActionAvailability.Deny("本体から更新できる導入済みアプリがありません。");
        if (selected.Length <= 1) return Availability(selected.Length == 1 ? selected[0] : -1, "update");
        return selected.Any(i => Availability(i, "update").Enabled)
            ? ActionAvailability.Allow("選択したアプリのうち、更新があるアプリを順にアップデートします。")
            : ActionAvailability.Deny("選択したアプリにアップデートできる公開版がありません。");
    }

    internal async Task UpdateTools(bool all, bool notifyWhenHidden = false, string? retryId = null)
    {
        if (UiClosed) return;
        var selected = retryId != null ? Enumerable.Range(0, tools.Length).Where(i => tools[i].Id == retryId).ToArray()
            : all ? Enumerable.Range(0, tools.Length).ToArray() : SelectedRows();
        if (retryId != null)
        {
            if (selected.Length != 1 || BackgroundToolJobBusy || checkingReleases || busy || refreshingCatalog)
            { notify("現在は再試行できません。処理が終わってからもう一度お試しください。"); return; }
        }
        else if (!UpdateAvailability(selected, all).Enabled) return;
        if (!TryBeginOperation()) return;
        preparingToolUpdates = true;
        SetUpdateStatus("更新を確認しています…");
        try
        {
            await RefreshReleases();
            // 処理開始前の定期確認は結果を反映しないため、完了を待って取得し直す。
            if (stateRefresh is { IsCompleted: false } pending) await pending;
            await RefreshStates(true);
            if (UiClosed) return;
            if (stateError != null) { ShowToolJobResults([new("", "update", "失敗", stateError)], "update"); return; }

            var targets = new List<ToolDefinition>();
            var results = new List<InstallResult>();
            foreach (int i in selected)
            {
                var tool = tools[i];
                if (!MsixPolicy.Installed(installations[i]) || !ToolActionPolicy.InstallEntry(tool).Enabled) continue;
                if (!releases[i].Confirmed || releases[i].Package == null)
                {
                    results.Add(new(tool.Id, "update", "確認不可", ReleaseProblems.Explanation(releases[i])));
                    continue;
                }
                if (!ToolVersionView.Create(installations[i], releases[i]).CanUpdate) continue;
                var rule = Availability(i, "update", duringOperation: true);
                operationErrors.Remove(tool.Id);
                updateResults.Remove(tool.Id);
                if (rule.Enabled) targets.Add(tool);
                else results.Add(new(tool.Id, "update", "未実行", rule.Reason));
            }
            if (targets.Count == 0 && results.Count == 0)
            {
                SetUpdateStatus("アップデートはありません。");
                return;
            }

            if (targets.Count > 0)
            {
                var catalog = new ReleaseCatalog(1, ConfirmedCatalog()!.Packages
                    .Where(item => targets.Any(tool => tool.Id == item.Package.Id)).ToArray());
                if (all || selected.Length > 1)
                {
                    var lines = targets.Select(tool =>
                    {
                        var index = Array.FindIndex(tools, candidate => candidate.Id == tool.Id);
                        var item = catalog.Packages.Single(package => package.Package.Id == tool.Id);
                        var resume = states[index].State == "実行中" ? "　（更新後に再起動）" : "";
                        return $"{tool.Name}　{installations[index].Version} → {ReleaseDisplay.Version(item)}{resume}";
                    });
                    if (!confirmUpdates(string.Join("\n", lines) + "\n\nまとめてアップデートしますか？\nKotorinToysを終了しても処理は続きます。"))
                    {
                        SetUpdateStatus("アップデートを取り消しました。");
                        return;
                    }
                    if (UiClosed) return;
                }
                SetUpdateStatus($"バックグラウンドで更新中　{targets.Count}件");
                await RunToolJob("update", targets, catalog, results);
            }
            if (UiClosed) return;
            ShowToolJobResults(results, "update");
            await RefreshStates(true);
        }
        catch (Exception ex) { if (!UiClosed) ShowToolJobResults([new("", "update", "失敗", ex.Message)], "update"); }
        finally
        {
            preparingToolUpdates = false;
            if (!UiClosed) UpdateDetails();
            EndOperation();
            if (notifyWhenHidden && !UiClosed && !Visible) notify(updateStatus.Text);
        }
    }

    async Task RunToolJob(string operation, List<ToolDefinition> targets, ReleaseCatalog catalog, List<InstallResult> results)
    {
        bool running = true;
        var progress = new Progress<InstallResult>(result =>
        {
            if (UiClosed || !running || result.State != "処理中") return;
            int index = targets.FindIndex(t => t.Id == result.Id);
            if (index >= 0)
                SetUpdateStatus($"{JobLabel(operation)}中　{index + 1}/{targets.Count}　{targets[index].Name}　{result.Detail}");
        });
        var run = operation == "install" ? runInstalls : runUpdates;
        InstallResult[] completed;
        try { completed = await run(targets, catalog, progress, lifetime.Token); }
        finally { running = false; }
        results.AddRange(completed);
        // 次回の自動確認で、実行前に判明した確認不可・未実行の理由を消さない。
        if (updateSettings != null && ToolUpdateJob.Latest(updateSettings) is { Finished: true } report &&
            report.Results.SequenceEqual(completed)) restoredUpdate = report;
    }

    void RestoreBackgroundJob()
    {
        if (updateSettings == null || installingTools) return;
        var report = ToolUpdateJob.Latest(updateSettings);
        if (report == null) return;
        bool interrupted = !report.Finished && !BackgroundToolJobBusy;
        if (!interrupted && (report.Id, report.Finished) == (restoredUpdate?.Id, restoredUpdate?.Finished)) return;
        if (interrupted)
        {
            ShowToolJobResults([new("", report.Operation, "中断", "処理が中断されました。導入版を確認してから再試行してください。")], report.Operation);
            return;
        }
        restoredUpdate = report;
        if (report.Finished)
        {
            ShowToolJobResults(report.Results, report.Operation);
            UpdateDetails();
        }
        else SetUpdateStatus("バックグラウンドで" + JobLabel(report.Operation) + "中");
    }

    static string JobLabel(string operation) => operation == "install" ? "インストール" : "アップデート";

    string ResultName(string id) => tools.FirstOrDefault(t => t.Id == id)?.Name ?? (string.IsNullOrEmpty(id) ? "全体" : id);

    void ShowToolJobResults(IReadOnlyList<InstallResult> results, string operation)
    {
        if (results.Count == 0) { SetUpdateStatus("対象のアプリはありません。"); return; }
        foreach (var result in results) updateResults[result.Id] = result;
        lastResults = results.OrderBy(JobResultsForm.Priority).ToArray();
        var counts = string.Join(" / ", lastResults.GroupBy(r => r.State).Select(group => $"{group.Key} {group.Count()}件"));
        var attention = lastResults.Where(r => JobResultsForm.Priority(r) < 2).ToArray();
        var first = attention.Length == 0 ? "" : "　" + ResultName(attention[0].Id) +
            (attention.Length > 1 ? $" ほか{attention.Length - 1}件" : "");
        SetUpdateStatus(JobLabel(operation) + "終了　" + counts + first, true);
        if (operation == "install") startupOffer.Offer(startupCoordinator, tools, results);
    }

    void SetUpdateStatus(string text, bool link = false)
    {
        startupOffer.ClearOffer();
        updateStatus.Text = text;
        updateStatus.LinkArea = new LinkArea(0, link ? -1 : 0);
        updateStatus.TabStop = link;
        updateStatus.AccessibleName = link ? text + "。結果を見る" : text;
        showResults.Text = link ? "結果を見る" : "前回の結果";
        showResults.Visible = lastResults.Length > 0;
        tooltips.SetToolTip(updateStatus, link ? "アプリ別の理由と次の操作を表示します。" : text);
        updateStatus.ForeColor = SystemColors.ControlText;
        updateStatus.LinkColor = SystemInformation.HighContrast ? SystemColors.HotTrack :
            lastResults.FirstOrDefault() is { } head && JobResultsForm.Priority(head) < 2 ? Color.Firebrick : Color.DarkGreen;
        updateStatus.Visible = true;
        updateStatusActions.Visible = true;
        UpdateFailureLogAction();
    }

    async void OpenJobResults(InstallResult? selected = null)
    {
        if (UiClosed) return;
        var rows = selected == null || lastResults.Contains(selected) ? lastResults : [selected];
        if (rows.Length == 0) return;
        using var form = new JobResultsForm(JobLabel(rows[0].Operation), rows, ResultName, selected,
            CopyResultLog, !busy && !refreshingCatalog && !BackgroundToolJobBusy && !checkingReleases);
        if (form.ShowDialog(this) == DialogResult.Retry && form.RetryId is { } id && !UiClosed)
            await UpdateTools(false, retryId: id);
    }
}
