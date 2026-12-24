namespace KotorinToys;
internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--offer-host-startup"])
        {
            ApplicationConfiguration.Initialize();
            OfferHostStartup();
            return;
        }
        if (args is ["--tool-update-job", var workerSettings, var jobId])
        {
            Environment.ExitCode = ToolUpdateJob.Run(workerSettings, jobId).GetAwaiter().GetResult();
            return;
        }
        var settingsIndex=Array.IndexOf(args,"--settings-dir");
        var settingsDirectory=settingsIndex>=0 && settingsIndex+1<args.Length?Path.GetFullPath(args[settingsIndex+1]):HostSettingsStore.DefaultDirectory;
        bool startup = args.Contains("--startup"), hidden = args.Contains("--hidden"), selfTest = args.Contains("--self-test");
        var trace = selfTest ? null : StartupTrace.Begin(settingsDirectory, startup, hidden);
        try
        {
            ApplicationConfiguration.Initialize();
            var rootIndex = Array.IndexOf(args, "--root");
            var root = rootIndex >= 0 && rootIndex + 1 < args.Length ? Path.GetFullPath(args[rootIndex + 1]) : FindRoot();
            if (selfTest) { Environment.ExitCode = SelfTest.Run(root); return; }
            using var mutex = new Mutex(true, @"Local\KotorinToys.Dashboard", out var first);
            if (!first)
            {
                trace?.Write("本体が既に起動中のため、このプロセスでは自動起動を実行しません。");
                if (!startup && !hidden) Integration.ManagementEndpoint.ShowExisting("dashboard");
                return;
            }
            trace?.Write($"本体を初期化　参照先={root}");
            using var context = new HostApplicationContext(root, startup, settingsDirectory, hidden, args.Contains("--local-catalog"), trace: trace);
            Application.Run(context);
        }
        catch (Exception ex)
        {
            trace?.Write($"本体エラー　{ex.GetType().Name}　{ex.Message}");
            throw;
        }
    }
    // セットアップ専用。管理画面や経由起動を開始せず、通常起動と同じ設定・予約を使う。
    static void OfferHostStartup()
    {
        var title = WindowTitle.Create("本体の自動起動");
        try
        {
            var settings = new HostSettingsStore(HostSettingsStore.DefaultDirectory);
            var executable = Environment.ProcessPath ?? throw new IOException("本体の場所を確認できません。");
            var manager = HostApplicationContext.CreateManager(Path.GetDirectoryName(executable)!, settings.DirectoryPath);
            var startup = new StartupCoordinator(settings, new TaskSchedulerGateway(), manager, executable);
            var result = startup.OfferHostStartup(() => MessageBox.Show(
                "Windowsへのサインイン時にKotorinToysを自動起動しますか？\nあとから「本体設定・自動起動」で変更できます。",
                title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK);
            if (!result.Success) throw new IOException(result.Detail);
        }
        catch (Exception ex)
        {
            MessageBox.Show("自動起動を設定できませんでした。\n" + ex.Message +
                "\n「本体設定・自動起動」で確認してください。", title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    internal static string FindRoot()
    {
        string? bundledRoot = null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "catalog", "tools.json")) && Directory.Exists(Path.Combine(dir.FullName, "tools")))
                return dir.FullName;
            if (bundledRoot == null && File.Exists(Path.Combine(dir.FullName, OnlineToolCatalog.RelativePath))) bundledRoot = dir.FullName;
        }
        if (bundledRoot != null) return bundledRoot;
        throw new DirectoryNotFoundException("catalog/tools.json と tools を持つプロジェクトルートが見つかりません。--root で指定してください。");
    }
}
