# 収録ツール

各ツールを独立したGitリポジトリとして配置する場所です。

## OfficeAssist

[OfficeAssist](OfficeAssist/README.md)はOfficeの操作を補助する常駐アプリです。最初の機能として、エクスプローラーからExcelシートへの画像ドロップによる挿入を提供します。独立Gitで管理し、公開先未設定のため親にはパス・`update=none`・採用コミットを記録します。ローカル開発カタログへの登録であり、公開配布物や導入済みアプリの更新ではありません。

LiveTextMarker、SmartPaste、SSCapture、ShortcutKeyCounter、CapchunScreen、ChulipVideo、ChunapTool、HttpSelectorの8件を配置しています。それぞれ独立したGitリポジトリを維持し、管理窓口で本体と連携しています。HttpSelectorは署名付きMSIXを必須とし、それ以外の開発管理・正式導入の対応状況は各ツールの資料で確認してください。

## HttpSelector

HttpSelectorを8件目の独立Gitとして収録しています。通常利用・管理は[署名付きMSIXの導入](HttpSelector/docs/INSTALL_MSIX.md)が必須です。MSIX版の起動・表示・状態確認・正常停止に対応し、開発用EXEは隔離試験に限って使用します。子のGit remoteは未設定のため、親にはパスと `update=none`、mode 160000の採用コミットだけを記録します。

## LanCamera

[LanCamera](LanCamera/README.md) は LAN 内のカメラ映像を合成して会議アプリに出力します。開発用にビルドするには、Visual Studio 2022 の C++ ビルドツール（v143）、Windows SDK 10.0.26100.0、.NET 10 SDK を用意し、次のコマンドを実行します。

```powershell
cd C:\develop\KotorinToys\tools\LanCamera
pwsh -File .\build.ps1 -Configuration Release -NoTest
cd C:\develop\KotorinToys
dotnet run --project .\src\KotorinToys -c Release -- --local-catalog
```

「撮影、配信」の LanCamera を開くと撮影が始まります。本体からは現在ユーザー用の管理版を導入できます。[管理用セットアップの生成](LanCamera/tools/Build-ManagedInstaller.ps1)には -KotorinToysRoot で親のルートを指定します。既存の全ユーザー用 MSI とは別に配布し、仮想カメラのシステム登録とファイアウォール設定は変更しません。

## AutoBackup

[AutoBackup](https://github.com/KotorinChunChun/AutoBackup) はフォルダー単位でコピーや7zバックアップを作成します。KotorinToysの自動起動は無表示で待機します。バックアップの実行時刻はAutoBackupで設定してください。
