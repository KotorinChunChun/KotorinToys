using Microsoft.Win32;
using System.Diagnostics;
using System.Security;
using System.Security.Cryptography;

namespace KotorinToys;

internal sealed class InstallationDetector(Func<string, InstallationRegistration?>? registryReader = null)
{
    public InstallationState Detect(ToolDefinition tool)
    {
        if (tool.Msix != null)
            return MsixInstallation.Detect(tool);
        if (string.IsNullOrEmpty(tool.AppId))
            return new("未導入", null, null, null, Detail: "正式導入の検出方法は未登録です。");
        try
        {
            var isTranscription = TranscriptionDistribution.Supports(tool);
            var registration = registryReader != null ? registryReader(isTranscription ? TranscriptionDistribution.NativeAppId : tool.AppId) :
                isTranscription ? TranscriptionDistribution.ReadRegistration() : ReadRegistration(tool.AppId);
            if (registration == null)
                return new("未導入", null, null, null);
            var directory = registration.Directory;
            if (string.IsNullOrWhiteSpace(directory))
                return new("確認できない", null, null, null, Detail: "導入先の登録がありません。");
            directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            var executable = PathSafety.Resolve(directory, tool.InstalledExecutable);
            if (isTranscription) return TranscriptionDistribution.Detect(directory, executable, registration.Version);
            if (PppaintDistribution.Supports(tool) && !File.Exists(PathSafety.Resolve(directory, "tool.json")))
                return DetectLegacyPppaint(directory, executable);
            if (!File.Exists(executable))
                return MissingExecutable(tool, directory, executable);
            var definition = PathSafety.Resolve(directory, "tool.json");
            if (!File.Exists(definition))
                return new("確認できない", null, directory, null, Detail: "製品定義 tool.json がありません。配布元の修正版setupで設定・履歴を保持して修復してください。");
            if (new FileInfo(definition).Length > OnlineToolCatalog.MaximumBytes)
                return new("確認できない", null, directory, null, Detail: "製品定義 tool.json の容量が上限を超えています。配布元へ確認してください。");
            using var identity = ReadIdentity(definition);
            if (identity.RootElement.GetProperty("id").GetString() != tool.Id || identity.RootElement.GetProperty("appId").GetString() != tool.AppId)
                return new("確認できない", null, directory, null, Detail: "製品定義 tool.json のIDまたはAppIdが一致しません。別製品として起動・上書きしません。");
            var version = FileVersionInfo.GetVersionInfo(executable);
            if (!string.Equals(version.ProductName, tool.Name, StringComparison.Ordinal))
                return new("確認できない", null, directory, null, Detail: $"実行ファイルの製品名が一致しません。対象：{tool.Name} / 検出：{version.ProductName ?? "不明"}。");
            // 4つ目が0なら従来どおり3つの数字、同じ機能の修正版（例: 0.1.14.1）なら4つの数字で配布台帳と照合する。
            var installedVersion = ToolVersion.Display(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart, version.FilePrivatePart);
            var uninstaller = PathSafety.Resolve(directory, "unins000.exe");
            return new("導入済み", installedVersion, directory, executable, File.Exists(uninstaller) ? uninstaller : null, File.Exists(uninstaller) ? "" : "削除プログラムがありません。");
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException)
        {
            return new("確認できない", null, null, null, Detail: "製品定義 tool.json の必須項目または値の形式が不正です。配布元へ確認してください。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or System.Text.Json.JsonException)
        {
            return new("確認できない", null, null, null, Detail: ex.Message);
        }
    }

    static System.Text.Json.JsonDocument ReadIdentity(string path)
    {
        // 既存の導入定義はBOM付きUTF-8／UTF-16も読めていたため、文字コード検出を維持する。
        try { return System.Text.Json.JsonDocument.Parse(File.ReadAllText(path)); }
        catch (System.Text.Json.JsonException error) { throw new IOException("製品定義 tool.json のJSON形式が不正です。配布元へ確認してください。",error); }
    }

    // tool.json 導入前の公式 0.2.35 は、実行ファイルの固定ハッシュまで一致した場合だけ更新対象に移行する。
    static InstallationState DetectLegacyPppaint(string directory, string executable)
    {
        if (!File.Exists(executable)) return new("確認できない", null, directory, null,
            Detail: "PPPaint 0.2.35 の移行対象実行ファイルがありません。別製品を上書きしません。");
        var version = FileVersionInfo.GetVersionInfo(executable);
        if (version.ProductName != PppaintDistribution.Name || version.FileMajorPart != 0 || version.FileMinorPart != 2 || version.FileBuildPart != 35)
            return new("確認できない", null, directory, null, Detail: "tool.json がないPPPaintは公式0.2.35だけ移行できます。別の版は上書きしません。");
        using var stream = File.OpenRead(executable);
        var hash = Convert.ToHexString(SHA256.HashData(stream));
        if (!string.Equals(hash, "706F5D9F462636EB5170FAA1CBB02147C0E6341E8116F19CCABBBCB4D8E1E785", StringComparison.Ordinal))
            return new("確認できない", null, directory, null, Detail: "tool.json がないPPPaint 0.2.35の実行ファイル識別が一致しません。上書きしません。");
        var uninstaller = PathSafety.Resolve(directory, "unins000.exe");
        return new("導入済み", "0.2.35", directory, executable, File.Exists(uninstaller) ? uninstaller : null,
            File.Exists(uninstaller) ? "公式0.2.35を確認しました。設定・履歴を保持して更新できます。" : "公式0.2.35を確認しましたが削除プログラムがありません。");
    }

    static InstallationState MissingExecutable(ToolDefinition tool, string directory, string executable)
    {
        var path = PathSafety.Resolve(directory, "tool.json");
        if (!File.Exists(path) || new FileInfo(path).Length > OnlineToolCatalog.MaximumBytes)
            return new("修復が必要", null, directory, executable, Detail: "実行ファイルがありません。製品定義を照合できないため、配布元の手順で修復してください。");
        using var identity = ReadIdentity(path);
        var value = identity.RootElement;
        if (value.GetProperty("id").GetString() != tool.Id || value.GetProperty("appId").GetString() != tool.AppId ||
            value.GetProperty("name").GetString() != tool.Name || value.GetProperty("installedExecutable").GetString() != tool.InstalledExecutable ||
            value.GetProperty("version").GetString() is not { } version || !ToolVersion.IsRelease(version))
            throw new IOException("欠落した実行ファイルの製品定義・版が一致しません。自動修復しません。");
        return new("修復が必要", ToolVersion.Display(Version.Parse(version)), directory, executable,
            Detail: "登録された実行ファイルがありません。製品定義と登録先を照合済みです。「修復」で設定・履歴を保持して再導入できます。", Repairable: true);
    }

    private static InstallationRegistration? ReadRegistration(string appId)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + appId + "_is1");
        return key == null ? null : new(key.GetValue("InstallLocation") as string);
    }

    // 未登録・途中導入の更新修復に限定。通常の導入検出は登録を必須とする。
    public InstallationState UpdateTarget(ToolDefinition tool, string root)
    {
        var actual = Detect(tool);
        if (actual.State == "未導入")
            actual = new InstallationDetector(_ => new(root)).Detect(tool);
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (actual.Directory != null && !string.Equals(actual.Directory, target, StringComparison.OrdinalIgnoreCase))
            return new("確認できない", null, actual.Directory, null, Detail: $"登録先「{actual.Directory}」とセットアップ先「{target}」が異なります。登録先を選んでください。");
        if (actual.State == "導入済み" && actual.Directory != null) return actual;
        return new("確認できない", null, actual.Directory, null, Detail: string.IsNullOrWhiteSpace(actual.Detail)
            ? $"更新対象「{target}」の製品識別を確認できません（{actual.State}）。" : actual.Detail);
    }
}
