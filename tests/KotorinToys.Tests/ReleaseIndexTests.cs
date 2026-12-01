using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using KotorinToys;

internal static class ReleaseIndexTests
{
    sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        { token.ThrowIfCancellationRequested(); return Task.FromResult(send(request)); }
    }

    static async Task CheckCorrections(ToolDefinition tool, LocalPackage original, DateTimeOffset now, long length,
        Action<bool, string> check)
    {
        LocalPackage Package(string version) => original with { Version = version, File = $"{tool.Name}-{version}-setup.exe" };
        object Release(string version) => new
        {
            tag_name = "v" + version, draft = false, prerelease = true,
            assets = new[] {
                new { name = Package(version).File, state = "uploaded", size = length,
                    browser_download_url = ReleaseDownloader.Asset(new(Package(version), length), tool).AbsoluteUri,
                    digest = (string?)("sha256:" + original.Sha256) },
                new { name = tool.Name + "-packages.json", state = "uploaded", size = 512L,
                    browser_download_url = $"https://github.com/KotorinChunChun/SmartPaste/releases/download/v{version}/{tool.Name}-packages.json",
                    digest = (string?)null }
            }
        };
        bool removed = false, forced = false;
        int reads = 0;
        string Index(string repository) => JsonSerializer.Serialize(new
        {
            schemaVersion = 1, generatedAt = now, repositories = new[] { new
            {
                name = repository, available = true,
                releases = new[] { Release("1.2.3"), Release("1.2.3.2"), Release("1.2.3.10") },
                withdrawn = removed ? new[] { new { tag_name = "v1.2.3.10", draft = false, prerelease = true } } : []
            } }
        }, ToolCatalog.Json);
        using var client = new PublicReleaseClient(new Handler(request =>
        {
            if (ReleaseIndexFixture.IsIndex(request))
            {
                reads++;
                forced |= request.Headers.CacheControl?.NoCache == true;
                return new(HttpStatusCode.OK) { Content = new StringContent(Index("SmartPaste")) };
            }
            string version = request.RequestUri!.Segments[^2].Trim('v', '/');
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(
                new PackageCatalog(1, "published", [Package(version)]), ToolCatalog.Json)) };
        }), new PublicReleaseCache(utcNow: () => now));

        var first = await client.Check(tool, null);
        check(first.Confirmed && first.Package?.Package.Version == "1.2.3.10", "3成分版と訂正版を数値順で比較して4成分版を照合");
        var authorized = first.Package!;
        await client.RequirePublished(tool, authorized, CancellationToken.None);
        removed = true;
        bool rejected = false;
        try { await client.RequirePublished(tool, authorized, CancellationToken.None); }
        catch (IOException error) { rejected = error.Message.Contains("取り下げ"); }
        check(rejected && forced && reads == 3, "保留していた更新でも実行直前にキャッシュを再照合し、取り下げ版を拒否");
        var current = await client.Check(tool, null);
        check(current.Confirmed && current.Package?.Package.Version == "1.2.3.2", "取り下げ記録と一時的に残ったGitHub資産が重複しても候補から除外");
        using var host = new PublicReleaseClient(new Handler(_ => new(HttpStatusCode.OK)
            { Content = new StringContent(Index("KotorinToys")) }), new PublicReleaseCache(utcNow: () => now));
        check(await host.DetectHostChannel("1.2.3.10") == HostUpdateChannel.Preview, "取り下げ済みの本体版も元の開発版区分を取得");
        check(ReleaseVersion.IsValid("1.2.3.1") && !ReleaseVersion.IsValid("1.2.3.0") &&
            !ReleaseVersion.IsValid("1.2.3.1.1") && ReleaseVersion.IsValid("1.2.3.0", msix: true) &&
            ReleaseVersion.Format(new Version("1.2.3.0")) == "1.2.3" &&
            ReleaseVersion.Format(new Version("1.2.3.10")) == "1.2.3.10", "EXEの初回3成分と訂正版4成分を区別し、MSIXは4成分を維持");
    }

    public static async Task Run(string root, string fixtures, Action<bool, string> check)
    {
        var now = DateTimeOffset.UtcNow;
        var empty = Array.Empty<object>();
        bool Rejected(string json, string repo = "SmartPaste")
        {
            try { PublicReleaseIndex.Releases(json, repo, now); return false; }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or KeyNotFoundException) { return true; }
        }
        check(!Rejected(ReleaseIndexFixture.Json("SmartPaste", empty, now)), "新しい公開一覧の対象リポジトリを選択");
        check(Rejected(ReleaseIndexFixture.Json("SmartPaste", empty, now.AddHours(-25))), "24時間を超えた公開一覧を最新と扱わない");
        check(Rejected(ReleaseIndexFixture.Json("SmartPaste", empty, now.AddMinutes(6))), "未来の公開一覧を拒否");
        check(Rejected(ReleaseIndexFixture.Json("SmartPaste", empty, now, false)), "取得失敗した製品を公開済みにしない");
        check(Rejected(ReleaseIndexFixture.Json("Other", empty, now)), "一覧にない製品を公開済みにしない");
        check(Rejected(ReleaseIndexFixture.Json("SmartPaste", Enumerable.Repeat(new { }, 100).ToArray(), now)), "100件以上の不完全な公開一覧を拒否");
        check(Rejected("{\"schemaVersion\":1,\"schemaVersion\":1,\"generatedAt\":\"" + now.ToString("o") + "\",\"repositories\":[]}"), "重複するJSON項目を拒否");
        check(Rejected(JsonSerializer.Serialize(new { schemaVersion = 1, generatedAt = now, repositories = new[] {
            new { name = "SmartPaste", available = true, releases = empty }, new { name = "SmartPaste", available = true, releases = empty } } })), "同名リポジトリの重複を拒否");
        var maximum = Enumerable.Range(0, OnlineToolCatalog.MaximumTools).Select(i => new { name = "Repo" + i, available = true, releases = empty })
            .Append(new { name = "SmartPaste", available = true, releases = empty }).ToArray();
        check(!Rejected(JsonSerializer.Serialize(new { schemaVersion = 1, generatedAt = now, repositories = maximum })), "128製品と本体の公開先を受け付ける");
        check(Rejected(JsonSerializer.Serialize(new { schemaVersion = 1, generatedAt = now, repositories = maximum.Append(new { name = "Extra", available = true, releases = empty }) })), "対象上限を超える公開先を拒否");

        var tools = ToolCatalog.Load(root);
        var capchun = tools.Single(t => t.Id == "capchun-screen");
        var selected = new[] { tools.Single(t => t.Id == "smart-paste"), tools.Single(t => t.Id == "voice-mixer-spk-router"), capchun };
        byte[] bytes = "release-index-fixture"u8.ToArray();
        string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var packages = selected.ToDictionary(t => t.Name,
            t => new LocalPackage(t.Id, t.Name, "1.2.3", t.AppId, t.Name + "-1.2.3-setup.exe", hash, "unsigned-public-build"));
        string Url(ToolDefinition tool, string file) => $"https://github.com/KotorinChunChun/{ProductIdentity.FromTool(tool)!.Repository}/releases/download/v1.2.3/{file}";
        var index = JsonSerializer.Serialize(new { schemaVersion = 1, generatedAt = now, repositories = selected.Select(tool => new {
            name = tool == capchun ? "CapchunWindow" : ProductIdentity.FromTool(tool)!.Repository, available = true,
            releases = new[] { new { tag_name = "v1.2.3", draft = false, prerelease = true, published_at = now, assets = new[] {
                new { name = tool.Name + "-packages.json", state = "uploaded", size = 512, browser_download_url = Url(tool, tool.Name + "-packages.json"), digest = (string?)null },
                new { name = packages[tool.Name].File, state = "uploaded", size = bytes.Length, browser_download_url = Url(tool, packages[tool.Name].File), digest = (string?)("sha256:" + hash) }
            } } } }) }, ToolCatalog.Json);
        int indexCalls = 0, manifestCalls = 0;
        var cache = new PublicReleaseCache(utcNow: () => now);
        using var client = new PublicReleaseClient(new Handler(request =>
        {
            check(request.RequestUri!.Host != "api.github.com" && request.Headers.Authorization == null, "公開確認はGitHub APIと認証情報を使わない");
            if (ReleaseIndexFixture.IsIndex(request)) { indexCalls++; return new(HttpStatusCode.OK) { Content = new StringContent(index) }; }
            var tool = selected.Single(t => request.RequestUri.AbsoluteUri == Url(t, t.Name + "-packages.json"));
            manifestCalls++;
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new PackageCatalog(1, "published", [packages[tool.Name]]), ToolCatalog.Json)) };
        }), cache);
        var first = await client.Check(selected[0], null);
        var second = await client.Check(selected[1], null);
        check(first.Confirmed && second.Confirmed && indexCalls == 1 && manifestCalls == 2,
            $"複数製品で一覧を1回共有し、各製品の公開台帳を照合（一覧{indexCalls}、台帳{manifestCalls}、1件目={first.Detail}、2件目={second.Detail}）");
        var renamed = await client.Check(capchun, null);
        check(renamed.Confirmed && renamed.Package?.Package == packages[capchun.Name] && indexCalls == 1 && manifestCalls == 3,
            "旧CapchunWindow名の一覧からも新CapchunScreenの配布先を照合");
        using var oldAssetClient = new PublicReleaseClient(new Handler(_ => new(HttpStatusCode.OK)
        {
            Content = new StringContent(index.Replace("/CapchunScreen/releases/", "/CapchunWindow/releases/", StringComparison.Ordinal))
        }));
        check(!(await oldAssetClient.Check(capchun, null)).Confirmed, "旧一覧でもインストーラーの参照先は正規URLだけを許可");
        using var downloader = new ReleaseDownloader(new Handler(request =>
        {
            check(request.RequestUri!.AbsoluteUri == Url(selected[1], packages[selected[1].Name].File), "SpkRouterの固定リリースから取得");
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        }));
        var path = await downloader.Prepare(new(1, [second.Package!]), [selected[1] with { Version = "1.2.3" }], Path.Combine(fixtures, "release-index-spk"));
        check(PackageCatalogReader.Load(path, selected).Packages.Single() == packages[selected[1].Name], "SpkRouterを容量・ハッシュ照合して導入用台帳へ渡す");
        await CheckCorrections(selected[0], packages[selected[0].Name], now, bytes.Length, check);
    }
}
