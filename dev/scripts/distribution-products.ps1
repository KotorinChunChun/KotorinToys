# 製品名と配布リポジトリ、ソース配置を分ける。任意URLの注入には使わない。
function Get-DistributionProduct([string]$Name) {
    $products = @{
        KotorinToys = @{ Id='host'; AppId='KotorinToys'; Folder=''; Repository='KotorinToys' }
        LiveTextMarker = @{ Id='live-text-marker'; AppId='KotorinToys.LiveTextMarker'; Folder='LiveTextMarker'; Repository='LiveTextMarker' }
        SmartPaste = @{ Id='smart-paste'; AppId='KotorinToys.SmartPaste'; Folder='SmartPaste'; Repository='SmartPaste' }
        SSCapture = @{ Id='ss-capture'; AppId='KotorinToys.SSCapture'; Folder='SSCapture'; Repository='SSCapture'; PackagingScript='tools/SSCapture/scripts/package.ps1' }
        CapchunWindow = @{ Id='capchun-screen'; AppId='KotorinToys.CapchunScreen'; Folder='CapchunScreen'; Repository='CapchunScreen'; Project='tools/CapchunScreen/src/CapchunScreen/CapchunScreen.csproj' }
        ChulipVideo = @{ Id='chulip-video'; AppId='KotorinToys.ChulipVideo'; Folder='ChulipVideo'; Repository='ChulipVideo-CSharp'; Project='tools/ChulipVideo/src/ChulipVideo/ChulipVideo.csproj' }
        EveryDB = @{ Id='every-db'; AppId='KotorinToys.EveryDB'; Folder='EveryDB'; Repository='EveryDB'; Native=$true }
        ChunapTool = @{ Id='chunap-tool'; AppId='KotorinToys.ChunapTool'; Folder='ChunapTool'; Repository='ChunapTool'; Project='tools/ChunapTool/src/ChunapTool/ChunapTool.csproj' }
        OperationRecorder = @{ Id='operation-recorder'; AppId='KotorinToys.OperationRecorder'; Folder='OperationRecorder'; Repository='OperationRecorder'; Project='tools/OperationRecorder/src/OperationRecorder/OperationRecorderApp.csproj' }
    }
    if (-not $products.ContainsKey($Name)) { throw "配布対象外の製品です：$Name" }
    return [pscustomobject]$products[$Name]
}

# 専用maintenanceとtransaction付きsetupを汎用版で置き換えない。全対象を副作用前に確認する。
function Assert-CommonDistributionProducts([string[]]$Names) {
    foreach ($name in $Names) {
        $identity = Get-DistributionProduct $name
        if ($identity.PSObject.Properties['PackagingScript']) {
            throw "$name は専用配布が必要です。$($identity.PackagingScript) と tools/$($identity.Folder)/dev/RELEASE_RULE.md を参照してください。共通経路では生成・公開しません。"
        }
    }
}

# 非MSIXの製品版：X.Y.Z、または同じ機能の修正版 X.Y.Z.N（N は1〜65535）。X.Y.Z.0 は X.Y.Z と書く。
# 本体の src/KotorinToys/ToolVersion.cs と同じ規則。
function Test-ToolReleaseVersion([string]$Version) {
    if ($Version -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+(\.[0-9]+)?$') { return $false }
    $parsed = $null
    if (-not [version]::TryParse($Version, [ref]$parsed)) { return $false }
    return $parsed.Revision -eq -1 -or ($parsed.Revision -ge 1 -and $parsed.Revision -le 65535)
}

# 標準の管理用ファイル名は既存の配布台帳と更新クライアントの契約。
function Get-ToolInstallerName {
    param(
        [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9._-]+$')][string]$Product,
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][ValidateSet('Managed','Standalone')][string]$Kind
    )
    $msixVersion = $Product -in @('HttpSelector','MdVisualizer') -and $Version -cmatch '^[0-9]+\.[0-9]+\.[0-9]+\.0$'
    if (-not (Test-ToolReleaseVersion $Version) -and !$msixVersion) { throw "製品版が不正です：$Version" }
    if ($Kind -eq 'Standalone') { return "$Product-Standalone-$Version-Setup.exe" }
    if ($Product -in @('HttpSelector','MdVisualizer','ShortcutKeyCounter')) { throw '管理用EXEが定義されていない製品です。' }
    if ($Product -eq 'TranscriptionServer') { return "TranscriptionServer-v$Version-setup-x64.exe" }
    return "$Product-$Version-setup.exe"
}

# EXEのFileVersionを配布台帳と照合する表記にする。4つ目が0なら従来どおり3つの数字。
function Get-ToolFileVersionText($Info) {
    $text = "$($Info.FileMajorPart).$($Info.FileMinorPart).$($Info.FileBuildPart)"
    if ($Info.FilePrivatePart -gt 0) { $text += ".$($Info.FilePrivatePart)" }
    return $text
}
