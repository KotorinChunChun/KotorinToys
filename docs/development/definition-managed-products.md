# 定義だけで追加する標準管理製品（開発者向け）

この拡張に対応した本体に一度更新すれば、共通契約に対応するアプリを追加したり、説明やバージョンを更新したりするたびに本体を再ビルドする必要はない。本体は[config/tools.json](../../config/tools.json)からアプリの候補を、各GitHub Releasesの情報をまとめた[公開情報一覧](../public-release-cache.md)から公開版を取得する。公開mainへの反映と、利用中の本体の更新は別々に行う。ローカルで定義を直しただけでは、公開済みの旧本体はこの拡張に対応しない。

## 新規製品の契約

- 所有者はKotorinChunChunに限定。`repositoryUrl`に実在するHTTPSリポジトリのトップを宣言する。製品名からURLを推測しない。
- `id`は永続キー、`name`はEXEの製品名、`appId`は`KotorinToys.<name>`、`installedExecutable`は`<name>.exe`。既存製品の名前・AppIdを別IDへ流用しない。
- 共通管理契約2のstatus／show／stop／silent-startを実装する。固定CLI引数、同一利用者・セッション・PID照合、正常終了の拒否を維持する。
- Innoの現在ユーザー登録`<appId>_is1`とInstallLocation、導入先のtool.json、EXE製品名／版、unins000.exeを整える。
- 公開は`vX.Y.Z`、`<name>-X.Y.Z-setup.exe`、`<name>-packages.json`。JSONはschemaVersion 1／publishedの製品別台帳にし、製品・AppId・版・ファイル名・SHA-256を一致させる。SHA256SUMSも添付する。
- 公開済みの版を上書きせずに同じ機能の修正版を出す場合は、第4セグメントを付けた`vX.Y.Z.N`（Nは1〜65535）、`<name>-X.Y.Z.N-setup.exe`で公開できる。`X.Y.Z`は`X.Y.Z.0`と同じ版として比べるため、`X.Y.Z.0`とは書かない（tag・台帳・ファイル名とも無視または拒否される）。EXEのFileVersionの4つ目にNを入れる。4つ目が0のEXEは`X.Y.Z`、1以上なら`X.Y.Z.N`として検出し、台帳の版と照合する。規則の正本は[ToolVersion.cs](../../src/KotorinToys/ToolVersion.cs)。MSIXは従来どおり4つの数字の版を使う。
- 単体setupの更新・削除補助は、同梱tool.jsonから新規製品を照合できる共通Maintenanceまたは同等の契約が必要。同梱tool.jsonにもrepositoryUrlと共通管理能力を宣言する。既存データ・履歴は配布物に含めず保持する。

`distributionStatus: unpublished`は候補・使い方・GitHubの案内専用。publishedでも台帳・配布実体を照合できるまでインストールを許可しない。新しいインストーラー形式や未知のMSIX署名・信頼条件は、定義追加だけでは実行できない。HttpSelectorの固定署名付きMSIX経路は従来どおり検証する。

## 信頼とデータの受渡し

ProductIdentityの既存表は後方互換の既定値として残す。新規Innoは検証したToolDefinitionを公開情報・台帳・取得・導入・更新・削除へ明示的に渡す。プロセス全体の許可表を書き換えず、定義を渡さない未知IDは拒否する。

単体自動起動の中断復旧も同じ明示定義で照合する。本体側は非表示になった旧定義を含むKnownToolsを使う。詳細は[自動起動の保守](startup-settings.md)を参照する。

setupの終了コード0だけでは導入成功としない。導入後の欠落ファイル・不正定義・製品名・対象版／検出版の不一致は「要確認」の理由へ残す。修復可能と照合できない配置では、起動や自動修復の条件を緩めず、配布元の修正版setupを案内する。

許可するのは宣言された所有者／リポジトリ／tag／assetだけ。製品名・AppId・容量・SHA-256とGitHub digest、同版差替拒否、パス越境防止を維持する。固定表の既存IDも、別製品へ差し替えられない。

採用後のID・製品名・AppId・MSIX識別・宣言済み公開先は同じ製品へ固定する。新規管理製品は公開先を一旦空にして差し替えることも拒否する。非表示は配列から除外し、旧登録は予約照合・解除用に保持する。

一覧キャッシュと設定・履歴は別データ。オフライン・不正JSON・不正な製品差替・保存失敗では最後の正常一覧を保つ。設定の正本と通信上限は[一覧更新仕様](../online-tool-catalog.md)を参照する。

## 検証

本体テストEXEの`--definition-product-tests`は架空の新規製品・模擬HTTP・無害なテスト配布物で、定義更新、版照合、容量／ハッシュ検証、導入部への引渡し、正常停止を伴う更新、予約解除、フォーム導線、差替・改変拒否を検証する。実インストーラー・実アプリ・利用者設定・OS予約は変更しない。
