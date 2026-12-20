更新に失敗したときは、画面下のメッセージか「結果を見る」を押してください。失敗したアプリが先頭に並び、理由の確認と、そのアプリだけの再試行ができます。

[アプリの概要と使い方（README）](https://github.com/KotorinChunChun/KotorinToys/blob/v0.1.28/README.md)

## ダウンロード

Windows 11 x64 向けの開発版です。インストーラーは未署名で、.NET ランタイムを同梱しています。

- **KotorinToys-0.1.28-setup.exe** で新規導入と上書き更新ができます。
- **KotorinToys-SHA256SUMS.txt** はインストーラーの SHA-256 照合用です。
- **KotorinToys-packages.json** は本体が自己更新に使う配布台帳です。

[Microsoft Edgeでのダウンロード手順](https://github.com/KotorinChunChun/KotorinToys/blob/main/docs/github-release-download-edge.md)

## インストール・更新

新規導入はセットアップを実行してください。開発版をお使いの方は「本体アップデート」から更新できます。手動で更新する場合は今と同じ導入先を選んでください。設定・履歴・自動起動の予約を引き継ぎます。

## 更新できないとき

アプリが終了を拒否した場合や、対象のプロセスを確認できない場合は、強制終了せずにそのアプリの更新を見送ります。録音や編集中の作業を保存し、アプリを終了してから「このアプリだけ再試行」を押してください。

## 主な変更

- 「すべてのツールをアップデート」で実行中のアプリが終了するまで待ち、更新後に起動状態を戻す処理を改善しました。停止中のアプリは起動しません。
- インストールや更新の進み具合を画面下に表示します。絞り込みで隠れたアプリの結果も確認できます。記録がある場合は「ログを表示」でインストーラーのログを読めます。
- タスクトレイに格納中の一覧監視を止め、表示中も重複する状態確認を減らしました。

[操作ガイド](https://github.com/KotorinChunChun/KotorinToys/blob/v0.1.28/docs/USERS_GUIDE.md) · [不具合を報告](https://github.com/KotorinChunChun/KotorinToys/issues)
