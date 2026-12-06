KotorinToysはWindowsのツールを一覧から導入・更新するアプリです。実行中のツールは正常終了を確認してから更新し、更新後に起動状態を戻します。

[アプリの概要と使い方](https://github.com/KotorinChunChun/KotorinToys/blob/v0.1.27.1/README.md)

## ダウンロード

Windows 11 x64用です。`KotorinToys-0.1.27.1-setup.exe` をダウンロードしてください。.NETランタイムを同梱しています。インストーラーは未署名です。[Microsoft Edgeでのダウンロード手順](https://github.com/KotorinChunChun/KotorinToys/blob/main/docs/github-release-download-edge.md)

## インストールと更新

開発版は「本体アップデート」から更新できます。旧版でScriptSyncの定義が見つからないときは、セットアップを既存の導入先に上書きしてください。設定・履歴・自動起動の予約は引き継ぎます。

## 主な変更

- 実行中のアプリが終了要求を受けた後、プロセスの終了を確認してから更新します。保存中や接続中で終了できないときは理由を表示し、強制終了しません。
- インストールや更新が失敗した行を選び、「失敗ログをコピー」で理由や終了コードを確認できます。
- サインイン時と手動起動時に、ツールごとの起動結果を記録します。[ログの確認手順](https://github.com/KotorinChunChun/KotorinToys/blob/v0.1.27.1/docs/startup-settings.md#サインイン時にアプリが起動しなかったとき)
- 複数ツールの自動起動をまとめて設定できます。インストールや更新を待つ間も、本体をトレイに格納できます。

[不具合の報告](https://github.com/KotorinChunChun/KotorinToys/issues)
