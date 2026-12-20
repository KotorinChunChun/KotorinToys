namespace KotorinToys;

internal sealed partial class Dashboard
{
    internal void ApplySnapshot(InstallationState[] actual, ToolState[] execution, PublicRelease[] published)
    {
        if (UiClosed) return;
        if (actual.Length != tools.Length || execution.Length != tools.Length || published.Length != tools.Length) throw new ArgumentException("状態件数が一致しません。");
        installations = actual; states = execution; releases = published;
        for (int i = 0; i < tools.Length; i++)
        {
            var version = ToolVersionView.Create(actual[i], published[i]); var row = RowFor(i);
            row.Cells["installed"].Value = version.Installed;
            row.Cells["update"].Value = DashboardText.Update(tools[i], actual[i], published[i]);
            row.Cells["update"].ToolTipText = version.Published + "\n" + version.Update + "\n" + ReleaseProblems.Explanation(published[i]);
            row.Cells["state"].Value = actual[i].State == "未導入" ? "-" :
                execution[i] is { State: "実行中", IsAdministrator: true } ? "管理者として実行中" : execution[i].State;
        }
        UpdateDetails(); ApplyView(); UpdateActions();
    }
    void UpdateDetails()
    {
        if (UiClosed) return;
        var issue = string.Join("\n", new[] { catalogError, stateError }.Where(text => !string.IsNullOrWhiteSpace(text)));
        grid.AccessibleDescription = string.IsNullOrEmpty(issue)
            ? tools.Length == 0 ? "登録ツールなし（configで一覧が空に設定されています）" : "Ctrlキーで個別に、Shiftキーで範囲を複数選択できます。"
            : issue;
        tooltips.SetToolTip(viewCount, string.IsNullOrEmpty(issue) ? "一覧は表示中に10分おきに確認します。" : issue);
        for (int i = 0; i < tools.Length; i++)
        {
            var row = RowFor(i);
            var updateResult = updateResults.GetValueOrDefault(tools[i].Id);
            var detailCell = row.Cells["detail"];
            if (FailureAt(i) != null && detailCell is not DataGridViewLinkCell)
                row.Cells["detail"] = new DataGridViewLinkCell { TrackVisitedState = false };
            else if (FailureAt(i) == null && detailCell is DataGridViewLinkCell)
                row.Cells["detail"] = new DataGridViewTextBoxCell();
            row.Cells["startup"].Value = installations[i].State == "未導入" ? "-" : startupSnapshots[i].Text;
            row.Cells["startup"].ToolTipText = startupSnapshots[i].Detail;
            var texts = new[] { states[i].Detail, installations[i].State != "導入済み" ? installations[i].Detail : null,
                !releases[i].Confirmed || releases[i].Package == null ? ReleaseProblems.Explanation(releases[i]) : null,
                startupSnapshots[i].NeedsAttention ? startupSnapshots[i].Detail : null,
                operationErrors.GetValueOrDefault(tools[i].Id),
                updateResult == null ? null : $"{JobLabel(updateResult.Operation)} {updateResult.State}　{updateResult.Detail}", issue };
            var detail = string.Join("\n", texts.Append(DashboardText.Advice(tools[i], installations[i], states[i], releases[i])).Where(text => !string.IsNullOrWhiteSpace(text)).Distinct());
            row.Cells["detail"].Value = DashboardText.Detail(tools[i], installations[i], states[i], releases[i], startupSnapshots[i], operationErrors.GetValueOrDefault(tools[i].Id), catalogError, stateError);
            if (installations[i].State == "未導入")
            {
                if (row.Cells["detail"] is DataGridViewButtonCell) row.Cells["detail"] = new DataGridViewTextBoxCell();
                row.Cells["update"].Value = row.Cells["state"].Value = row.Cells["startup"].Value = row.Cells["detail"].Value = "-";
                if (updateResult is { Operation: "install", State: not ("成功" or "スキップ") })
                    row.Cells["detail"].Value = "インストール " + updateResult.State;
                row.Cells["detail"].ToolTipText = "未導入です。インストール可否はボタンにカーソルを合わせて確認できます。";
                row.Cells["startup"].ToolTipText = "導入後に設定できます。";
                row.Cells["detail"].ToolTipText += "\n" + detail;
                continue;
            }
            if (updateResult is { State: not ("成功" or "スキップ") }) row.Cells["detail"].Value = JobLabel(updateResult.Operation) + " " + updateResult.State;
            row.Cells["detail"].ToolTipText = detail;
            var locationRule = locations.Running(states[i]);
            bool location = locationRule.Enabled && row.Cells["detail"].Value?.ToString() == "別配置で実行中";
            if (location && row.Cells["detail"] is not DataGridViewButtonCell)
                row.Cells["detail"] = new DataGridViewButtonCell { FlatStyle = FlatStyle.Standard, Value = row.Cells["detail"].Value, ToolTipText = detail };
            else if (!location && row.Cells["detail"] is DataGridViewButtonCell)
                row.Cells["detail"] = new DataGridViewTextBoxCell { Value = row.Cells["detail"].Value, ToolTipText = detail };
            if (location) row.Cells["detail"].ToolTipText = locationRule.Reason + "\n詳細を読むには右クリックしてください。\n" + detail;
            else if (states[i].RunningExecutable != null) row.Cells["detail"].ToolTipText += "\n" + locationRule.Reason;
        }
    }
    void ShowOperationFailure(string message, string? toolId = null)
    {
        if (IsDisposed) return;
        if (toolId != null) operationErrors[toolId] = message;
        UpdateDetails(); notify(message);
    }
    void UpdateActions()
    {
        if (UiClosed) return;
        grid.Enabled = !busy && !refreshingCatalog;
        actions.AccessibleDescription = hostActions.AccessibleDescription = busy || refreshingCatalog ? "処理中です。完了するまでお待ちください。" : null;
        var selected = SelectedRows();
        int i = selected.Length == 1 ? selected[0] : -1;
        ActionAvailability SingleAction(string operation) => selected.Length > 1
            ? ActionAvailability.Deny("この操作はアプリを1件だけ選択してください。") : Availability(i, operation);
        var repository = i >= 0 && i < tools.Length ? ToolRepository.Find(tools[i]) : null;
        ActionHints.Apply(github, busy || refreshingCatalog || BackgroundToolJobBusy ? ActionAvailability.Deny("処理中です。完了するまでお待ちください。") :
            selected.Length > 1 ? ActionAvailability.Deny("この操作はアプリを1件だけ選択してください。") :
            repository != null ? ActionAvailability.Allow(repository.AbsoluteUri) : ActionAvailability.Deny("GitHub公開先が未設定、またはツールが未選択です。"), tooltips);
        foreach (var name in new[] { "start", "startadmin", "stop", "manual" })
            if (actions.Controls.Find(name, false).SingleOrDefault() is Button button)
                ActionHints.Apply(button, SingleAction(name), tooltips);
        bool repair = i >= 0 && i < installations.Length && installations[i].State == "修復が必要";
        install.Text = repair ? "修復" : "インストール";
        var installRule = i < 0 || i >= tools.Length ? ActionAvailability.Deny("先に対象アプリを選択してください。") :
            TranscriptionDistribution.Supports(tools[i]) && MsixPolicy.Installed(installations[i])
                ? ActionAvailability.Deny("TranscriptionServerは導入済みです。「アップデート」を確認してください。") :
            repair ? Availability(i, "repair") : ToolActionPolicy.InstallEntry(tools[i], busy || refreshingCatalog || checkingReleases || BackgroundToolJobBusy);
        if (selected.Length > 1) installRule = BatchInstallAvailability(selected);
        ActionHints.Apply(install, installRule, tooltips);
        ActionHints.Apply(update, UpdateAvailability(selected, all: false), tooltips);
        ActionHints.Apply(updateAll, UpdateAvailability([], all: true), tooltips);
        ActionHints.Apply(uninstall, SingleAction("uninstall"), tooltips);
        UpdateFailureLogAction();
    }

