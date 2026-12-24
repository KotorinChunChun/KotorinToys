namespace KotorinToys;

internal sealed partial class StartupSettingsForm
{
    readonly ToolTip hints = new();
    sealed record ModeChoice(string? Id, string Label);
    static readonly ModeChoice[] ModeChoices =
    [
        new("none", "自動起動なし"),
        new("via_kotorintoys", "Toys経由"),
        new("direct_task", "OSから直接")
    ];
    HostSettings saved = new();
    ToolDefinition[] selection = [];
    string? requestedMode;
    bool working, refreshing, syncingMode, loaded;
    string? loadError;
    Task? pendingReload;
    bool Pending => store.RemovalPending || File.Exists(Path.Combine(store.DirectoryPath, "startup-operation.json"));

    void InitializeEditing()
    {
        hostStartup.Name="hostStartup"; showDashboard.Name="showDashboardAtLogon";
        grid.SelectionChanged += (_, _) => { if (!refreshing) UpdateSelection(); };
        startupMode.SelectedIndexChanged += (_, _) =>
        {
            if (syncingMode) return;
            requestedMode = (startupMode.SelectedItem as ModeChoice)?.Id;
            UpdateButtons();
        };
        hostStartup.CheckedChanged += (_, _) => UpdateButtons(); showDashboard.CheckedChanged += (_, _) => UpdateButtons();
        ActionHints.Attach(actions,hints); ActionHints.Attach(toolActions,hints); ActionHints.Attach(this,hints);
        FormClosing += (_, e) =>
        {
            if (!working && !refreshing) return;
            e.Cancel = true;
            if (e.CloseReason == CloseReason.UserClosing && HideToTray()) return;
            message.Text = "処理の完了までお待ちください。予約操作は強制中断しません。";
        };
        Disposed += (_, _) => hints.Dispose();
        UpdateSelection();
    }

    string SavedMode(ToolDefinition tool) => saved.StartupModes.GetValueOrDefault(tool.Id, "none");
    string? SelectedMode => (startupMode.SelectedItem as ModeChoice)?.Id;
    ToolDefinition[] ChangedTools(string mode) => selection.Where(tool => SavedMode(tool) != mode ||
        mode == "none" && saved.OwnedTasks.ContainsKey(tool.Id)).ToArray();

    void UpdateSelection()
    {
        var selected = grid.SelectedRows.Cast<DataGridViewRow>().OrderBy(row => row.Index).Select(row => (ToolDefinition)row.Tag!).ToArray();
        if (!selection.SequenceEqual(selected)) requestedMode = null;
        selection = selected;
        var modes = selected.Select(SavedMode).Distinct().ToArray();
        var choices = ModeChoices.Where(choice => choice.Id == "none" ||
            selected.All(tool => coordinator.ModeAvailability(tool, choice.Id!).Enabled)).ToArray();
        var common = modes.Length == 1 ? choices.SingleOrDefault(choice => choice.Id == modes[0]) : null;
        var placeholder = new ModeChoice(null, selected.Length == 0 ? "ツールを選択" :
            choices.Length == 1 ? "解除のみ可能" : modes.Length == 1 ? "方式を選択" : "方式が混在（選択してください）");
        syncingMode = true;
        try
        {
            startupMode.Items.Clear();
            if (common == null) startupMode.Items.Add(placeholder);
            startupMode.Items.AddRange(choices);
            startupMode.SelectedItem = choices.SingleOrDefault(choice => choice.Id == requestedMode) ?? common ?? placeholder;
            selectionCount.Text = $"選択 {selected.Length} 件";
        }
        finally { syncingMode = false; }
        UpdateButtons();
    }

