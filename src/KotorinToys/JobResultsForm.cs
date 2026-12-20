namespace KotorinToys;

internal sealed class JobResultsForm : BrandedForm
{
    internal string? RetryId { get; private set; }

    internal static int Priority(InstallResult result) => result.State switch
    {
        "失敗" => 0, "成功" => 2, "スキップ" => 3, _ => 1
    };

    static string NextStep(InstallResult result) => result.State switch
    {
        "失敗" when result.Detail.Contains("終了できなかった") => "作業を保存して終了後に再試行",
        "失敗" when result.Detail.Contains("管理者として") => "アプリ側で終了後に再試行",
        "失敗" when result.Operation == "update" => "原因を確認して再試行",
        "確認不可" => "接続と公開情報を確認",
        "再起動待ち" => "作業を保存してPCを再起動",
        "成功" when result.Detail.Contains("復帰しました") => "再起動済み",
        "成功" or "スキップ" => "操作不要",
        _ => "下の詳細を確認"
    };

    internal JobResultsForm(string operation, InstallResult[] rows, Func<string, string> name,
        InstallResult? selected, Func<InstallResult, bool> copy, bool canRetry, string? logRoot = null)
    {
        Text = WindowTitle.Create(operation + "結果");
        Font = new("Yu Gothic UI", 11);
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new(600, 380);
        Size = new(780, 490);
        var grid = new SingleRowWheelGrid
        {
            Name = "jobRows", AccessibleName = "アプリ別の結果", Dock = DockStyle.Fill,
            ReadOnly = true, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
            BackgroundColor = SystemColors.Window, BorderStyle = BorderStyle.FixedSingle,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal
        };
        grid.DefaultCellStyle.Padding = new(5, 4, 5, 4);
        grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        grid.ColumnHeadersDefaultCellStyle.Padding = new(4, 6, 4, 6);
        foreach (var (key, title, width) in new[] { ("tool","アプリ",36), ("state","結果",19), ("next","次の操作",45) })
        {
            var column = grid.Columns[grid.Columns.Add(key, title)];
            column.FillWeight = width;
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
        }
        foreach (var row in rows)
        {
            var item = grid.Rows[grid.Rows.Add(name(row.Id), row.State, NextStep(row))];
            if (Priority(row) < 2 && !SystemInformation.HighContrast)
                item.Cells["state"].Style.ForeColor = Color.Firebrick;
        }
        var detail = new TextBox
        {
            Name = "jobReason", AccessibleName = "詳細と対処方法", Dock = DockStyle.Fill,
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window
        };
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var close = new Button { AutoSize = true, Text = "閉じる", DialogResult = DialogResult.Cancel };
        var retry = new Button { Name = "retryUpdate", AutoSize = true, Text = "このアプリだけ再試行" };
        var copyLog = new Button { Name = "copyJobLog", AutoSize = true, Text = "詳細をコピー" };
        var log = new Button { Name = "showJobLog", AutoSize = true, Text = "ログを表示" };
        buttons.Controls.AddRange([close, retry, copyLog, log]);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(10), ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new(SizeType.Percent, 56));
        layout.RowStyles.Add(new(SizeType.Percent, 44));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(grid, 0, 0);
        layout.Controls.Add(detail, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        Controls.Add(layout);
        CancelButton = close;

        var current = rows[0];
        string summary = "", native = "";
        bool showingLog = false;
        void Display(bool showLog)
        {
            showingLog = showLog;
            detail.Text = (showLog ? native : summary).ReplaceLineEndings("\r\n");
            detail.Select(0, 0);
            detail.ScrollToCaret();
            log.Text = showLog ? "詳細に戻る" : "ログを表示";
        }
        void SelectResult()
        {
            if (grid.CurrentRow is not { } item) return;
            current = rows[item.Index];
            native = InstallerDiagnostics.ReadInstallerLog(current, logRoot ?? InstallerDiagnostics.DefaultLogRoot) ?? "";
            summary = $"{name(current.Id)}　{current.State}\r\n{current.Detail}";
            if (current.ExitCode is int code && code != 0 && !summary.Contains("終了コード")) summary += $"\r\n終了コード：{code}";
            log.Visible = !string.IsNullOrWhiteSpace(native);
            retry.Visible = canRetry && current is { Operation: "update", State: "失敗" } && !string.IsNullOrEmpty(current.Id);
            copyLog.Text = "詳細をコピー";
            Display(false);
        }
        grid.CurrentCellChanged += (_, _) => SelectResult();
        grid.CurrentCell = grid.Rows[Math.Max(0, Array.IndexOf(rows, selected))].Cells[0];
        SelectResult();
        log.Click += (_, _) => Display(!showingLog);
        copyLog.Click += (_, _) => { if (copy(current)) copyLog.Text = "コピーしました"; };
        retry.Click += (_, _) => { RetryId = current.Id; DialogResult = DialogResult.Retry; };
    }
}