    ActionAvailability BatchInstallAvailability(int[] selected)
    {
        foreach (int index in selected)
        {
            if (installations[index].State != "未導入")
                return ActionAvailability.Deny(tools[index].Name + "：一括インストールでは未導入のアプリを選択してください。");
            var rule = ToolActionPolicy.InstallEntry(tools[index], busy || refreshingCatalog || checkingReleases || BackgroundToolJobBusy);
            if (!rule.Enabled) return ActionAvailability.Deny(tools[index].Name + "：" + rule.Reason);
        }
        return ActionAvailability.Allow("選択したアプリをバックグラウンドで順番にインストールします。");
    }

    ActionAvailability Availability(int index, string operation, bool duringOperation = false)
    {
        if (index < 0 || index >= tools.Length) return ActionAvailability.Deny("先に対象アプリを選択してください。");
        var tool = tools[index]; var installed = installations[index];
        bool Exists(Func<string?> path) { try { var value = path(); return !string.IsNullOrEmpty(value) && fileExists(value); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; } }
        var exe = Exists(() => installed.State is "導入済み" or "更新が必要" ? installed.Executable : installed.State == "未導入" && tool.Msix == null ? PathSafety.Resolve(manager.DevelopmentRoot(tool), tool.Executable) : null);
        var manual = Exists(() => PathSafety.Resolve(tool.Msix != null ? manager.DevelopmentRoot(tool) : installed.Directory ?? manager.DevelopmentRoot(tool), tool.Manual));
        return ToolActionPolicy.Evaluate(operation, tool, installed, states[index], releases[index], exe, manual,
            Exists(() => installed.Uninstaller), (!duringOperation && (busy || BackgroundToolJobBusy)) || refreshingCatalog, checkingReleases);
    }
}