    internal Task Reload()
    {
        if(pendingReload is { IsCompleted:false }) return pendingReload;
        return pendingReload=ReloadCore();
    }
    async Task ReloadCore()
    {
        refreshing=true;UpdateButtons();
        try
        {
            var next=store.Load();
            bool hostDraft=loaded && hostStartup.Checked!=saved.HostStartup;
            bool showDraft=loaded && showDashboard.Checked!=saved.ShowDashboardAtLogon;
            // 一覧外の未導入製品はタスクや外部登録も走査しない。既存予約の解除経路は残す。
            var visible=tools.Where(t => StartupCoordinator.HasReservation(next,t)
                ? !newOnly : coordinator.CanStartAutomatically(t)).ToArray();
            var states=await Task.WhenAll(visible.Select(coordinator.State));if(IsDisposed)return;
            var external=await Task.WhenAll(visible.Select(coordinator.ExternalReservations));if(IsDisposed)return;
            if(!hostDraft)hostStartup.Checked=next.HostStartup;
            if(!showDraft)showDashboard.Checked=next.ShowDashboardAtLogon;
            saved=next;loadError=null;
            var selectedIds=selection.Select(t=>t.Id).ToHashSet();
            grid.Rows.Clear();
            for(int i=0;i<visible.Length;i++)
            {
                var tool=visible[i];
                grid.Rows.Add(tool.Name);
                grid.Rows[i].Tag=tool;
                var cell=grid.Rows[i].Cells["mode"];
                cell.Value=ModeChoices.SingleOrDefault(choice => choice.Id == SavedMode(tool))?.Label ?? "要確認";
                var availability=coordinator.ModeAvailability(tool,"via_kotorintoys");
                var explanation=availability.Enabled ? "" : coordinator.ModeAvailability(tool,"direct_task").Enabled
                    ? availability.Reason : "解除のみ可能。"+availability.Reason;
                grid.Rows[i].Cells["availability"].Value=explanation;cell.ToolTipText=ColumnHelp("mode")+"\n"+explanation;
                grid.Rows[i].Cells["actual"].Value=states[i].ActualState+"："+states[i].Detail;
                grid.Rows[i].Cells["actual"].ToolTipText=ColumnHelp("actual")+"\n"+states[i].Detail;
                grid.Rows[i].Cells["external"].Value=external[i].Length==0?"対象なし（タスク／Run／lnk）":string.Join(" / ",external[i].Select(e=>e.Source+"："+e.Name+"（"+e.State+"）"));
                grid.Rows[i].Cells["external"].ToolTipText=ColumnHelp("external")+"\n"+string.Join(Environment.NewLine,external[i].Select(e=>e.State+"："+e.Detail));
                grid.Rows[i].Cells["tool"].ToolTipText=ColumnHelp("tool");
                grid.Rows[i].Cells["availability"].ToolTipText=explanation;
            }
            if(newOnly && !loaded) grid.SelectAll();
            else if(loaded)
            {
                grid.ClearSelection();
                foreach(DataGridViewRow row in grid.Rows)
                    row.Selected=selectedIds.Contains(((ToolDefinition)row.Tag!).Id);
            }
            loaded=true;
            if(newOnly && visible.Length==0 && message.Text.Length==0)
                message.Text="新しく自動起動に追加できるアプリはありません。";
        }
        catch(Exception ex){loadError="設定を確認できません："+ex.Message;if(!IsDisposed)message.Text=loadError;}
        finally{refreshing=false;if(!IsDisposed)UpdateSelection();}
    }

    async Task<StartupResult> ApplySelected()
    {
        var availability = SelectionAvailability();
        if (!availability.Enabled) return new(false, availability.Reason);
        var mode = SelectedMode!;
        var targets = ChangedTools(mode);
        for (int i = 0; i < targets.Length; i++)
        {
            var tool = targets[i];
            StartupResult result;
            try { result = await coordinator.SetMode(tool, mode, newOnly); }
            catch (Exception ex) { result = new(false, ex.Message); }
            if (!result.Success)
                return new(false, $"適用済み {i} 件 / 未適用 {targets.Length - i} 件。{tool.Name} — {result.Detail}");
        }
        requestedMode = null;
        return new(true, $"{targets.Length} 件の自動起動方式を適用しました。");
    }

