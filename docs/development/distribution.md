# 配布の手順と境界

[開発者ガイド](../DEVELOPERS_GUIDE.md)へ戻る。Innoの準備と具体的な生成コマンドは[インストーラー作成](../installer-build.md)、検査は[セキュリティ](../security.md)を参照してください。

## 採用するソース

先に本体のコミットと、Gitリンクが指す各アプリのコミットを確認します。`stage-release-source.ps1`は採用したソースだけをUTF-8のZIPから展開します。作業ツリーの未コミット差分や、子リポジトリの未採用のHEADは配布用ソースに含めません。日本語を含むパスやパス長を考慮し、作業ツリーとは別の短いパスに展開します。

対応製品の正本は[distribution-products.ps1](../../dev/scripts/distribution-products.ps1)です。開発一覧へ登録できることと、親の生成スクリプトがその製品を作成できることは別です。

## 標準Innoの入口

| 工程 | スクリプト |
| --- | --- |
| 自己完結型発行 | publish-packages.ps1 |
| setupと固定ハッシュ台帳の生成 | build-installers.ps1 |
| Releaseの公開 | publish-releases.ps1 |

既定の発行対象は本体・LiveTextMarker・SmartPasteです。CapchunWindow／ChulipVideo／ChunapTool、EveryDB、OperationRecorderなどの指定可否・引数は各スクリプトで確認します。`test-distribution-scripts.ps1`で固定表との整合を検査できます。

publish-releases.ps1は固定アカウント・採用ソース・台帳・ハッシュを確認します。既存Releaseやassetは上書きせず、新しい配布物は新しい版へ進めます。

旧版の取り下げ後に同じ系列から修正版を公開する場合は、[訂正公開の手順](corrected-releases.md)に従います。

## インストーラーの命名と確認

全管理アプリの通常版、開発版、訂正版に適用します。手動で公開する場合や各アプリ専用のスクリプトを使う場合も同じです。

| 用途 | 公開するファイル名 |
| --- | --- |
| 単体専用のEXE | `製品名-Standalone-版-Setup.exe` |
| KotorinToys管理用の標準EXE | `製品名-版-setup.exe` |
| 専用形式 | TranscriptionServerは `TranscriptionServer-v版-setup-x64.exe`、MSIXは製品別の既定名を維持 |

製品名は定義の `name` を使います。例は `FocusTranslator-Standalone-0.5.11-Setup.exe` と `FocusTranslator-0.5.11-setup.exe` です。管理用はKotorinToysから導入できることを表します。本体の同梱を意味しません。

1. 共通のインストーラーを手動でも実行できる場合は管理用の名前で1本だけ配布します。別の登録先や導入方式を持つ単体専用版を配る場合に `Standalone` を付けます。ZIP、ランタイム同梱のFull、Liteなどの区分とは独立です。
2. 署名とハッシュ計算の前に名前を確定し、管理用台帳には管理用だけを登録します。公開済みの旧ファイルは改名・削除しません。
3. 両方を配布するときは、次の例で実際の公開予定ファイルを検査します。製品名・版・パスを対象に置き換えます。管理用がMSIXなら既存のMSIX検査を実行し、単体EXEだけを `-Standalone` で検査します。
4. GitHub Releasesの本文とAssetsの表示名に「単体版」「KotorinToys管理用」と実ファイル名を併記し、下書きで名前・署名・容量・SHA-256を照合します。公開後は本体で管理用を取得できることを確認します。

```powershell
./dev/scripts/test-installer-names.ps1 -Product FocusTranslator -Version 0.5.11 `
    -Standalone ./release/FocusTranslator-Standalone-0.5.11-Setup.exe `
    -Managed ./release/FocusTranslator-0.5.11-setup.exe
```

定義や命名規則を変更したときは、プロジェクトのルートで `./dev/scripts/test-installer-naming-rules.ps1` を実行し、一覧の全製品と訂正版を確認します。

## GitHub Releasesの本文

本文の構成とコピー用のMarkdownは[リリースノートの共通テンプレート](release-notes-template.md)を使います。

本体または管理対象アプリのWindows用インストーラー（EXE、MSI、MSIXなど）を公開するときは、通常版・開発版ともに、GitHub Releasesの本文のダウンロード案内に次のリンクを記載します。管理対象アプリが独自の手順で公開する場合も同じです。

```markdown
[Microsoft Edgeでのダウンロード手順（未署名のインストーラーを含む）](https://github.com/KotorinChunChun/KotorinToys/blob/main/docs/github-release-download-edge.md)
```

未署名のEXEを配布する場合は、リリース本文にも未署名であることを明記します。手順書の警告への対処は、公式リリースが未署名と説明しているEXE向けです。

共通の `publish-releases.ps1` はこのリンクを本文に追加します。個別の公開スクリプトや手動公開では、公開前に本文にリンクがあり、最新版の手順書を開けることを確認します。

## 製品固有の入口

| 製品・方式 | 正本と注意 |
| --- | --- |
| SSCapture | 子のscripts/package.ps1とdev/RELEASE_RULE.md。専用maintenance／transaction付きsetupが必要。親の標準発行・生成・公開は明示指定しても拒否する |
| VoiceMixerMicRouter／SpkRouter | 各子のdev/scripts/Build-Installer.ps1。C#の発行表へ追加しない |
| EveryDB | 子のno-bundle Release入口。サンプル・利用条件・第三者表示と共通maintenanceを扱う |
| OperationRecorder | 親の単独製品指定と子のdocs/release.mdを確認する |
| PPPaint | 子の `dev/installer/New-PPPaintSetup.ps1` で署名付きInnoを生成する。製品別台帳は `kind: pppaint-signed-inno`、`signature: authenticode-signed-inno` とし、本体はGitHubのdigest、実ファイルのSHA-256、固定開発者署名と時刻印を照合する |
| HttpSelector・ScriptSync | 各子の署名付きMSIX経路を維持。汎用Innoへ変換しない |
| ポータブルZIP | [公開情報の検出](../portable-release-publication.md)と正式導入を分離する |

本体へ説明書を同梱する処理と、子のEXEを配布する処理を混同しません。FFmpeg／FFprobe・OneOCR外部ファイル・モデル・仮想音声ドライバー・利用者dataを、未確認のままsetupへ再配布しません。

## 配布物の照合

製品・数値版・AppId・所有者・tag・asset・容量・SHA-256を照合します。GitHubがdigestを返す場合は一致を要求します。同梱台帳と実公開の照合は別であり、取得失敗時の同梱版を最新公開版へ補完しません。

公開情報は[公開情報一覧](../public-release-cache.md)へ集約します。本体を配布する前に、一覧生成のActionsと専用ブランチが正常に公開されていることを確認します。

GitHubと許可されたassetホストのHTTPSだけを使い、時間・容量を制限します。利用者の確認時に固定した対象を取得し、同版内容の差し替えを拒否します。ハッシュと固定配布元の照合は独立したコード署名による発行元保証ではありません。

本体の自己更新に必要な資産・引継ぎ条件は[自己更新の配布仕様](self-update.md)を参照してください。

## 外部依存と記録

FFmpegは製品取得とは別に固定配布元・容量・ハッシュを検査します。停止中の正式SSCaptureへ必要ファイル・ライセンス等を配置し、設定・履歴・PATHを変えません。自己のReleasesへの再配布はしません。

生成・導入検証・公開のログは対象版のlogsへ保存します。`-RecordVersion vX.Y.Z`は記録先の指定であり、製品版を変更する引数ではありません。

生成、署名、外部公開、このPCへの導入・再起動は別工程です。実装や文書更新だけを許可根拠にして実行しません。
