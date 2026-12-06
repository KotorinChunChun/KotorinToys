$ErrorActionPreference = 'Stop'
foreach ($project in @('KotorinToys','KotorinToys.Maintenance')) {
    [xml]$definition = Get-Content -LiteralPath (Join-Path $PSScriptRoot "../../src/$project/$project.csproj") -Raw
    $runtime = @($definition.Project.ItemGroup.FrameworkReference | Where-Object { $_.RuntimeFrameworkVersion })
    if ($runtime.Count -ne 1 -or [version]$runtime[0].RuntimeFrameworkVersion -lt [version]'10.0.13' -or $runtime[0].Condition -ne "'`$(SelfContained)' == 'true'" -or $runtime[0].Update -notlike '*Microsoft.NETCore.App*') { throw '本体の自己完結配布は対象FrameworkReferenceに.NET 10.0.13以上を明示してください。' }
}
. (Join-Path $PSScriptRoot 'distribution-products.ps1')
foreach ($file in @('distribution-products.ps1','publish-packages.ps1','build-installers.ps1','publish-releases.ps1','stage-release-source.ps1','test-release-readiness.ps1','install-local.ps1','release-withdrawals.ps1','update-release-index.ps1')) {
    $tokens = $null; $parseErrors = $null
    [void][Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot $file), [ref]$tokens, [ref]$parseErrors)
    if ($parseErrors.Count) { throw "$file のPowerShell構文が不正です。" }
}
# 公開処理は実行せず、実際の引数式を通常版と開発版の両方で展開する。
function Test-ReleaseChannelArguments {
    $tree = [Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'publish-releases.ps1'), [ref]$null, [ref]$null)
    $assignment = $tree.Find({ param($node) $node -is [Management.Automation.Language.AssignmentStatementAst] -and $node.Left.Extent.Text -ceq '$channelArgs' }, $true)
    if (!$assignment) { throw '公開チャンネルの引数が見つかりません。' }
    function Capture-Arguments { @($args) }
    foreach ($prerelease in $true, $false) {
        $target = @{ Prerelease = $prerelease }
        . ([scriptblock]::Create($assignment.Extent.Text))
        $actual = @(Capture-Arguments @channelArgs)
        if ($prerelease -and ($actual.Count -ne 1 -or $actual[0] -cne '--prerelease')) { throw '開発版の引数は1個で渡してください。' }
        if (!$prerelease -and $actual.Count) { throw '通常版には開発版の引数を付けません。' }
    }
}
Test-ReleaseChannelArguments

# 非MSIXの版：X.Y.Z と同じ機能の修正版 X.Y.Z.N を受け付け、X.Y.Z.0 等の非正規な表記を拒否する（ToolVersion.csと同じ規則）。
foreach ($valid in @('0.1.14','0.1.14.1','1.0.18','0.1.14.65535')) { if (-not (Test-ToolReleaseVersion $valid)) { throw "配布版の書式を拒否しました：$valid" } }
foreach ($invalid in @('0.1.14.0','0.1.14.65536','0.1','0.1.14.1.2','v0.1.14',' 0.1.14','0.1.14-beta','')) { if (Test-ToolReleaseVersion $invalid) { throw "非正規な配布版を許可しました：$invalid" } }
if ((Get-ToolFileVersionText ([pscustomobject]@{ FileMajorPart=0; FileMinorPart=1; FileBuildPart=14; FilePrivatePart=0 })) -ne '0.1.14' -or
    (Get-ToolFileVersionText ([pscustomobject]@{ FileMajorPart=0; FileMinorPart=1; FileBuildPart=14; FilePrivatePart=1 })) -ne '0.1.14.1') { throw 'FileVersionの照合表記が不正です。' }
