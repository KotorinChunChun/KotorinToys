# 既存アプリの起動・公開を伴わないファイル名の回帰試験。
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'distribution-products.ps1')
$root = Split-Path (Split-Path $PSScriptRoot)
$tools = (Get-Content -LiteralPath "$root/config/tools.json" -Raw | ConvertFrom-Json).tools
foreach ($tool in $tools) {
    $name = $tool.name
    $version = $tool.version
    $single = Get-ToolInstallerName $name $version Standalone
    if ($single -cne "$name-Standalone-$version-Setup.exe") { throw "単体版の名前が不正です：$single" }
    if ($tool.msix -or $name -eq 'ShortcutKeyCounter') { continue }
    $expected = if ($name -eq 'TranscriptionServer') { "$name-v$version-setup-x64.exe" } else { "$name-$version-setup.exe" }
    if ((Get-ToolInstallerName $name $version Managed) -cne $expected) { throw "管理用の名前が不正です：$name" }
}
if ((Get-ToolInstallerName HttpSelector 0.0.5.0 Standalone) -cne 'HttpSelector-Standalone-0.0.5.0-Setup.exe') { throw 'MSIX製品の単体EXE版を保持できません。' }
if ((Get-ToolInstallerName Example 1.2.3.4 Standalone) -cne 'Example-Standalone-1.2.3.4-Setup.exe') { throw '訂正版の番号を保持できません。' }
Write-Output "命名規則の確認に合格しました（一覧 $($tools.Count) 件）。"
