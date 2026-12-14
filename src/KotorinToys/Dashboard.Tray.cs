namespace KotorinToys;

internal sealed partial class Dashboard
{
    internal bool Monitoring => timer.Enabled;

    internal void StartMonitoring()
    {
        timer.Enabled = Visible;
        VisibleChanged += (_, _) =>
        {
            if (!UiClosed) timer.Enabled = Visible;
        };
    }

    internal ContextMenuStrip CreateTrayMenu(Action showDashboard, Action exitHost, Action? hideWindows = null)
    {
        var menu = new ContextMenuStrip { ShowItemToolTips = true };
        menu.Items.Add("管理画面を開く", null, (_, _) => showDashboard());
        if (hideWindows != null) menu.Items.Add(new ToolStripMenuItem("画面を隠す", null, (_, _) => hideWindows()) { Name = "hideWindows" });
        var openApps = new ToolStripMenuItem("アプリを開く") { Name = "openApps" };
        openApps.DropDown.ShowItemToolTips = true;
        menu.Items.Add(openApps);

        var updateApps = new ToolStripMenuItem(UpdateAllText, null, async (_, _) =>
        {
            TrayWindows?.AllowTrayDialog();
            await UpdateTools(all: true, notifyWhenHidden: true);
        }) { Name = "updateAll" };
        menu.Items.Add(updateApps);
        menu.Items.Add(new ToolStripSeparator());
        var startup = showStartupSettings == null ? null : new ToolStripMenuItem("本体設定・自動起動", null, async (_, _) =>
        {
            TrayWindows?.AllowTrayDialog();
            await OpenStartupSettings(showStartupSettings);
        }) { Name = "startupSettings" };
        if (startup != null) menu.Items.Add(startup);
        var hostUpdate = new ToolStripMenuItem("本体アップデート", null, (_, _) =>
        {
            TrayWindows?.AllowTrayDialog();
            OpenSelfUpdate();
        }) { Name = "hostUpdate" };
        menu.Items.Add(hostUpdate);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("KotorinToysを終了", null, (_, _) => exitHost());

        void UpdateItems()
        {
            bool available = CanOperate;
            var hostAction = available ? ActionAvailability.Allow("") :
                ActionAvailability.Deny("処理中です。完了するまでお待ちください。");
            Apply(hostUpdate, hostAction);
            if (startup != null) Apply(startup, hostAction);
            Apply(updateApps, available ? UpdateAvailability([], all: true) : hostAction);
            Apply(openApps, hostAction);

            while (openApps.DropDownItems.Count > 0)
            {
                var previous = openApps.DropDownItems[0];
                openApps.DropDownItems.RemoveAt(0);
                previous.Dispose();
            }
            if (!available) return;

            foreach (int index in Enumerable.Range(0, tools.Length).OrderBy(i => tools[i].Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var tool = tools[index];
                var action = Availability(index, "start");
                if (!action.Enabled && installations[index].State == "未導入" && states[index].State != "実行中") continue;
                var item = new ToolStripMenuItem(tool.Name, null, async (_, _) => await Execute(DashboardCommand.Start, tool.Id))
                { Name = tool.Id };
                Apply(item, action);
                openApps.DropDownItems.Add(item);
            }
            if (openApps.DropDownItems.Count == 0)
                openApps.DropDownItems.Add(new ToolStripMenuItem("開けるアプリがありません") { Enabled = false });
        }

        static void Apply(ToolStripMenuItem item, ActionAvailability action)
        {
            item.Enabled = action.Enabled;
            item.ToolTipText = item.AccessibleDescription = action.Reason;
        }

        UpdateItems();
        menu.Opening += async (_, _) =>
        {
            UpdateItems();
            if (Visible || !CanOperate) return;
            // 常駐中は定期照合しない。メニューを使うときだけ端末の状態を読み直す。
            RestoreBackgroundJob();
            await RefreshStates();
            if (!UiClosed && !menu.IsDisposed && !openApps.DropDown.Visible) UpdateItems();
        };
        return menu;
    }
}