foreach ($file in @('build-installers.ps1','publish-releases.ps1','install-local.ps1')) {
    if ((Get-Content -LiteralPath (Join-Path $PSScriptRoot $file) -Raw) -match "notmatch '\^\d\+\\.\d\+\\.\d\+\$'") { throw "$file に3つの数字だけの製品版検査が残っています。" }
}
$cap = Get-DistributionProduct 'CapchunWindow'
if ($cap.Folder -ne 'CapchunScreen' -or $cap.AppId -ne 'KotorinToys.CapchunScreen' -or $cap.Repository -ne 'CapchunScreen') { throw 'CapchunWindowの固定識別が不正です。' }
if ((Get-DistributionProduct 'ChulipVideo').Repository -ne 'ChulipVideo-CSharp') { throw '別実装へ公開する設定です。' }
$every = Get-DistributionProduct 'EveryDB'
if ($every.Id -ne 'every-db' -or $every.AppId -ne 'KotorinToys.EveryDB' -or $every.Repository -ne 'EveryDB' -or -not $every.Native) { throw 'EveryDBのネイティブ配布識別が不正です。' }
$recorder = Get-DistributionProduct 'OperationRecorder'
if ($recorder.Id -ne 'operation-recorder' -or $recorder.AppId -ne 'KotorinToys.OperationRecorder' -or $recorder.Folder -ne 'OperationRecorder' -or $recorder.Repository -ne 'OperationRecorder' -or $recorder.Native -or $recorder.PackagingScript) { throw 'OperationRecorderの共通C#配布識別が不正です。' }
if ($recorder.Project -ne 'tools/OperationRecorder/src/OperationRecorder/OperationRecorderApp.csproj') { throw "OperationRecorderの配布プロジェクトが採用ソースの配置と一致しません：$($recorder.Project)" }
$rejected = $false
try { Get-DistributionProduct 'ShortcutKeyCounter' | Out-Null } catch { $rejected = $true }
if (-not $rejected) { throw '今回公開しない製品を許可してしまいます。' }
Assert-CommonDistributionProducts @('KotorinToys','LiveTextMarker','SmartPaste','CapchunWindow','ChulipVideo','ChunapTool','EveryDB','OperationRecorder')
$capture = Get-DistributionProduct 'SSCapture'
if ($capture.Id -ne 'ss-capture' -or $capture.AppId -ne 'KotorinToys.SSCapture' -or $capture.PackagingScript -ne 'tools/SSCapture/scripts/package.ps1') { throw 'SSCaptureの固定識別と専用配布入口が不正です。' }
foreach ($file in @('publish-packages.ps1','build-installers.ps1','publish-releases.ps1')) {
    $script = Join-Path $PSScriptRoot $file
    $text = Get-Content -LiteralPath $script -Raw
    if ($text -notmatch "(?m)^\. \(Join-Path \`$PSScriptRoot 'distribution-products.ps1'\)\r?\nAssert-CommonDistributionProducts \`$Products") { throw "$file の共通読込直後に専用配布製品の事前検査がありません。" }
    $ast = [Management.Automation.Language.Parser]::ParseFile($script, [ref]$null, [ref]$null)
    $defaults = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'Products' }
    $allowed = @($defaults.Attributes | Where-Object { $_.TypeName.Name -eq 'ValidateSet' } | ForEach-Object { $_.PositionalArguments.Value })
    if ($allowed -notcontains 'OperationRecorder') { throw "$file がOperationRecorderの共通配布を受け付けません。" }
    if ($defaults.DefaultValue.Extent.Text -match 'SSCapture') { throw "$file の既定対象に専用配布製品が含まれています。" }
    $arguments = @{ Products = @('KotorinToys','SSCapture') }
    if ($file -eq 'build-installers.ps1') { $arguments.PackageDirectory = 'unused-fixture-path' }
    if ($file -eq 'publish-releases.ps1') { $arguments.CatalogPath = 'unused-fixture-path' }
    $message = ''
    try { & $script @arguments | Out-Null } catch { $message = $_.Exception.Message }
    if ($message -notlike '*SSCapture*専用配布*tools/SSCapture/scripts/package.ps1*') { throw "$file が副作用前に専用入口へ誘導しませんでした：$message" }
}

# 本番の分岐を実行し、製品発行・ファイル変更をせずC#用発行入口への到達を確かめる。
function Test-RecorderPublishSelection {
    $script = Join-Path $PSScriptRoot 'publish-packages.ps1'
    $ast = [Management.Automation.Language.Parser]::ParseFile($script, [ref]$null, [ref]$null)
    $selection = $ast.Find({param($node) $node -is [Management.Automation.Language.SwitchStatementAst] -and $node.Condition.Extent.Text -eq '$product'}, $true)
    if (-not $selection) { throw '製品パッケージの発行分岐がありません。' }
    $product = 'OperationRecorder'
    $identity = Get-DistributionProduct $product
    $projectRoot = Split-Path (Split-Path $PSScriptRoot)
    $output = 'unused-operation-recorder-output'
    $calls = [Collections.Generic.List[object]]::new()
    function Publish-Application { param($Project, $Output, $Label, $Extra) $calls.Add(@($Project, $Output, $Label)) }
    function Copy-Required { param($Source, $Destination) }
    & ([scriptblock]::Create($selection.Extent.Text))
    if ($calls.Count -ne 1 -or $calls[0][0] -ne $identity.Project -or $calls[0][1] -ne $output -or $calls[0][2] -ne $product) { throw 'OperationRecorderが共通C#発行入口へ到達しません。' }
}
Test-RecorderPublishSelection

