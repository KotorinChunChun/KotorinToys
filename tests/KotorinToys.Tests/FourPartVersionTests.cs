using System.Text.Json;
using KotorinToys;

// 非MSIXの版に第4セグメント（例: 0.1.14.1）を認める回帰。3つの数字の版は4つ目が0と同じとみなす。
internal static class FourPartVersionTests
{
    public static void Run(string root, string fixtures, Action<bool, string> check)
    {
        void Reject(Action action, string message)
        {
            bool rejected = false;
            try { action(); } catch (IOException) { rejected = true; }
            check(rejected, message);
        }
        var tool = ToolCatalog.Load(root).Single(t => t.Id == "ss-capture");
        var hash = new string('a', 64);
        LocalPackage Package(string version, string? file = null) =>
            new(tool.Id, tool.Name, version, tool.AppId, file ?? $"SSCapture-{version}-setup.exe", hash, "unsigned-public-build");

        // 公開tagの選択
        object Release(string tag, bool prerelease = true, bool draft = false) => new { tag_name = tag, draft, prerelease, assets = Array.Empty<object>() };
        PublicReleaseMetadata Select(bool msix, params object[] values)
        {
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(values));
            return PublicReleaseMetadata.Select(document.RootElement, msix: msix);
        }
        check(Select(false, Release("v0.1.14"), Release("v0.1.14.1"), Release("v0.1.13")).Version == "0.1.14.1",
            "非MSIXの公開tag v0.1.14.1 を同じ機能の修正版として v0.1.14 より新しく選ぶ");
        check(Select(false, Release("v0.1.14.1"), Release("v0.1.15")).Version == "0.1.15",
            "第4セグメント付きの版より次のパッチ版を新しく選ぶ");
        check(Select(false, Release("v0.1.14"), Release("v0.1.14.0")).Version == "0.1.14",
            "4つ目が0の非正規tagは3つの数字の版の重複として選ばない");
        Reject(() => Select(false, Release("v0.1.14.0")), "4つ目が0の非正規tagだけでは公開版にしない");
        Reject(() => Select(false, Release("v0.1.14.70000")), "FileVersionで表せない第4セグメントの公開tagを選ばない");
        Reject(() => Select(false, Release("v0.1.14.1.2")), "5つ以上の数字の公開tagを選ばない");
        check(Select(true, Release("v0.0.3.2"), Release("v0.0.4")).Version == "0.0.3.2",
            "MSIXは従来どおり4つの数字のtagだけを選ぶ");

        // 本体の更新チャネル
        object[] hostList = [Release("v0.1.26.1", prerelease: true), Release("v0.1.26", prerelease: false)];
        using (var hostDocument = JsonDocument.Parse(JsonSerializer.Serialize(hostList)))
        {
            check(PublicReleaseMetadata.HostChannel(hostDocument.RootElement, "0.1.26.1") == HostUpdateChannel.Preview,
                "本体の現在版 0.1.26.1 の公開チャネルを判定");
            check(PublicReleaseMetadata.HostChannel(hostDocument.RootElement, "0.1.26") == HostUpdateChannel.Stable,
                "本体の3つの数字の版のチャネル判定を維持");
            Reject(() => PublicReleaseMetadata.HostChannel(hostDocument.RootElement, "0.1.26.0"), "本体の非正規な版 0.1.26.0 を照合しない");
        }

