using System.Text.RegularExpressions;

namespace KotorinToys;

// 非MSIX（Inno等）の製品版の書式・比較・表示を一か所で扱う。MSIXの4つの数字の版はMsixPolicyが扱う。
// 公開版は X.Y.Z、または同じ機能の修正版として X.Y.Z.N（N は1〜65535）とする。
// X.Y.Z は X.Y.Z.0 と同じ版とみなす。X.Y.Z.0 は X.Y.Z と書き、tag・台帳・ファイル名の表記を一つにする。
internal static class ToolVersion
{
    // EXEのFileVersionで表せる第4セグメントの上限。
    public const int MaximumRevision = 65535;

    static readonly Regex Format = new(@"^[0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?$", RegexOptions.CultureInvariant);

    // 公開tag・配布台帳・製品定義に書ける非MSIXの版か。
    public static bool IsRelease(string? value) =>
        value != null && Format.IsMatch(value) && Version.TryParse(value, out var version) &&
        (version.Revision == -1 || version.Revision is >= 1 and <= MaximumRevision);

    // 比較用に解析する。3つの数字の版は4つ目を0として扱う。2つの数字以下の版は従来どおり不足分を0とする。
    public static bool TryParse(string? value, out Version normalized)
    {
        if (!Version.TryParse(value, out var version)) { normalized = new(); return false; }
        normalized = Normalize(version);
        return true;
    }

    public static Version Parse(string value) =>
        TryParse(value, out var version) ? version : throw new IOException("版を確認できません：" + value);

    public static Version Normalize(Version version) =>
        new(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));

    // 負: left が古い、0: 同じ版、正: left が新しい。
    public static int Compare(string left, string right) => Parse(left).CompareTo(Parse(right));

    // 表示・照合用の表記。4つ目が0なら従来どおり3つの数字、1以上なら4つの数字にする。
    public static string Display(int major, int minor, int build, int revision) =>
        revision > 0 ? $"{major}.{minor}.{build}.{revision}" : $"{major}.{minor}.{build}";

    public static string Display(Version version) =>
        Display(version.Major, version.Minor, Math.Max(version.Build, 0), version.Revision);
}