function Test-SnapshotRevisions {
    $repoRoot = Split-Path (Split-Path $PSScriptRoot)
    $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'publish-packages.ps1'), [ref]$null, [ref]$null)
    $reader = $ast.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Get-SnapshotRevision'}, $true)
    if (-not $reader) { throw '採用ソースのコミット読取関数がありません。' }
    . ([scriptblock]::Create($reader.Extent.Text))
    $version = 'v' + (Get-Content -LiteralPath (Join-Path $repoRoot 'catalog/host.json') -Raw | ConvertFrom-Json).version
    $projectRoot = Join-Path $repoRoot ("dev/history/$version/logs/distribution-revision-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $projectRoot | Out-Null
    $manifest = Join-Path $projectRoot 'release-source.json'
    if ($null -ne (Get-SnapshotRevision) -or $null -ne (Get-SnapshotRevision 'OperationRecorder')) { throw '通常配置で採用コミットを捏造しています。' }
    $parent = 'a' * 40; $child = 'b' * 40
    $source = @{ commit = $parent; children = @(@{ path = 'tools/OperationRecorder'; commit = $child }) }
    $source | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifest -Encoding utf8
    if ((Get-SnapshotRevision) -ne $parent -or (Get-SnapshotRevision 'OperationRecorder') -ne $child) { throw '隔離ソースの親・子コミットが取り違えられています。' }
    function Reject-Snapshot([string]$Folder, [string]$Reason) {
        $rejected = $false
        try { Get-SnapshotRevision $Folder | Out-Null } catch { $rejected = $true }
        if (-not $rejected) { throw "採用ソースの不正を拒否しませんでした：$Reason" }
    }
    Reject-Snapshot 'SmartPaste' '対象の子が欠落'
    $source.commit = 'invalid'
    $source | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifest -Encoding utf8
    Reject-Snapshot '' '親SHA不正'
    $source.commit = $parent; $source.children[0].commit = 'invalid'
    $source | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifest -Encoding utf8
    Reject-Snapshot '' '子SHA不正を本体発行でも拒否'
    $source.children[0].commit = $child
    $source.children += @{ path = 'tools/OperationRecorder'; commit = $child }
    $source | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifest -Encoding utf8
    Reject-Snapshot 'OperationRecorder' '子宣言の重複'
    @{ commit = $parent } | ConvertTo-Json | Set-Content -LiteralPath $manifest -Encoding utf8
    Reject-Snapshot '' '子一覧の欠落'
    '{ invalid json' | Set-Content -LiteralPath $manifest -Encoding utf8
    Reject-Snapshot '' 'JSON不正'
}
Test-SnapshotRevisions
Write-Output '配布スクリプト9件の構文・固定配布先・汎用8製品・OperationRecorder共通発行・採用ソースの親子SHAと不正拒否・SSCapture専用経路の副作用前拒否3件：成功'

