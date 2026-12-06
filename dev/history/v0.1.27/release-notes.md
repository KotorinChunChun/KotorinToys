本体のサインイン時に、どのツールの起動を試みたかを後から確認できます。複数のツールの自動起動設定もまとめて変更できます。

[アプリの概要と使い方](https://github.com/KotorinChunChun/KotorinToys/blob/v0.1.27/README.md)

## ダウンロード

Windows 11 x64 用です。`KotorinToys-0.1.27-setup.exe` をダウンロードしてください。.NET ランタイムを同梱しています。インストーラーは未署名です。[Edgeでダウンロードする手順](https://github.com/KotorinChunChun/KotorinToys/blob/main/docs/github-release-download-edge.md)

## インストールと更新

開発版をお使いの方は、本体アップデートから更新できます。0.1.25 で子アプリの定義ファイルが見つからずに更新に失敗する場合は、本体をトレイから終了し、このセットアップを既存の導入先に上書きしてください。設定・履歴・自動起動の予約は引き継ぎます。

## 確認範囲

追跡ログはこの版を起動したときから記録します。Windows が本体を起動する前の失敗は、タスク スケジューラの本体タスクで確認してください。

## 主な変更

- 起動ごとに、時刻、起動方式、ツールごとの起動要求と結果を保存します。手動で本体を起動した後もサインイン時の記録を確認できます。[ログの確認手順](https://github.com/KotorinChunChun/KotorinToys/blob/v0.1.27/docs/startup-settings.md#サインイン時にアプリが起動しなかったとき)
- 自動起動設定では、複数のツールを選び、一覧の下で方式を選んで一括適用できます。現在の設定が異なるときは「方式が混在」と表示します。
- インストールや更新の操作待ちもトレイに格納できます。トレイから開き直すと続きの画面に戻れます。

[不具合の報告](https://github.com/KotorinChunChun/KotorinToys/issues)
