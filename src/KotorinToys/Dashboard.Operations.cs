namespace KotorinToys;

internal sealed partial class Dashboard
{
    internal void OpenRepository()
    {
        if (busy || IsDisposed) return;
        var index = SelectedIndex;
        if (index < 0 || index >= tools.Length) return;
        var tool = tools[index];
        var repository = ToolRepository.Find(tool);
        if (repository == null) { ShowOperationFailure(tool.Name + "：GitHub公開先が未設定です。", tool.Id); return; }
        if (!TryBeginOperation()) return;
        try
        {
            openRepository(repository);
            operationErrors.Remove(tool.Id); UpdateDetails();
        }
        catch (Exception ex) { ShowOperationFailure("GitHubを開けません：" + ex.Message, tool.Id); }
        finally { EndOperation(); }
    }

    async Task Execute(DashboardCommand command, string? toolId = null)
    {
        if (command == DashboardCommand.StartAdmin && SelectedRows().Length != 1) return;
        if (!TryBeginOperation()) return;
        try
        {
            var index = toolId == null ? SelectedIndex : Array.FindIndex(tools, tool => tool.Id == toolId);
            if (index < 0 || index >= tools.Length) return;
            var tool = tools[index]; operationErrors.Remove(tool.Id);
            if (stateRefresh is { IsCompleted: false } pending) await pending;
            await RefreshStates(true);
            if (UiClosed) return;
            var availability = Availability(index, command.ToString().ToLowerInvariant(), true);
            if (!availability.Enabled) { ShowOperationFailure(tool.Name + "：" + availability.Reason, tool.Id); return; }
            if (command == DashboardCommand.Manual)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(PathSafety.Resolve(manager.DocumentRoot(tool), tool.Manual)) { UseShellExecute = true });
            else if (command == DashboardCommand.StartAdmin)
            {
                RowFor(index).Cells["state"].Value = "起動処理中";
                var state = await manager.StartAsAdministrator(tool, lifetime.Token);
                if (state.State == "確認できない") ShowOperationFailure(tool.Name + "：" + state.Detail, tool.Id);
            }
            else
            {
                RowFor(index).Cells["state"].Value = command == DashboardCommand.Start ? "起動処理中" : "停止処理中";
                var state = await controlExecution(tool,command==DashboardCommand.Start);
                ReportExecution(tool, command == DashboardCommand.Start, state);
            }
            await RefreshStates(true);
        }
        catch (Exception ex) { ShowOperationFailure("操作失敗：" + ex.Message); }
        finally { EndOperation(); }
    }
    internal void ReportExecution(ToolDefinition tool, bool starting, ToolState state)
    {
        if (state.State != (starting ? "実行中" : "停止中"))
            ShowOperationFailure($"{tool.Name}：{state.State}\n{state.Detail}", tool.Id);
    }
    internal async Task OpenInstallation(bool updateOnly)
    {
        if (updateOnly) { await OpenToolInstallation("update"); return; }
        if (!TryBeginOperation()) return;
        try
        {
            await RefreshReleases();
            if (!IsDisposed) showInstaller(null, ConfirmedCatalog());
            await RefreshStates(true);
        }
        catch (Exception ex) { ShowOperationFailure("詳細設定を開けません：" + ex.Message); }
        finally { EndOperation(); }
    }

    IReadOnlyDictionary<string, PublicRelease> PublicationSnapshot() =>
        tools.Select((tool, i) => (tool.Id, Release: releases[i])).ToDictionary(p => p.Id, p => p.Release);

    ReleaseCatalog? ConfirmedCatalog()
    {
        var packages = releases.Where(r => r.Confirmed && r.Package != null).Select(r => r.Package!).ToArray();
        return packages.Length > 0 ? new(1, packages) : null;
    }

    internal async Task OpenToolInstallation(string requested)
    {
        if (requested is not ("install" or "update" or "repair" or "uninstall")) throw new ArgumentException("未対応の操作です。", nameof(requested));
        if (requested == "update") { await UpdateTools(all: false); return; }
        if (requested == "install") { await InstallSelected(); return; }
        var selected = SelectedRows();
        if (selected.Length != 1 || checkingReleases || !TryBeginOperation()) return;
        var index = selected[0];
        var tool = tools[index];
        try
        {
            if (requested == "repair") await RefreshReleases();
            await RefreshStates(true);
            if (UiClosed) return;
            var availability = Availability(index, requested, true);
            if (!availability.Enabled) { ShowOperationFailure(tool.Name + "：" + availability.Reason, tool.Id); return; }
            var catalog = ConfirmedCatalog();
            operationErrors.Remove(tool.Id);
            updateResults.Remove(tool.Id);
            showToolInstaller(tool.Id, requested, catalog);
            await RefreshStates(true);
        }
        catch (Exception ex) { ShowOperationFailure("導入画面を開けません：" + ex.Message); }
        finally { EndOperation(); }
    }

    async Task InstallSelected()
    {
        if (!CanOperate || checkingReleases) return;
        var selected = SelectedRows();
        if (selected.Length == 0) return;
        if (selected.Length > 1 && !BatchInstallAvailability(selected).Enabled) return;
        if (selected.Length == 1 && ToolActionPolicy.InstallEntry(tools[selected[0]]) is { Enabled: false } entry)
        {
            var tool = tools[selected[0]];
            ShowOperationFailure(tool.Name + "：" + entry.Reason, tool.Id);
            return;
        }
        if (!TryBeginOperation()) return;
        string operation = "install";
        bool handedOff = false;
        try
        {
            SetUpdateStatus("インストールを確認しています…");
            await RefreshReleases();
            if (stateRefresh is { IsCompleted: false } pending) await pending;
            await RefreshStates(true);
            if (UiClosed) return;
            if (stateError != null) { SetUpdateStatus(stateError); return; }

            // 一覧で1件選んだ場合の既存の更新導線を維持する。
            if (selected.Length == 1 && MsixPolicy.Installed(installations[selected[0]])) operation = "update";
            var targets = new List<ToolDefinition>();
            var results = new List<InstallResult>();
            foreach (int index in selected)
            {
                var tool = tools[index];
                operationErrors.Remove(tool.Id);
                updateResults.Remove(tool.Id);
                if (operation == "install" && MsixPolicy.Installed(installations[index]))
                {
                    results.Add(new(tool.Id, operation, "スキップ", "すでに導入されています。"));
                    continue;
                }
                var rule = Availability(index, operation, duringOperation: true);
                if (rule.Enabled) targets.Add(tool);
                else results.Add(new(tool.Id, operation, "未実行", rule.Reason));
            }

            if (targets.Count > 0)
            {
                var catalog = new ReleaseCatalog(1, ConfirmedCatalog()!.Packages
                    .Where(item => targets.Any(tool => tool.Id == item.Package.Id)).ToArray());
                installingTools = true;
                handedOff = true;
                SetUpdateStatus($"バックグラウンドで{JobLabel(operation)}中　{targets.Count}件");
                EndOperation();
                var completed = operation == "install"
                    ? await runInstalls(targets, catalog, lifetime.Token)
                    : await runUpdates(targets, catalog, new Progress<InstallResult>(), lifetime.Token);
                results.AddRange(completed);
            }
            if (UiClosed) return;
            ShowToolJobResults(results, operation);
            if (selected.Length == 1 && targets.Count == 0 && results[0].State == "未実行")
                ShowOperationFailure(tools[selected[0]].Name + "：" + results[0].Detail, results[0].Id);
            await RefreshStates(true);
        }
        catch (Exception ex)
        {
            if (!UiClosed) SetUpdateStatus(JobLabel(operation) + "を完了できませんでした：" + ex.Message);
        }
        finally
        {
            installingTools = false;
            if (!handedOff) EndOperation();
            else if (!UiClosed) UpdateActions();
            if (!UiClosed) UpdateDetails();
        }
    }

    internal bool CanOperate => !UiClosed && !busy && !refreshingCatalog && !BackgroundToolJobBusy &&
        TrayWindows?.HasModalWindow != true && !OwnedForms.Any(form => form.Modal && form.Visible);

    bool TryBeginOperation()
    {
        if (!CanOperate) return false;
        busy = true;
        actions.Enabled = hostActions.Enabled = false;
        UpdateActions();
        return true;
    }

    void EndOperation()
    {
        busy = false;
        if (IsDisposed) return;
        actions.Enabled = hostActions.Enabled = true;
        UpdateActions();
    }

    enum DashboardCommand { Start, StartAdmin, Stop, Manual }
}
