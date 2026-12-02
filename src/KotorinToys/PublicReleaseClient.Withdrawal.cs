using System.Text.Json;

namespace KotorinToys;

internal sealed partial class PublicReleaseClient
{
    // 許可済みの固定版だけを実行する。キャッシュや同梱台帳の配布情報を実行許可に流用しない。
    internal async Task RequirePublished(ToolDefinition tool, ReleasePackage item, CancellationToken cancellation)
    {
        var repository = ProductIdentity.FromTool(tool)?.Repository ?? throw new IOException("公開製品を照合できません。");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var index = await Read(PublicReleaseIndex.Source, PublicReleaseIndex.MaximumBytes, deadline.Token, forceRefresh: true);
        var list = PublicReleaseIndex.Releases(index.Value, repository, cache.UtcNow, allowMissing: tool.Id == "capchun-screen");
        if (list.ValueKind == JsonValueKind.Undefined)
            list = PublicReleaseIndex.Releases(index.Value, "CapchunWindow", cache.UtcNow);

        var candidates = list.EnumerateArray().Where(release => !release.GetProperty("draft").GetBoolean() &&
            release.GetProperty("tag_name").GetString() == "v" + item.Package.Version).ToArray();
        if (candidates.Length != 1)
            throw new IOException("指定版は現在の公開一覧にありません。取り下げ済みの版はインストールできません。");
        var expected = ReleaseDownloader.Asset(item, tool).AbsoluteUri;
        var assets = candidates[0].GetProperty("assets").EnumerateArray().Where(asset =>
            asset.GetProperty("name").GetString() == item.Package.File).ToArray();
        if (assets.Length != 1 || assets[0].GetProperty("state").GetString() != "uploaded" ||
            assets[0].GetProperty("browser_download_url").GetString() != expected || assets[0].GetProperty("size").GetInt64() != item.Length ||
            assets[0].TryGetProperty("digest", out var digest) && digest.ValueKind == JsonValueKind.String &&
                !string.Equals(digest.GetString(), "sha256:" + item.Package.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new IOException("公開配布物が変わりました。公開情報を確認してからやり直してください。");
    }
}
