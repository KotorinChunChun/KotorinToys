using System.Diagnostics;
using KotorinToys;

internal static class ImeDicSyncAcceptance
{
    static string Output(string root)
    {
        var output = Path.Combine(root, "dev/history/v0.1.28/logs", "ime-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);
        return output;
    }

    static ToolDefinition Definition(string root, byte[] bytes)
    {
        var tool = OnlineToolCatalog.Parse(bytes, root).Single(t => t.Id == "ime-dic-sync");
        var local = ToolCatalog.Load(root).Single(t => t.Id == tool.Id);
        if (tool.Version != local.Version || tool.DistributionStatus != "published" ||
            tool.AppId != "KotorinToys.ImeDicSync" || ProductIdentity.FromTool(tool)?.Repository != "ImeDicSync")
            throw new IOException("ImeDicSync の登録・版・公開先が不一致です。");
        return tool;
    }

    public static async Task<int> Online(string root)
    {
        var output = Output(root);
        using var source = new ToolCatalogClient();
        var tool = Definition(root, await source.Fetch());
        using var client = new PublicReleaseClient(cache: new PublicReleaseCache(Path.Combine(output, "cache")));
        var release = await client.Check(tool, null);
        if (!release.Confirmed || release.Package is not { PublishedAt: not null } package || package.Package.Version != tool.Version)
            throw new IOException("公開版または製品別台帳を確認できません。" + release.Detail);
        using var downloader = new ReleaseDownloader();
        var catalog = await downloader.Prepare(new(1, [package]), [tool], output, new Progress<string>(Console.WriteLine));
        if (!File.Exists(catalog)) throw new IOException("公開セットアップの取得に失敗しました。");
        Console.WriteLine($"公開一覧・公開版・台帳と実ファイルの照合成功 {tool.Version} {catalog}");
        return 0;
    }

    public static async Task<int> Installed(string root, string directory)
    {
        var tool = Definition(root, File.ReadAllBytes(Path.Combine(root, OnlineToolCatalog.RelativePath)));
        var testArea = Path.GetFullPath(Path.Combine(root, "tools/ImeDicSync/dev/history/v" + tool.Version + "/logs")) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(directory);
        var state = Output(root);
        var manager = new ToolManager(root, (_, start) => start.Environment["IMESYNC_STATE_DIRECTORY"] = state);
        var installed = manager.Installation(tool);
        if (!path.StartsWith(testArea, StringComparison.OrdinalIgnoreCase) || installed.State != "導入済み" ||
            !string.Equals(path, installed.Directory?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
            installed.Version != tool.Version || installed.Uninstaller == null || Process.GetProcessesByName(tool.Name).Length != 0)
            throw new IOException("専用の試験配置・導入版または停止状態が不一致です。");
        var started = await manager.Start(tool, false);
        if (started.State != "実行中" || started.Pid is not int pid || started.LaunchOrigin != "host_manual")
            throw new IOException("管理起動に失敗しました。" + started.Detail);
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.MainWindowHandle != IntPtr.Zero) throw new IOException("管理起動で画面が表示されました。");
            var shown = await manager.Start(tool, true);
            await Task.Delay(1200);
            process.Refresh();
            if (shown.Pid != pid || process.MainWindowHandle == IntPtr.Zero)
                throw new IOException("同じプロセスの画面を確認できません。");
        }
        finally
        {
            var result = await manager.Stop(tool, expected: started);
            if (result.State != "停止中") throw new IOException("正常終了を確認できません。" + result.Detail);
        }
        Console.WriteLine("本体で正式導入・管理起動・同一PID表示・正常終了を確認");
        return 0;
    }
}
