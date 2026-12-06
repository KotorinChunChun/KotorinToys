namespace KotorinToys;

// 起動ごとに独立したファイルへ逐次書き込み、後続の手動起動や途中終了でも経過を残す。
internal sealed class StartupTrace(string path)
{
    internal static StartupTrace? Begin(string settingsDirectory, bool startup, bool hidden)
    {
        var now = DateTimeOffset.Now;
        var mode = startup ? "signin" : hidden ? "hidden" : "normal";
        var folder = new DirectoryInfo(Path.Combine(settingsDirectory, "logs", "startup"));
        var trace = new StartupTrace(Path.Combine(folder.FullName,
            $"startup-{now:yyyyMMdd-HHmmss-fffffff}-{mode}-{Environment.ProcessId}.log"));
        try
        {
            folder.Create();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        trace.Write($"本体開始　方式={mode}　PID={Environment.ProcessId}　{WindowTitle.Create()}");
        try
        {
            foreach (var old in folder.EnumerateFiles("startup-*.log"))
            {
                if (old.LastWriteTimeUtc < now.UtcDateTime.AddDays(-30))
                    File.Delete(old.FullName);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 旧ログを削除できなくても、新しい記録は続ける。
        }
        return trace;
    }

    internal void Write(string message)
    {
        try
        {
            string line = message.Replace('\r', ' ').Replace('\n', ' ');
            if (line.Length > 2000) line = line[..2000];
            File.AppendAllText(path, $"{DateTimeOffset.Now:O}　{line}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // ログを保存できない環境でも、アプリの起動処理を続ける。
        }
    }
}