        // 配布台帳
        void Validate(LocalPackage package) => PackageCatalogReader.Validate(new(1, "published", [package]), [tool]);
        Validate(Package("0.1.14.1"));
        check(true, "配布台帳で SSCapture-0.1.14.1-setup.exe を受け付ける");
        Validate(Package("0.1.14"));
        check(true, "配布台帳の3つの数字の版を維持");
        Reject(() => Validate(Package("0.1.14.0")), "配布台帳で4つ目が0の非正規な版を拒否");
        Reject(() => Validate(Package("0.1.14.65536")), "配布台帳でFileVersionを超える第4セグメントを拒否");
        Reject(() => Validate(Package("0.1.14.1", "SSCapture-0.1.14-setup.exe")), "配布台帳で版とファイル名の不一致を拒否");
        check(PppaintDistribution.Valid(new(PppaintDistribution.Id, PppaintDistribution.Name, "0.2.36.1", PppaintDistribution.AppId,
            PppaintDistribution.FileName("0.2.36.1"), hash, PppaintDistribution.Signature, PppaintDistribution.Kind)),
            "PPPaintの署名付きInno台帳でも第4セグメントを受け付ける");
        var transcription = OnlineToolCatalog.Parse(File.ReadAllBytes(Path.Combine(root, OnlineToolCatalog.RelativePath)), root)
            .Single(t => t.Id == TranscriptionDistribution.Id);
        PackageCatalogReader.Validate(new(1, "published", [new(transcription.Id, transcription.Name, "0.3.1.2", transcription.AppId,
            TranscriptionDistribution.FileName("0.3.1.2"), hash, TranscriptionDistribution.Signature, TranscriptionDistribution.Kind)]), [transcription]);
        check(true, "TranscriptionServerの台帳でも共通の版書式を使う");