# 架空のReleaseだけを使い、GitHubの取得・書き込みを行わず訂正索引を検証する。
function Test-WithdrawalIndex {
    $repoRoot = Split-Path (Split-Path $PSScriptRoot)
    $fixture = Join-Path $repoRoot ('dev/history/v0.1.26/logs/withdrawal-index-' + [guid]::NewGuid().ToString('N'))
    New-Item -Path $fixture -ItemType Directory -Force | Out-Null
    $configPath = Join-Path $fixture 'tools.json'
    $apiFixture = Join-Path $fixture 'KotorinToys.json'
    $ledger = Join-Path $fixture 'withdrawals.json'
    $output = Join-Path $fixture 'out.json'
    '{"schemaVersion":1,"tools":[]}' | Set-Content -LiteralPath $configPath -Encoding utf8
    '[{"tag_name":"v1.2.3","draft":false,"prerelease":true,"assets":[]},{"tag_name":"v1.2.3.1","draft":false,"prerelease":true,"assets":[]}]' |
        Set-Content -LiteralPath $apiFixture -Encoding utf8
    $withdrawn = @{ repository = 'KotorinToys'; tag = 'v1.2.3'; prerelease = $true }
    @{ schemaVersion = 1; releases = @($withdrawn) } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $ledger
    & (Join-Path $PSScriptRoot 'update-release-index.ps1') -ConfigPath $configPath -FixtureDirectory $fixture -WithdrawalPath $ledger -OutputPath $output
    $repo = (Get-Content -LiteralPath $output -Raw | ConvertFrom-Json).repositories[0]
    if (!$repo.available -or $repo.releases.Count -ne 1 -or $repo.releases[0].tag_name -ne 'v1.2.3.1' -or
        $repo.withdrawn.Count -ne 1 -or $repo.withdrawn[0].tag_name -ne 'v1.2.3' -or !$repo.withdrawn[0].prerelease) {
        throw '取り下げ済みRelease、訂正版、旧版の公開区分を照合できません。'
    }
    @{ schemaVersion = 1; releases = @($withdrawn, $withdrawn) } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $ledger
    $rejected = $false
    try { & (Join-Path $PSScriptRoot 'update-release-index.ps1') -ConfigPath $configPath -FixtureDirectory $fixture -WithdrawalPath $ledger -OutputPath $output }
    catch { $rejected = $_.Exception.Message -like '*重複*' }
    if (!$rejected) { throw '重複した取り下げ記録を拒否しません。' }
    if (!(Test-ToolReleaseVersion '1.2.3') -or !(Test-ToolReleaseVersion '1.2.3.10') -or (Test-ToolReleaseVersion '1.2.3.0')) {
        throw 'EXEの通常版と訂正版の形式判定が不正です。'
    }
}
Test-WithdrawalIndex
Write-Output '訂正版の番号、取り下げ索引、公開区分の保持：成功'
. (Join-Path $PSScriptRoot 'host-catalog-files.ps1')
function Test-HostCatalogPackaging {
    $tmp=Join-Path ([IO.Path]::GetTempPath()) ("host-catalog-"+[Guid]::NewGuid().ToString('N'))
    try {
        $payload=Join-Path $tmp 'package'; $src=Join-Path $tmp 'source'
        [void][IO.Directory]::CreateDirectory((Join-Path $payload 'catalog'))
        [void][IO.Directory]::CreateDirectory((Join-Path $src 'tools/ScriptSync'))
        $cat=Join-Path $payload 'catalog/tools.json';$def=Join-Path $src 'tools/ScriptSync/tool.json'
        '{"schemaVersion":2,"tools":[{"id":"script-sync","name":"ScriptSync","definition":"tools/ScriptSync/tool.json"}]}'|Set-Content $cat
        '{"schemaVersion":1,"id":"script-sync","name":"ScriptSync"}'|Set-Content $def
        function RejectCatalog([scriptblock]$operation) { $caught=$false;try { & $operation } catch { $caught=$true };if(!$caught){throw '壊れた子定義を配布候補が受理しました。'} }
        RejectCatalog {Assert-HostCatalogFiles $payload}
        Assert-HostCatalogFiles $payload $src
        Assert-HostCatalogFiles $payload
        '{"schemaVersion":1,"id":"wrong","name":"ScriptSync"}'|Set-Content $def
        RejectCatalog {Assert-HostCatalogFiles $payload $src}
        '{"schemaVersion":2,"tools":[{"id":"x","name":"x","definition":"../outside"}]}'|Set-Content $cat
        RejectCatalog {Assert-HostCatalogFiles $payload $src}
    } finally {
        $safe=[IO.Path]::GetFullPath($tmp)
        if ([IO.Path]::GetDirectoryName($safe) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and [IO.Path]::GetFileName($safe) -cmatch '^host-catalog-[0-9a-f]{32}$' -and (Test-Path -LiteralPath $safe)) { Remove-Item -LiteralPath $safe -Recurse -Force }
    }
}
Test-HostCatalogPackaging
Write-Output '同梱カタログの全件コピー、定義欠落・ID不一致・範囲外参照の拒否：成功'
