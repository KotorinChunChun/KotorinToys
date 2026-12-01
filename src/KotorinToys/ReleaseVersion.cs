using System.Diagnostics;
using System.Text.RegularExpressions;

namespace KotorinToys;

internal static class ReleaseVersion
{
    const string NumericVersion = @"\A(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2,3}\z";

    internal static bool IsValid(string? value, bool msix = false) =>
        value != null && Regex.IsMatch(value, NumericVersion) && Version.TryParse(value, out var version) &&
        (msix ? version.Revision >= 0 : version.Revision != 0);

    // Windowsのバージョン情報には3成分版も末尾0付きで格納される。
    internal static string Format(Version version) => version.ToString(version.Revision > 0 ? 4 : 3);

    internal static string Format(FileVersionInfo version) =>
        Format(new Version(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart, version.FilePrivatePart));
}
