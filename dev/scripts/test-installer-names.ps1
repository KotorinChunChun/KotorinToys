param(
    [Parameter(Mandatory)][string]$Product,
    [Parameter(Mandatory)][string]$Version,
    [string]$Managed,
    [string]$Standalone
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'distribution-products.ps1')
if (!$Managed -and !$Standalone) { throw '検査するインストーラーを指定してください。' }
foreach ($kind in 'Managed','Standalone') {
    if (!$PSBoundParameters.ContainsKey($kind)) { continue }
    $file = Get-Item -LiteralPath $PSBoundParameters[$kind]
    $expected = Get-ToolInstallerName -Product $Product -Version $Version -Kind $kind
    if ($file -isnot [IO.FileInfo] -or $file.Name -cne $expected) {
        throw "インストーラー名が不一致です。期待値 $expected ／ 実際 $($file.Name)"
    }
    Write-Output "OK $expected"
}
