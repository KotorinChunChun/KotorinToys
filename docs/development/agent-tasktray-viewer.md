# AgentTasktrayViewerの開発連携

`tools/AgentTasktrayViewer` は[子リポジトリ](https://github.com/KotorinChunChun/AgentTasktrayViewer)のサブモジュールです。[開発環境の準備](getting-started.md)に従い、本体が採用したコミットを取得します。

開発版は `catalog/tools.json` と子の `tool.json`、配布版は `config/tools.json` を参照します。管理用には [GitHub Releases](https://github.com/KotorinChunChun/AgentTasktrayViewer/releases) の `AgentTasktrayViewer-版-setup.exe` と製品別の配布台帳を使います。旧MSIXの登録は別に扱います。

通常起動は設定画面を開き、`--startup`／`--hidden`は無表示で常駐する。本体のstatus/show/stopと`--launch-origin`に対応。設定先分離の`--settings-dir`と受信・CLI取得を止める`--passive`は隔離試験用。詳細は[子の連携仕様](../../tools/AgentTasktrayViewer/docs/kotorintoys-integration.md)。

```powershell
cd C:\develop\KotorinToys
dotnet build tools/AgentTasktrayViewer/src/AgentTasktrayViewer.App/AgentTasktrayViewer.App.csproj -c Debug
dotnet build tests/KotorinToys.Tests/KotorinToys.Tests.csproj -c Debug --artifacts-path artifacts/agent-tasktray-viewer
./artifacts/agent-tasktray-viewer/bin/KotorinToys.Tests/debug/KotorinToys.Tests.exe --validate-online-catalog config/tools.json
./artifacts/agent-tasktray-viewer/bin/KotorinToys.Tests/debug/KotorinToys.Tests.exe
./artifacts/agent-tasktray-viewer/bin/KotorinToys.Tests/debug/KotorinToys.Tests.exe --agent-tasktray-viewer-public-check
./artifacts/agent-tasktray-viewer/bin/KotorinToys.Tests/debug/KotorinToys.Tests.exe --agent-tasktray-viewer-ipc
```

通常の回帰試験で子の定義と配布一覧を照合します。公開後の `--agent-tasktray-viewer-public-check` は本体と同じ経路で一覧、台帳、セットアップを取得し、容量とSHA-256を確認します。セットアップは実行しません。

IPC試験は開始時に既存プロセスがないことを確認し、版別logsへ設定を隔離します。OSの予約を変更せず、試験用PIDだけを終了します。試験中の画面ハンドルとタイトルはコマンドラインから照合します。

公開一覧の取得結果でローカル追加が隠れる場合は、開発用のローカル一覧指定で起動する。

```powershell
cd C:\develop\KotorinToys
dotnet run --project src/KotorinToys/KotorinToys.csproj -- --local-catalog
```
