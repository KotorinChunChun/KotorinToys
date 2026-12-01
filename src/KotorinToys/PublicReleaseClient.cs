using System.Text.Json;

namespace KotorinToys;

internal sealed record PortablePublication(string Version, DateTimeOffset? PublishedAt, string DownloadUrl, long Length, string Sha256);
internal sealed record PublicRelease(ReleasePackage? Package, bool Confirmed, bool Prerelease, string Detail,
    PortablePublication? Portable = null, ReleaseProblem Problem = ReleaseProblem.None,
    DateTimeOffset? FetchedAt = null, bool Cached = false, DateTimeOffset? RetryAt = null);

internal sealed partial class PublicReleaseClient : IDisposable
{
    readonly HttpClient client;
    readonly PublicReleaseCache cache;
    public PublicReleaseClient(HttpMessageHandler? handler = null, PublicReleaseCache? cache = null)
    {
        // 注入HTTPは通常利用の共有/永続キャッシュへ接続しない。
        this.cache = cache ?? (handler == null ? PublicReleaseCache.Shared : new PublicReleaseCache());
        client = new(handler ?? new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("KotorinToys/0.1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public async Task<PublicRelease> Check(ToolDefinition tool, ReleasePackage? fallback, CancellationToken cancellation = default)
    {
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (tool.Msix != null) return await CheckMsix(tool, fallback, cancellation);
            if (TranscriptionDistribution.Supports(tool)) return await CheckCore(tool, fallback, false, false, cancellation);
            if (tool.DistributionStatus != "published")
            {
                if (tool.Id == "shortcut-key-counter" && tool.Name == "ShortcutKeyCounter" &&
                    tool.AppId == "KotorinToys.ShortcutKeyCounter" && tool.Msix == null)
                    return await CheckPortable(tool, cancellation);
                return new(null, false, false, "本体対応インストーラーは未公開です。ポータブル版・開発版の利用方法は「使い方」を確認してください。", Problem: ReleaseProblem.Unpublished);
            }
            if (ProductIdentity.FromTool(tool) is not { } product || product.Name != tool.Name || product.AppId != tool.AppId || tool.Id == "host")
                return new(null, false, false, "この製品のインストーラー管理には本体側の対応が必要です。「GitHubを開く」から配布方法を確認してください。", Problem: ReleaseProblem.Unsupported);
            return await CheckCore(tool, fallback, true, false, cancellation);
        }
        catch (OperationCanceledException) { throw; }
    }

    public Task<PublicRelease> CheckHost(bool includePrerelease = false, CancellationToken cancellation = default) =>
        CheckCore(HostProduct.Definition, null, includePrerelease, true, cancellation);

    public Task<PublicRelease> CheckHostChannel(HostUpdateChannel channel, CancellationToken cancellation = default)
    {
        if (channel is not (HostUpdateChannel.Stable or HostUpdateChannel.Preview)) throw new IOException("確認する更新チャネルが不明です。");
        return CheckCore(HostProduct.Definition, null, true, true, cancellation, channel == HostUpdateChannel.Preview);
    }

    public async Task<HostUpdateChannel> DetectHostChannel(string currentVersion, CancellationToken cancellation = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        var text = await Read(PublicReleaseIndex.Source, PublicReleaseIndex.MaximumBytes, deadline.Token);
        var list = PublicReleaseIndex.Releases(text.Value, "KotorinToys", cache.UtcNow, includeWithdrawn: true);
        return PublicReleaseMetadata.HostChannel(list, currentVersion);
    }

    async Task<PublicRelease> CheckCore(ToolDefinition tool, ReleasePackage? fallback, bool includePrerelease, bool hostUpdate, CancellationToken cancellation, bool? exactPrerelease = null)
    {
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(45));
            var token = deadline.Token;
            var repository = ProductIdentity.FromTool(tool)?.Repository ?? throw new IOException("公開製品の検証済み配布先がありません。");
            if (TranscriptionDistribution.Supports(tool))
            {
                var listing = await Read(PublicReleaseIndex.Source, PublicReleaseIndex.MaximumBytes, token);
                var releases = PublicReleaseIndex.Releases(listing.Value, repository, cache.UtcNow, allowMissing: true);
                // 公開一覧の生成が新しい定義に追いつくまでは、この製品の固定APIをキャッシュして使う。
                if (releases.ValueKind == JsonValueKind.Undefined)
                {
                    listing = await Read(TranscriptionDistribution.Releases, PublicReleaseIndex.MaximumBytes, token);
                    using var document = JsonDocument.Parse(listing.Value);
                    releases = document.RootElement.Clone();
                }
                var release = PublicReleaseMetadata.Select(releases, includePrerelease: false);
                var checksums = release.Asset(tool, "SHA256SUMS.txt");
                var checksumText = await Read(new(checksums.GetProperty("browser_download_url").GetString()!), 32768, token);
                var transcription = release.TranscriptionInstaller(tool, checksumText.Value);
                return Confirmed(transcription, false, "GitHub公開版とSHA256SUMSを照合しました。", null, listing, checksumText);
            }
            var listText = await Read(PublicReleaseIndex.Source, PublicReleaseIndex.MaximumBytes, token);
            bool renamedCapchun = tool.Id == "capchun-screen";
            var list = PublicReleaseIndex.Releases(listText.Value, repository, cache.UtcNow, allowMissing: renamedCapchun);
            if (renamedCapchun && list.ValueKind == JsonValueKind.Undefined)
                list = PublicReleaseIndex.Releases(listText.Value, "CapchunWindow", cache.UtcNow);
            var latest = PublicReleaseMetadata.Select(list, includePrerelease, exactPrerelease: exactPrerelease);
            var manifest = latest.Asset(tool, tool.Name + "-packages.json");
            var installer = latest.Asset(tool, $"{tool.Name}-{latest.Version}-setup.exe");
            if (manifest.GetProperty("size").GetInt64() is <= 0 or > 32768) throw new IOException("公開台帳の容量が不正です。");
            var json = await Read(new(manifest.GetProperty("browser_download_url").GetString()!), 32768, token);
            var item = latest.Package(tool, json.Value, installer, fallback, hostUpdate);
            bool prerelease = latest.Prerelease;
            string detail = PppaintDistribution.Supports(tool)
                ? "GitHub公開版・配布台帳照合済み。固定Authenticode署名・時刻印は導入前に照合します。"
                : "GitHub公開版・配布台帳照合済み。未署名です。";
            return Confirmed(item, prerelease, detail, null, listText, json);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OperationCanceledException or ArgumentException)
        {
            cancellation.ThrowIfCancellationRequested();
            return Failed(fallback, (hostUpdate ? "本体公開版の確認失敗：" : "公開確認失敗。表示版は同梱台帳です："), ex);
        }
    }

    static PublicRelease Confirmed(ReleasePackage? package, bool prerelease, string detail, PortablePublication? portable,
        params PublicReleaseText[] texts)
    {
        var fetched = texts.Min(t => t.FetchedAt);
        bool cached = texts.Any(t => t.Cached);
        detail += cached ? $" 公開情報キャッシュ：{ReleaseProblems.JapanTime(fetched)}取得（日本時間・5分間有効）。"
            : $" 公開情報取得：{ReleaseProblems.JapanTime(fetched)}（日本時間）。";
        return new(package, true, prerelease, detail, portable, FetchedAt: fetched, Cached: cached);
    }

    static PublicRelease Failed(ReleasePackage? fallback, string prefix, Exception error) =>
        new(fallback, false, false, prefix + error.Message, Problem: ReleaseProblems.From(error), RetryAt: (error as ReleaseReadException)?.RetryAt);

    public void Dispose() => client.Dispose();
}
