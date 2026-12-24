using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using KotorinToys;

internal static class OnlineCatalogTests
{
    internal static byte[] Encode(params ToolDefinition[] tools) => JsonSerializer.SerializeToUtf8Bytes(new Catalog(1, tools), ToolCatalog.Json);
    sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }
    sealed class ChunkedContent(byte[] bytes) : HttpContent
    {
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(bytes).AsTask();
    }

    public static async Task Run(string root, string fixtures, Action<bool, string> check)
    {
        void Reject(Action action, string name)
        {
            try { action(); } catch (IOException) { check(true, name); return; }
            throw new Exception("拒否しませんでした：" + name);
        }
        var bytes = File.ReadAllBytes(Path.Combine(root, OnlineToolCatalog.RelativePath));
        var bundled = OnlineToolCatalog.Parse(bytes, root);
        var localTools = ToolCatalog.Load(root);
        var localIds = localTools.Select(t => t.Id).ToArray();
        var bundledIds = bundled.Select(t => t.Id).ToArray();
        const string transcriptionId = "transcription-server";
        string[] localOnly = ["script-sync"];
        string[] bundledOnly = ["talk-recorder", transcriptionId];
        string[] sharedWithDifferentOrder = ["office-assist", "echo-type", "focus-translator"];
        check(localIds.Except(bundledIds).Order().SequenceEqual(localOnly) &&
            bundledIds.Except(localIds).SequenceEqual(bundledOnly) &&
            bundledIds.Except(bundledOnly.Concat(sharedWithDifferentOrder)).SequenceEqual(localIds.Except(localOnly.Concat(sharedWithDifferentOrder))) &&
            sharedWithDifferentOrder.All(id => bundledIds.Contains(id) && localIds.Contains(id)),
            "共通ツールの順序と開発・配布専用ツールを区別");
        var backup = bundled.Single(t => t.Id == "auto-backup");
        var development = localTools.Single(t => t.Id == backup.Id);
        check(backup.Version == development.Version && backup.AppId == "KotorinToys.AutoBackup" &&
            backup.InstalledExecutable == "AutoBackup.exe" && ToolActionPolicy.InstallEntry(backup).Enabled &&
            ProductIdentity.FromTool(backup)?.Repository == "AutoBackup" &&
            backup.Capabilities!.SequenceEqual(["status", "show", "stop", "silent-start"]),
            "AutoBackupの開発版と配布版、導入・自動起動の管理契約が一致");
        AgentTasktrayViewerTests.Registration(root, check);
        LanCameraTests.Registration(root, check);
        var chuwitch = bundled.Single(t => t.Id == "chuwitch-window");
        var selected = localTools.Single(t => t.Id == chuwitch.Id);
        check(chuwitch.Version == selected.Version && chuwitch.AppId == selected.AppId &&
            chuwitch.InstalledExecutable == selected.InstalledExecutable,
            "ChuwitchWindowの配布版・製品ID・導入EXEが採用した子の定義と一致する");
        check(ToolActionPolicy.InstallEntry(chuwitch).Enabled &&
            ToolInstallationRunner.PackageKind(chuwitch) == "inno" &&
            ProductIdentity.FromTool(chuwitch)?.Repository == "ChuwitchWindow" &&
            chuwitch.Capabilities!.Contains("silent-start"),
            "ChuwitchWindowは固定配布元から正式導入でき、管理起動を非表示で行う");
        var rdpManager = bundled.Single(t => t.Id == "rdp-manager");
        check(rdpManager is { AppId: "KotorinToys.RdpManager", InstalledExecutable: "RdpManager.exe", DistributionStatus: "published" } &&
            ProductIdentity.FromTool(rdpManager)?.Repository == "RdpManager" &&
            ToolInstallationRunner.PackageKind(rdpManager) == "inno" && ToolActionPolicy.InstallEntry(rdpManager).Enabled &&
            rdpManager.Runtimes is [{ Kind: "dotnet-desktop", Major: 10, Optional: false }] &&
            rdpManager.Capabilities!.SequenceEqual(["status", "show", "stop", "silent-start"]),
            "RdpManagerの正式導入と管理操作を固定配布元の定義で有効にする");
        var ime = bundled.Single(t => t.Id == "ime-dic-sync");
        var localIme = localTools.Single(t => t.Id == ime.Id);
        check(ime is { AppId: "KotorinToys.ImeDicSync", InstalledExecutable: "ImeDicSync.exe", DistributionStatus: "published" } &&
            ime.Version == localIme.Version && ime.AppId == localIme.AppId &&
            ProductIdentity.FromTool(ime)?.Repository == "ImeDicSync" &&
            ToolInstallationRunner.PackageKind(ime) == "inno" && ToolActionPolicy.InstallEntry(ime).Enabled &&
            ime.Runtimes is [{ Kind: "dotnet-desktop", Major: 10, Optional: false }] &&
            ime.Capabilities!.SequenceEqual(["status", "show", "stop", "silent-start"]),
            "ImeDicSyncの導入先・配布元・管理操作と必須ランタイムを照合");
        check(File.ReadAllText(Path.Combine(root, "contracts", "ManagementEndpoint.Resilient.cs")).ReplaceLineEndings() ==
            File.ReadAllText(Path.Combine(root, "tools", "ImeDicSync", "src", "ImeSync", "Integration", "ManagementEndpoint.cs")).ReplaceLineEndings(),
            "ImeDicSyncの管理窓口が共通契約と一致");
        var transcription = bundled.Single(t => t.Id == transcriptionId);
        check(ToolRepository.Find(transcription)?.AbsoluteUri == "https://github.com/KotorinChunChun/TranscriptionServer" &&
            ToolActionPolicy.InstallEntry(transcription).Enabled &&
            !ToolActionPolicy.Evaluate("start", transcription, new("未導入", null, null, null), new("停止中"), executableExists: true).Enabled,
            "TranscriptionServerは専用インストーラーで導入でき、管理起動は無効");
        var hash = new string('a', 64);
        foreach (var releaseVersion in new[] { "0.1.18", "0.1.25.1" })
        {
            var installer = $"TranscriptionServer-v{releaseVersion}-setup-x64.exe";
            var url = TranscriptionDistribution.Repository + $"/releases/download/v{releaseVersion}/";
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(new[] {
                new { draft = false, prerelease = false, tag_name = "v" + releaseVersion, assets = new[] {
                    new { name = installer, state = "uploaded", size = 5, digest = "sha256:" + hash, browser_download_url = url + installer }
                } }
            }));
            var publication = PublicReleaseMetadata.Select(document.RootElement);
            var candidate = publication.TranscriptionInstaller(transcription, $"{hash}  {installer}\n");
            check(candidate.Package.Version == releaseVersion && candidate.Package.File == installer &&
                ReleaseDownloader.Asset(candidate, transcription).AbsoluteUri == url + installer,
                $"TranscriptionServer {releaseVersion} の固定リリース名と配布URLを照合する");
            Reject(() => publication.TranscriptionInstaller(transcription, $"{new string('b', 64)}  {installer}\n"),
                "GitHubのハッシュと不一致のTranscriptionServerセットアップを拒否する");
        }
        foreach (var (id, name) in new[] { ("voice-mixer-mic-router", "VoiceMixerMicRouter"), ("voice-mixer-spk-router", "VoiceMixerSpkRouter") })
        {
            check(bundled.Count(t => t.Id == id) == 1, name + "をオンライン一覧に重複なく登録");
            var voice = bundled.Single(t => t.Id == id);
            var local = ToolCatalog.Load(root).Single(t => t.Id == id);
            check(voice.Name == name && voice.AppId == "KotorinToys." + name && voice.ToolRoot == "tools/" + name &&
                voice.Executable == local.Executable && voice.InstalledExecutable == name + ".exe" &&
                voice.Capabilities!.SequenceEqual(["status", "show", "stop", "silent-start"]), name + "の独立配置と共通管理契約を保持");
            check(ToolRepository.Find(voice)?.AbsoluteUri == "https://github.com/KotorinChunChun/" + name &&
                ProductIdentity.FromId(id)?.Repository == name, name + "のリンクと配布先を指定GitHubに固定");
            check(ReleaseDownloader.Load(root).Packages.Single(p => p.Package.Id == id).Package.Name == name &&
                voice.DistributionStatus == "published" && !string.IsNullOrWhiteSpace(voice.Summary), name + "の公開台帳と一言解説を登録");
        }
        var tool = bundled[0];
        check(ToolRepository.Find(OnlineToolCatalog.Parse(Encode(tool with { RepositoryUrl = null }), root).Single()) == null,
            "configで公開先を未設定にすると旧固定URLへ補完しない");
        check(ToolRepository.Find(OnlineToolCatalog.Parse(Encode(tool with { RepositoryUrl = "" }), root).Single()) == null,
            "configで空の公開先を指定してリンクを無効化できる");
        var newTool = tool with { Id = "future-tool", Name = "FutureTool", ToolRoot = "tools/FutureTool", AppId = "KotorinToys.FutureTool", DistributionStatus = "unpublished", Summary = "後から追加するツール" };
        check(OnlineToolCatalog.Parse(Encode(newTool), fixtures).Single().Id == newTool.Id, "新ツールの定義を子フォルダーなしで読み込める");
        check(OnlineToolCatalog.Parse(Encode(), root).Length == 0, "空configで全件非表示にできる");
        var capchun = bundled.Single(t => t.Id == "capchun-screen");
        var legacyCapchun = capchun with { RepositoryUrl = "https://github.com/KotorinChunChun/CapchunWindow" };
        var capchunResponse = Encode(legacyCapchun);
        var renamedSource = new ToolCatalogSource(root, Path.Combine(fixtures, "capchun-cache"),
            _ => Task.FromResult(capchunResponse));
        check((await renamedSource.Refresh()).Accepted &&
            ToolRepository.Find(renamedSource.Load().Single())?.AbsoluteUri == capchun.RepositoryUrl,
            "CapchunScreen移行時に旧URLを含む一覧を読み込み正規の配布先を開く");
        capchunResponse = Encode(capchun);
        check((await renamedSource.Refresh()).Accepted, "CapchunWindowの既存一覧を改名後の正規URLへ更新");
        capchunResponse = Encode(capchun with { RepositoryUrl = "https://github.com/KotorinChunChun/OtherApp" });
        check(!(await renamedSource.Refresh()).Accepted, "既知の改名と無関係な配布先への更新を拒否");
        check(OnlineToolCatalog.Parse(new byte[] { 0xef, 0xbb, 0xbf }.Concat(bytes).ToArray(), root).Length == bundled.Length, "UTF-8 BOM付きのconfigも読み込める");
        Reject(() => OnlineToolCatalog.Parse(new byte[OnlineToolCatalog.MaximumBytes + 1], root), "過大なconfigを拒否");
        Reject(() => OnlineToolCatalog.Parse(Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"SchemaVersion\":1,\"tools\":[]}"), root), "大文字小文字を変えた重複プロパティも拒否");
        Reject(() => OnlineToolCatalog.Parse(Encoding.UTF8.GetBytes("{\"schemaVersion\":2,\"tools\":[]}"), root), "未知のconfig形式を拒否");
        Reject(() => OnlineToolCatalog.Parse(Encoding.UTF8.GetBytes("{}"), root), "必須キー欠落を拒否");
        Reject(() => OnlineToolCatalog.Parse(Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"tools\":[],\"commands\":[]}"), root), "未対応のキーを黙って無視しない");
        Reject(() => OnlineToolCatalog.Parse(Encode(tool, tool), root), "重複ツールIDを拒否");
        Reject(() => OnlineToolCatalog.Parse(Encode(tool, newTool with { AppId = tool.AppId }), root), "重複製品識別を拒否");
        Reject(() => OnlineToolCatalog.Parse(Encode(Enumerable.Repeat(newTool, 129).ToArray()), root), "件数上限を検査");
        int invalidIndex = 0;
        foreach (var invalid in new[] { tool with { Id = "host" }, tool with { Id = "dashboard" }, tool with { ToolRoot = "../outside" },
            tool with { ToolRoot = "tools/.." }, tool with { Executable = "../../bad.exe" }, tool with { Executable = "run.ps1" },
            tool with { InstalledExecutable = "../bad.exe" }, tool with { Manual = "run.cmd" }, tool with { Manual = "README.md:evil.md" },
            tool with { RepositoryUrl = "https://example.com/evil" }, tool with { RepositoryUrl = "https://github.com/KotorinChunChun/Tool/issues" },
            tool with { Capabilities = ["arbitrary-command"] }, tool with { Runtimes = null }, tool with { Summary = new string('x', 501) } })
            Reject(() => OnlineToolCatalog.Parse(Encode(invalid), root), "危険または未対応の定義を拒否：ケース" + ++invalidIndex);
        var missing = JsonNode.Parse(bytes)!; missing["tools"]![0]!.AsObject().Remove("summary");
        Reject(() => OnlineToolCatalog.Parse(Encoding.UTF8.GetBytes(missing.ToJsonString()), root), "省略値で必須設定を補完しない");

        var cache = Path.Combine(fixtures, "online-cache");
        var response = Encode(newTool, tool with { Summary = "説明を差し替え" });
        bool offline = false; int requests = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<byte[]> Fetch(CancellationToken token)
        {
            requests++; await gate.Task.WaitAsync(token);
            if (offline) throw new HttpRequestException("オフライン試験");
            return response;
        }
        var source = new ToolCatalogSource(root, cache, Fetch);
        check(source.Load().Length == bundled.Length, "キャッシュなしでは同梱一覧を即時表示");
        var first = source.Refresh(); var duplicate = source.Refresh();
        check(ReferenceEquals(first, duplicate) && requests == 1, "同時のconfig取得を一つに集約");
        gate.SetResult(); var result = await first;
        check(result.Accepted && result.Tools.Select(t => t.Id).SequenceEqual(new[] { newTool.Id, tool.Id }), "追加・削除・並び順を一括反映");
        check(source.KnownTools().Length == bundled.Length + 1, "非表示ツールも既存予約の照合用に保持");
        var cached = File.ReadAllBytes(Path.Combine(cache, "tool-catalog-cache.json"));
        var restarted = new ToolCatalogSource(root, cache, Fetch);
        check(restarted.Load().Length == 2 && restarted.KnownTools().Length == bundled.Length + 1 && restarted.Load()[1].Summary == "説明を差し替え", "再起動後も一覧・説明・旧登録を保持");
        offline = true; result = await restarted.Refresh();
        check(!result.Accepted && restarted.Load().Length == 2 && result.Detail.Contains("取得失敗"), "オフラインで最後の正常一覧を維持し理由を表示");
        check(File.ReadAllBytes(Path.Combine(cache, "tool-catalog-cache.json")).SequenceEqual(cached), "通信失敗でキャッシュを破壊しない");
        offline = false; response = Encoding.UTF8.GetBytes("invalid"); result = await restarted.Refresh();
        check(!result.Accepted && restarted.Load()[0].Id == newTool.Id && File.ReadAllBytes(Path.Combine(cache, "tool-catalog-cache.json")).SequenceEqual(cached), "壊れたJSONを部分採用・保存しない");
        response = Encode(newTool with { AppId = "KotorinToys.Different" }); result = await restarted.Refresh();
        check(!result.Accepted && restarted.Load().Length == 2, "既存IDの製品識別差し替えを拒否");
        response = Encode(tool with { Id = "alias-tool" }); result = await restarted.Refresh();
        check(!result.Accepted, "非表示の旧登録に別IDで同じ製品を重ねない");
        response = Encode(); result = await restarted.Refresh();
        check(result.Accepted && restarted.Load().Length == 0 && restarted.KnownTools().Length == bundled.Length + 1, "全件非表示でも設定照合用の登録を失わない");
        File.WriteAllText(Path.Combine(cache, "tool-catalog-cache.json"), "broken");
        check(new ToolCatalogSource(root, cache, Fetch).Load().Length == bundled.Length, "壊れたキャッシュは同梱一覧へフォールバック");
        File.WriteAllBytes(Path.Combine(cache, "tool-catalog-cache.json"), JsonSerializer.SerializeToUtf8Bytes(new CatalogCache(1, Path.GetFullPath(root), [tool with { AppId = "KotorinToys.Different" }], []), ToolCatalog.Json));
        check(new ToolCatalogSource(root, cache, Fetch).Load().Length == bundled.Length, "製品識別が壊れたキャッシュを採用しない");
        File.WriteAllBytes(Path.Combine(cache, "tool-catalog-cache.json"), JsonSerializer.SerializeToUtf8Bytes(new CatalogCache(1, Path.GetFullPath(root), [tool], [tool]), ToolCatalog.Json));
        check(new ToolCatalogSource(root, cache, Fetch).Load().Length == bundled.Length, "現在一覧と旧登録を重複させたキャッシュを採用しない");
        File.WriteAllBytes(Path.Combine(cache, "tool-catalog-cache.json"), JsonSerializer.SerializeToUtf8Bytes(new CatalogCache(1, fixtures, [newTool], []), ToolCatalog.Json));
        check(new ToolCatalogSource(root, cache, Fetch).Load().Length == bundled.Length, "他の配置ルートのキャッシュを使わない");
        var blocker = Path.Combine(fixtures, "cache-blocker"); File.WriteAllText(blocker, "not a directory");
        var blocked = new ToolCatalogSource(root, blocker, _ => Task.FromResult(Encode(newTool)));
        check(!(await blocked.Refresh()).Accepted && blocked.Load().Length == bundled.Length, "キャッシュ保存失敗時は一覧も切り替えない");
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        try { await source.Refresh(canceled.Token); throw new Exception("取消しませんでした。"); }
        catch (OperationCanceledException) { check(source.Load().Length == 2, "取消時に一覧を変更しない"); }

        using (var client = new ToolCatalogClient(new Handler((request, _) =>
        {
            check(request.RequestUri == OnlineToolCatalog.Source && request.Headers.CacheControl?.NoCache == true, "取得URLは固定HTTPS・キャッシュ再検証を指定");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }))) check((await client.Fetch()).SequenceEqual(bytes), "HTTP取得内容を改変せず検証層へ渡す");
        var exact = new byte[OnlineToolCatalog.MaximumBytes];
        exact[^1] = 1;
        using (var content = new ChunkedContent(exact))
            check((await BoundedHttpBody.Read(content, exact.Length, default))?.SequenceEqual(exact) == true,
                "長さ未指定で上限ちょうどの応答を最後のバイトまで保持");
        using (var content = new ByteArrayContent([1, 2, 3]))
        {
            content.Headers.ContentLength = 1;
            check(await BoundedHttpBody.Read(content, 2, default) == null, "応答の宣言長が実際より小さくても超過を拒否");
        }
        foreach (var status in new[] { HttpStatusCode.NotFound, HttpStatusCode.Forbidden, HttpStatusCode.Redirect, HttpStatusCode.NotModified })
        {
            int sent = 0;
            using var client = new ToolCatalogClient(new Handler((_, _) => { sent++; return Task.FromResult(new HttpResponseMessage(status)); }));
            try { await client.Fetch(); throw new Exception("HTTPエラーを拒否しませんでした。"); }
            catch (IOException) { check(sent == 1, "HTTP失敗・転送・未検証304を拒否：" + status); }
        }
        using (var client = new ToolCatalogClient(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[OnlineToolCatalog.MaximumBytes + 1]) }))))
        {
            try { await client.Fetch(); throw new Exception("容量超過を拒否しませんでした。"); }
            catch (IOException) { check(true, "HTTP容量上限を検査"); }
        }
        using (var client = new ToolCatalogClient(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ChunkedContent(new byte[OnlineToolCatalog.MaximumBytes + 1]) }))))
        {
            try { await client.Fetch(); throw new Exception("長さ未指定の容量超過を拒否しませんでした。"); }
            catch (IOException) { check(true, "Content-LengthのないHTTP応答も読込量で制限"); }
        }
        using (var client = new ToolCatalogClient(new Handler(async (_, token) => { await Task.Delay(Timeout.Infinite, token); return new(HttpStatusCode.OK); })))
        using (var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100)))
        {
            try { await client.Fetch(cancel.Token); throw new Exception("HTTP取得を取消しませんでした。"); }
            catch (OperationCanceledException) { check(true, "取得中の取消をHTTP処理へ伝播"); }
        }
        int installerRequests = 0;
        using (var client = new PublicReleaseClient(new Handler((_, _) => { installerRequests++; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)); })))
        {
            var unpublished = await client.Check(newTool, null);
            check(installerRequests == 0 && !unpublished.Confirmed && unpublished.Package == null && unpublished.Detail.Contains("未公開"), "新規config登録の未公開製品は照合エラーにしない");
            var published = await client.Check(newTool with { DistributionStatus = "published", RepositoryUrl = null }, null);
            check(installerRequests == 0 && !published.Confirmed && published.Package == null && published.Detail.Contains("本体側の対応"), "新規製品でも公開先が未宣言ならインストーラー取得を許可しない");
        }
    }
}
