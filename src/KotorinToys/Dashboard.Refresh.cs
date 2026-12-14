using System.Text.Json;

namespace KotorinToys;

internal sealed partial class Dashboard
{
    internal async Task RefreshDisplayedList()
    {
        if (UiClosed || !Visible || busy) return;
        RestoreBackgroundJob();
        if (!await RefreshVisibleDashboard()) await RefreshStates();
    }

    Task RefreshStates(bool afterOperation = false)
    {
        if ((busy || refreshingCatalog) && !afterOperation || IsDisposed) return Task.CompletedTask;
        if (stateRefresh is { IsCompleted: false }) return stateRefresh;
        return stateRefresh = RefreshStatesCore(afterOperation);
    }

    async Task RefreshStatesCore(bool afterOperation)
    {
        var current = tools;
        try
        {
            // 操作前後は従来どおり個別に照合し、完了時点で導入状態を取り直す。
            var actual = afterOperation || executionCheck != null ? null : current.Select(detectInstallation).ToArray();
            var execution = actual != null
                ? await manager.DisplayStates(current, actual, lifetime.Token)
                : await Task.WhenAll(current.Select(tool => (executionCheck ?? manager.Status)(tool, lifetime.Token)));
            if (IsDisposed || busy && !afterOperation || !ReferenceEquals(current, tools)) return;
            actual ??= current.Select(detectInstallation).ToArray();
            if (!afterOperation && stateError == null && actual.SequenceEqual(installations) && execution.SequenceEqual(states))
            {
                // セルの再設定は全行の高さと並び順の再計算を伴う。操作可否は毎回見直す。
                UpdateActions();
                return;
            }
            stateError = null;
            ApplySnapshot(actual, execution, releases);
        }
        catch (Exception ex) { if (!IsDisposed) { stateError = "状態取得失敗：" + ex.Message; UpdateDetails(); } }
    }

    internal async Task<bool> RefreshVisibleDashboard()
    {
        if (UiClosed || !Visible ||
            (lastAutomaticRefresh is { } previous && refreshClock.GetElapsedTime(previous) < TimeSpan.FromMinutes(10)) ||
            !CanOperate)
            return false;

        lastAutomaticRefresh = refreshClock.GetTimestamp();
        await RefreshAll();
        return true;
    }

    internal Task RefreshAll()
    {
        if (busy || IsDisposed) return Task.CompletedTask;
        if (allRefresh is { IsCompleted: false }) return allRefresh;
        return allRefresh = RefreshAllCore();
    }

    async Task RefreshAllCore()
    {
        refreshingCatalog = true;
        actions.Enabled = hostActions.Enabled = false;
        UpdateActions();
        try
        {
            // 旧一覧の非同期取得を完了させてから配列と行をまとめて切り替える。
            await Task.WhenAll(stateRefresh ?? Task.CompletedTask, releaseRefresh ?? Task.CompletedTask, startupRefresh ?? Task.CompletedTask);
            if (IsDisposed) return;
            if (manager.CatalogSource is { } source)
            {
                var result = await source.Refresh(lifetime.Token);
                if (IsDisposed) return;
                // 定義が同じなら選択行やスクロール位置を保ったまま状態だけ更新する。
                if (result.Accepted && JsonSerializer.Serialize(result.Tools, ToolCatalog.Json) !=
                    JsonSerializer.Serialize(tools, ToolCatalog.Json))
                    ReplaceTools(result.Tools);
                catalogError = result.Accepted ? null : result.Detail;
                UpdateDetails();
            }
            await Task.WhenAll(RefreshStates(true), RefreshReleases(), RefreshStartups());
        }
        catch (Exception ex) { if (!IsDisposed) { catalogError = "一覧更新失敗・現在の一覧を維持：" + ex.Message; UpdateDetails(); } }
        finally
        {
            refreshingCatalog = false;
            if (!UiClosed) { actions.Enabled = hostActions.Enabled = true; UpdateActions(); }
        }
    }

    void ReplaceTools(ToolDefinition[] next)
    {
        var selected = SelectedRows().Select(index => tools[index].Id).ToHashSet();
        var current = grid.CurrentRow?.Tag as string;
        tools = next;
        installations = tools.Select(detectInstallation).ToArray();
        states = tools.Select(_ => new ToolState("確認中")).ToArray();
        startupSnapshots = tools.Select(_ => new StartupOverview("未確認", "自動起動は未確認です。")).ToArray();
        bundledPackages = tools.Select(tool => bundledCatalog?.Packages.SingleOrDefault(p => p.Package.Id == tool.Id &&
            p.Package.Name == tool.Name && p.Package.AppId == tool.AppId)).ToArray();
        releases = bundledPackages.Select(p => new PublicRelease(p, false, false, "公開未確認・同梱台帳")).ToArray();
        grid.Rows.Clear();
        foreach (var tool in tools) AddToolRow(tool);
        RebuildCategories();
        if (tools.Length > 0)
        {
            var row = Array.FindIndex(tools, t => t.Id == current);
            grid.CurrentCell = grid.Rows[Math.Max(0, row)].Cells["tool"];
            if (tools.Any(t => selected.Contains(t.Id)))
            {
                grid.ClearSelection();
                foreach (DataGridViewRow item in grid.Rows) item.Selected = item.Tag is string id && selected.Contains(id);
            }
        }
        ApplySnapshot(installations, states, releases);
    }

    static async Task<PublicRelease> CheckRelease(ToolDefinition tool, ReleasePackage? fallback, CancellationToken cancellation)
    {
        using var client = new PublicReleaseClient();
        return await client.Check(tool, fallback, cancellation);
    }

    internal Task RefreshReleases()
    {
        if (IsDisposed) return Task.CompletedTask;
        if (releaseRefresh is { IsCompleted: false }) return releaseRefresh;
        return releaseRefresh = RefreshReleasesCore();
    }

    async Task RefreshReleasesCore()
    {
        if (checkingReleases || IsDisposed) return;
        var current = tools;
        var fallback = bundledPackages;
        checkingReleases = true; UpdateActions();
        try
        {
            var published = await Task.WhenAll(current.Select((tool, i) => releaseCheck(tool, fallback[i], lifetime.Token)));
            if (IsDisposed || !ReferenceEquals(current, tools)) return;
            ApplySnapshot(installations, states, published);
        }
        catch (Exception ex)
        {
            if (!IsDisposed && ReferenceEquals(current, tools))
            {
                var error = "公開版の確認失敗：" + ex.Message;
                ApplySnapshot(installations, states, fallback.Select(p => new PublicRelease(p, false, false, error, Problem: ReleaseProblems.From(ex))).ToArray());
            }
        }
        finally { checkingReleases = false; if (!IsDisposed) UpdateActions(); }
    }
}