    ActionAvailability SelectionAvailability()
    {
        if (selection.Length == 0) return ActionAvailability.Deny("設定するツールを選択してください。");
        if (SelectedMode is not { } mode) return ActionAvailability.Deny("一覧の下で方式を選択してください。");
        var targets = ChangedTools(mode);
        if (targets.Length == 0)
            return ActionAvailability.Deny("選択したツールはすべてこの方式で保存済みです。");
        foreach (var tool in targets)
        {
            var rule = coordinator.ModeAvailability(tool, mode);
            if (!rule.Enabled) return ActionAvailability.Deny($"{tool.Name} — {rule.Reason}");
        }
        return ActionAvailability.Allow($"変更のある {targets.Length} 件に適用します。");
    }

    void UpdateButtons()
    {
        ActionAvailability Decide(ActionAvailability action) => working || refreshing ? ActionAvailability.Deny("処理中です。完了するまでお待ちください。") :
            !loaded ? ActionAvailability.Deny("先に設定の読取りが必要です。") : loadError!=null ? ActionAvailability.Deny(loadError) :
            Pending ? ActionAvailability.Deny("中断した予約変更があります。「未完了操作を復旧」を先に実行してください。") : action;
        void Set(string name,ActionAvailability rule)
        {
            string help = name switch { "applyHostStartup" => "上の2つのチェックを保存します。各アプリの方式は保存しません。",
                "applyToolStartup" => "選択した全ツールに同じ方式を適用します。",
                "recoverStartup" => "中断した予約変更を記録に従って元へ戻します。アプリの再起動ボタンではありません。",
                _ => "保存済み設定とWindowsの予約を再確認します。未保存の編集は保持します。" };
            var panel = name == "applyToolStartup" ? toolActions : actions;
            if(panel.Controls.Find(name,false).SingleOrDefault() is Button button)ActionHints.Apply(button,rule with { Reason = help + "\n" + rule.Reason },hints);
        }
        var host=coordinator.HostAvailability(hostStartup.Checked);
        if(host.Enabled && hostStartup.Checked==saved.HostStartup && showDashboard.Checked==saved.ShowDashboardAtLogon)host=ActionAvailability.Deny("上のチェック設定は保存済みです。変更すると保存できます。");
        Set("applyHostStartup",Decide(host));
        Set("applyToolStartup",Decide(SelectionAvailability()));
        Set("recoverStartup",working || refreshing ? ActionAvailability.Deny("処理中です。") : Pending ? ActionAvailability.Allow("中断した変更を、記録された変更前の状態へ復元します。") : ActionAvailability.Deny("復旧が必要な中断操作はありません。"));
        Set("refreshStartup",working || refreshing ? ActionAvailability.Deny("処理中です。") : ActionAvailability.Allow("保存済み設定と予約を読み直します。編集中の方式は保持します。"));
        bool editable=!working && !refreshing && loaded && loadError==null && !Pending;
        grid.Enabled=editable;
        startupMode.Enabled=editable && selection.Length>0;
        var hostStart=coordinator.HostAvailability(true);
        hostStartup.Enabled=editable && (hostStart.Enabled || saved.HostStartup);
        showDashboard.Enabled=editable && hostStart.Enabled && (hostStartup.Checked || saved.StartupModes.Values.Contains("via_kotorintoys"));
        hostStartup.AccessibleDescription=hostStart.Reason;hints.SetToolTip(hostStartup,hostStart.Reason);
        showDashboard.AccessibleDescription=showDashboard.Enabled?"サインイン時に管理画面も開くかを選びます。":"本体または本体経由の自動起動を有効にしたときに選べます。";
        hints.SetToolTip(showDashboard,showDashboard.AccessibleDescription);
    }
}