        // 導入済みの版（EXE欠落時の修復経路）
        var directory = Path.Combine(fixtures, "four-part-repair"); Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "tool.json"), JsonSerializer.Serialize(new
            { id = tool.Id, name = tool.Name, appId = tool.AppId, version = "0.1.14.1", installedExecutable = tool.InstalledExecutable }));
        var repair = new InstallationDetector(_ => new(directory)).Detect(tool);
        check(repair is { State: "修復が必要", Repairable: true, Version: "0.1.14.1" }, "EXE欠落の修復経路で製品定義の版 0.1.14.1 を受け付ける");
        File.WriteAllText(Path.Combine(directory, "tool.json"), JsonSerializer.Serialize(new
            { id = tool.Id, name = tool.Name, appId = tool.AppId, version = "0.1.14.0", installedExecutable = tool.InstalledExecutable }));
        check(!new InstallationDetector(_ => new(directory)).Detect(tool).Repairable, "修復経路で4つ目が0の非正規な版を拒否");

        // 導入版と公開版の比較
        ToolVersionView View(string installed, string published) => ToolVersionView.Create(
            new("導入済み", installed, directory, Path.Combine(directory, tool.InstalledExecutable)),
            new(new(Package(published), 4), true, false, "fixture"));
        check(View("0.1.14", "0.1.14.1") is { CanUpdate: true, Update: "更新あり" }, "0.1.14 から 0.1.14.1 への更新を案内");
        check(View("0.1.14.1", "0.1.14.1") is { CanUpdate: false, Update: "公開版と同じ" }, "0.1.14.1 同士は同じ版");
        check(View("0.1.14.1", "0.1.14") is { CanUpdate: false, Update: "公開版より新しい" }, "0.1.14.1 から 0.1.14 へ戻さない");
        check(View("0.1.14.0", "0.1.14") is { CanUpdate: false, Update: "公開版と同じ" }, "0.1.14.0 と 0.1.14 を同じ版とみなす");
        check(View("0.1.14.1", "0.1.15") is { CanUpdate: true }, "0.1.14.1 から次のパッチ版 0.1.15 への更新を案内");
        var release = new PublicRelease(new(Package("0.1.14"), 4), true, false, "fixture");
        check(ToolActionPolicy.Evaluate("repair", tool, new("修復が必要", "0.1.14.0", directory, Path.Combine(directory, tool.InstalledExecutable), Repairable: true),
            new("停止中"), release).Enabled, "修復で 0.1.14.0 と 0.1.14 を同じ版として許可");
        check(HostProduct.IsNewer(new(new("host", "KotorinToys", "0.1.26.1", "KotorinToys", "KotorinToys-0.1.26.1-setup.exe", hash, "unsigned-public-build"), 4), "0.1.26"),
            "本体 0.1.26 から 0.1.26.1 を新しい版と判定");
        check(!HostProduct.IsNewer(new(new("host", "KotorinToys", "0.1.26", "KotorinToys", "KotorinToys-0.1.26-setup.exe", hash, "unsigned-public-build"), 4), "0.1.26.0"),
            "本体 0.1.26.0 と 0.1.26 を同じ版とみなし再更新しない");
        Common(check);
    }

    // 共通の版処理（ToolVersion）の直接試験。
    static void Common(Action<bool, string> check)
    {
        check(ToolVersion.IsRelease("0.1.14") && ToolVersion.IsRelease("0.1.14.1") && ToolVersion.IsRelease("1.0.18") &&
            ToolVersion.IsRelease("0.1.14.65535"), "3つの数字と第4セグメント1〜65535を公開版の書式として受け付ける");
        check(!ToolVersion.IsRelease("0.1.14.0") && !ToolVersion.IsRelease("0.1.14.65536") && !ToolVersion.IsRelease("0.1") &&
            !ToolVersion.IsRelease("0.1.14.1.2") && !ToolVersion.IsRelease("v0.1.14") && !ToolVersion.IsRelease(" 0.1.14") &&
            !ToolVersion.IsRelease("0.1.14-beta") && !ToolVersion.IsRelease("") && !ToolVersion.IsRelease(null),
            "4つ目が0・上限超過・桁数不足・5つ以上・接頭辞・空白・接尾辞・空を公開版にしない");
        check(ToolVersion.Compare("0.1.14", "0.1.14.0") == 0 && ToolVersion.Compare("0.1.14", "0.1.14.1") < 0 &&
            ToolVersion.Compare("0.1.14.1", "0.1.15") < 0 && ToolVersion.Compare("0.1.14.2", "0.1.14.10") < 0 &&
            ToolVersion.Compare("1.0.18", "1.0.9") > 0, "3つの数字を4つ目0として数値順に比べる");
        check(new Version("0.1.14") < new Version("0.1.14.0"), "前提：.NETのVersionは0.1.14を0.1.14.0より小さく扱うため正規化が必要");
        check(ToolVersion.Normalize(new Version("0.1.14")) == new Version(0, 1, 14, 0), "比較用に4つ目を0で補う");
        check(ToolVersion.Display(0, 1, 14, 0) == "0.1.14" && ToolVersion.Display(0, 1, 14, 1) == "0.1.14.1" &&
            ToolVersion.Display(new Version("0.1.26.0")) == "0.1.26" && ToolVersion.Display(new Version("0.1.26")) == "0.1.26" &&
            ToolVersion.Display(new Version("0.1.26.3")) == "0.1.26.3", "4つ目が0なら3つの数字、1以上なら4つの数字で表示");
        bool rejected = false;
        try { ToolVersion.Parse("不正"); } catch (IOException) { rejected = true; }
        check(rejected, "解析できない版は入出力エラーとして拒否");
        var self = System.Diagnostics.FileVersionInfo.GetVersionInfo(Environment.ProcessPath!);
        check(ToolVersion.Display(self.FileMajorPart, self.FileMinorPart, self.FileBuildPart, self.FilePrivatePart) ==
            $"{self.FileMajorPart}.{self.FileMinorPart}.{self.FileBuildPart}" && self.FilePrivatePart == 0,
            "FileVersionの4つ目が0のEXEは従来どおり3つの数字で検出");
        var hostVersion = typeof(HostProduct).Assembly.GetName().Version!;
        check(HostProduct.CurrentVersion == hostVersion.ToString(hostVersion.Revision > 0 ? 4 : 3),
            "本体の現在版は訂正番号がある場合に4つ目の数字まで表示する");
        check(WindowTitle.Create() == "KotorinToys - ver " + HostProduct.CurrentVersion, "本体タイトルの版表示を現在版と一致させる");
    }
}
