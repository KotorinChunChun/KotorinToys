namespace KotorinToys;

// 完了結果に添える。バックグラウンド処理やトレイ格納中にダイアログを開かない。
internal sealed class StartupOfferButton : Button
{
    ToolDefinition[] candidates = [];
    internal IReadOnlyList<ToolDefinition> Candidates => candidates;
    internal StartupOfferButton()
    {
        Name = "offerStartup";
        AutoSize = true;
        Visible = false;
        Text = "自動起動に追加…";
    }

    internal void Offer(StartupCoordinator? coordinator, IEnumerable<ToolDefinition> tools,
        IReadOnlyList<InstallResult> results)
    {
        ClearOffer();
        if (coordinator == null) return;
        var ids = results.Where(r => r is { Operation: "install", State: "成功", NewInstallation: true })
            .Select(r => r.Id).ToHashSet();
        if (ids.Count == 0) return;
        candidates = coordinator.NewCandidates(tools.Where(t => ids.Contains(t.Id)));
        if (candidates.Length == 0) return;
        Text = $"自動起動に追加…（{candidates.Length}件）";
        AccessibleDescription = string.Join("、", candidates.Select(t => t.Name)) +
            " の自動起動方式を選べます。適用するまで登録しません。";
        Visible = true;
    }

    internal void ClearOffer()
    {
        candidates = [];
        Visible = false;
    }

    internal void Open(Form owner, HostSettingsStore settings, StartupCoordinator coordinator)
    {
        if (candidates.Length == 0) return;
        using var form = new StartupSettingsForm(settings, coordinator, candidates, newOnly: true);
        ClearOffer();
        form.ShowDialog(owner);
    }
}
