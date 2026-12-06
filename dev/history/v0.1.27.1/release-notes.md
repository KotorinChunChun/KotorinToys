管理画面で更新などに失敗したツールを選ぶと、理由・終了コードと、保存済みのセットアップログを「失敗ログをコピー」からまとめてコピーできます。上書きセットアップでは、実行中のアプリの正常終了を確認してから更新します。

[アプリの概要と使い方](https://github.com/KotorinChunChun/KotorinToys/blob/v0.1.27.1/README.md)

## ダウンロード

Windows 11 x64 向けの開発版です。インストーラーは未署名で、.NET ランタイムを同梱しています。

- **KotorinToys-0.1.27.1-setup.exe** — 新規導入と上書き更新
- **KotorinToys-SHA256SUMS.txt** — インストーラーの SHA-256 照合用
- **KotorinToys-packages.json** — 自己更新で使う配布台帳

[Microsoft Edgeでのダウンロード手順](https://github.com/KotorinChunChun/KotorinToys/blob/main/docs/github-release-download-edge.md)

## インストール・更新

- 新規導入はセットアップを実行してください。
- 開発版 v0.1.27 からは「本体アップデート」で更新できます。手動で更新する場合は、同じ導入先を指定します。設定・履歴・自動起動の予約を引き継ぎます。

## 確認範囲

- 詳細なセットアップログが保存されていない失敗でも、画面に表示される理由をコピーできます。
- サインイン時の起動記録は本体が起動した時点から残ります。Windows が本体を起動する前の失敗は、タスク スケジューラの本体タスクを確認してください。

## 主な変更

- ツールのインストール・更新・修復・アンインストールで失敗した行から、診断に必要な情報をコピーできます。
- 上書きセットアップで終了に同意できない場合は理由を表示し、アプリの終了後に再試行できます。
- 引き続き、自動起動設定の一括変更、ツールごとの起動結果の確認、操作待ち画面のトレイからの復帰に対応します。

[使い方](https://github.com/KotorinChunChun/KotorinToys/blob/v0.1.27.1/docs/USERS_GUIDE.md) · [不具合を報告](https://github.com/KotorinChunChun/KotorinToys/issues)
