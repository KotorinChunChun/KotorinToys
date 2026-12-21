# 管理アプリの定期点検

[開発者ガイド](../DEVELOPERS_GUIDE.md)に戻る

公開済みなのに本体で選べない製品や、試験後に残った可能性があるプロセスを調べます。開発PCの既存の定期点検で使います。利用者のアプリに常駐処理を追加せず、インストールやプロセス終了も行いません。

## 手動で確認する

リポジトリにアクセスできる GitHub CLI と PowerShell 7 を使います。プロジェクトのルートで実行します。

```powershell
$result = ./dev/scripts/get-managed-app-audit.ps1
$result | Where-Object { $_.Problems.Count -or $_.TestPid.Count -or $_.OpenPR -or $_.OpenIssue } |
    Format-Table Name,Tag,OpenPR,OpenIssue,TestPid,Problems -Wrap
$result | Where-Object Compare | Select-Object Name,Compare
```

## 読み方

| 項目 | 次に確認すること |
| --- | --- |
| Problems | [公開一覧](../../config/tools.json)、[取り下げ台帳](../../config/withdrawn-releases.json)、公開索引、子の製品定義と資産名を確認します。公開直後は[索引の更新状況](https://github.com/KotorinChunChun/KotorinToys/actions/workflows/release-index.yml)を先に確認します。 |
| Compare | 最新の公開タグと既定ブランチの比較を開き、製品の修正と文書・試験だけの変更を区別します。別系列の変更も表示されることがあります。 |
| OpenPR・OpenIssue | 未解決件数です。PRには下書きも含みます。採否を判断する前に、既定ブランチへの反映済みの変更と競合を調べます。 |
| TestPid | 版別の試験ログ配下から起動し、1時間を超えて稼働している同名EXEの候補です。開始時刻とパス、試験の進行状況を再確認してください。PIDだけで停止しないでください。 |

公開中の `main` と開発一覧を合わせ、開発一覧だけにある製品の公開先は [.gitmodules](../../.gitmodules) から特定します。ScriptSyncは一覧掲載のみ、ShortcutKeyCounterはZIP配布として扱います。取り下げと下書きを除き、通常版・開発版ごとに最新のタグが索引にあるか確認します。Tagは両区分で最も新しい数値版です。個別PCの更新候補を選ぶときは導入した区分と照合してください。

点検は公開情報の読み取り3回と、一括したGraphQL照会を行います。公開履歴が100件を超えた場合や取得に失敗した場合は、対象を個別に照合してください。ファイル名と容量の点検だけで配布物の安全性は確認できません。公開前には[配布の手順](distribution.md)に従い、製品、台帳、実ファイルを照合します。

## 点検処理のテスト

`./dev/scripts/test-managed-app-audit.ps1` は架空の公開情報とプロセスを使います。GitHubとの通信や実アプリの起動は行いません。
