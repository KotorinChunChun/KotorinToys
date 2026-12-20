# 開発規約

- 質問には回答のみを行い、明確な変更指示なしに変更を始めない。
- PowerShellはpwshを使う。文書とコミットは日本語で記録する。
- READMEは利用者向けの説明書とし、開発手順・進捗・検証報告を本文へ混在させない。[文書の編集方針](docs/development/documentation-policy.md)に従う。
- 版別要求・計画・進捗・報告はdev/history/vX.Y.Z/へ配置する。現行仕様と再現可能な手順はdocsへ置く。
- フェーズごとに適切な検証を行い、問題がなければコミットする。
- アプリの更新では、別の指示がなければ、稼働中の対象を正常終了させ、修正版へ切り替えた後に再起動を確認する。設定・履歴を保持し、変更の影響範囲に応じたテストを済ませてから報告する。
- 公開またはpushを依頼されたら、対象の差分や配布物のセキュリティと機密情報の混入を点検し、未実施の全体テストを完了する。問題があれば修正と再検証を行い、問題がないことを確認してからpushする。
- 本体と管理対象アプリのGitHub Releases本文は、[リリースノートの共通テンプレート](docs/development/release-notes-template.md)に沿って作成する。
- 管理対象アプリの単体専用EXEは `製品名-Standalone-版-Setup.exe` とし、KotorinToys管理用は既存の照合名を維持する。個別公開でも[インストーラーの命名と確認](docs/development/distribution.md#インストーラーの命名と確認)に従う。
- 本体と管理対象アプリの訂正版は[訂正公開の手順](docs/development/corrected-releases.md)に従う。
- 本体または管理対象アプリのWindows用インストーラーをGitHub Releasesに公開するときは、本文にMicrosoft Edge向けダウンロード手順のリンクを記載する。[配布の手順](docs/development/distribution.md#github-releasesの本文)に従う。
- push後、対象がこのPCにKotorinToys管理下で正式導入済みなら、設定・履歴を保持して検証済みの版へ差し替える。稼働していた対象の再起動と更新結果を確認してから報告する。
- 本体と収録ツールのタイトルは[共通タイトル規約](docs/window-title-rule.md)に従う。新規画面もWindowTitle.Createを使用する。
- 本体のアイコンは[共通アイコン規約](docs/app-icon-rule.md)に従う。新規の独自画面もBrandedFormを継承し、採用04の共通ICOを使用する。
- 収録ツールの独立Git管理を維持する。
- 管理対象アプリで問題を見つけたら、対象リポジトリを確認してから、該当アプリの開発セッションに再現条件と確認結果を伝え、調査・修正・検証を依頼する。
- 起動は[共通起動規約](docs/development/startup-settings.md)に従う。通常の引数なし起動は利用者向け画面を表示し、自動・管理起動は`--startup`で無表示とする。新規の自動起動はOFFとし、単体と本体でOS予約を二重管理しない。
- 開発用の秘密情報は `C:\AI\env\<ツール名>\` に保存する。ソース配下や版別ログへ秘密値を置かない。
