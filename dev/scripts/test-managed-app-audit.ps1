# GitHub・起動中のアプリには接続しない。
. "$PSScriptRoot/get-managed-app-audit.ps1"

function Confirm-Audit($Ok, $Name) {
    if (!$Ok) { throw "点検回帰に失敗 $Name" }
    "PASS $Name"
}
function New-AuditTag($Tag, $Preview=$false, $Draft=$false) {
    @{ tagName=$Tag; isPrerelease=$Preview; isDraft=$Draft; tagCommit=@{oid='abc'} }
}
function New-IndexRelease($Tag, $Preview, $Files) {
    @{ tag_name=$Tag; draft=$false; prerelease=$Preview; assets=@($Files | ForEach-Object {
        @{ name=$_; state='uploaded'; size=500 }
    }) }
}
$tool = @{ id='example'; name='Example'; repositoryUrl='https://github.com/KotorinChunChun/Example'
    version='1.0.8'; distributionStatus='published'; installedExecutable='Example.exe' }
$repository = @{ name='Example'; defaultBranchRef=@{target=@{oid='abc'}}
    issues=@{totalCount=1}; pullRequests=@{totalCount=2}
    releases=@{nodes=@((New-AuditTag 'v1.0.9'),(New-AuditTag 'v1.0.10.1' $true),
        (New-AuditTag 'v1.0.11'),(New-AuditTag 'v1.0.12' $false $true))} }
$excluded = @(@{repository='Example';tag='v1.0.11'})
$current = New-IndexRelease 'v1.0.10.1' $true @('Example-1.0.10.1-setup.exe','Example-packages.json')
$index = @{repositories=@(@{name='Example';available=$true;releases=@((New-IndexRelease 'v1.0.9' $false @()),$current)})}
$cutoff = [datetime]'2026-12-20T10:00:00'
$processList = @(
    @{Id=1;Path='C:\Programs\Example.exe';StartTime=$cutoff.AddDays(-1)},
    @{Id=2;Path='C:\work\dev\history\v1.0.9\logs\app\Example.exe';StartTime=$cutoff.AddDays(-1)},
    @{Id=3;Path='C:\work\dev\history\v1.0.9\logs\app\Other.exe';StartTime=$cutoff.AddDays(-1)},
    @{Id=4;Path='C:\work\dev\history\v1.0.9\logs\app\Example.exe';StartTime=$cutoff.AddMinutes(1)}
)
function Get-ExampleAudit { Get-ManagedAppResult $tool $repository $index $excluded $processList $cutoff }
$r = Get-ExampleAudit
Confirm-Audit ($r.Tag -eq 'v1.0.10.1' -and !$r.Problems.Count) '訂正版を数値比較し、取り下げ・下書きを除外'
Confirm-Audit (!$r.Compare -and $r.OpenIssue -eq 1 -and $r.OpenPR -eq 2) '未解決件数を区別'
Confirm-Audit ($r.TestPid.Count -eq 1 -and $r.TestPid[0] -eq 2) '正式版・別製品・短時間の試験は残留扱いにしない'
$repository.definition = @{text='{"version":"1.0.10.1","id":"example","installedExecutable":"Example.exe","distributionStatus":"unpublished"}'}
Confirm-Audit ((Get-ExampleAudit).Problems -match '製品定義') '公開版と同版の未公開定義を検出'
$repository.definition = @{text='{"version":"1.0.11","distributionStatus":"unpublished"}'}
Confirm-Audit (!(Get-ExampleAudit).Problems.Count) '開発中の次版は区別'
$repository.definition = $null
$repository.defaultBranchRef.target.oid = 'def'
Confirm-Audit ((Get-ExampleAudit).Compare -like '*/compare/v1.0.10.1...def') '公開タグとの比較先'
$current.assets[0].name = 'Example-Standalone-1.0.10.1-Setup.exe'
Confirm-Audit ((Get-ExampleAudit).Problems -match '欠落') '単体版を管理用に採用しない'
$current.assets[0].name = 'Example-1.0.10.1-setup.exe'
$current.assets[1].size = 0
Confirm-Audit ((Get-ExampleAudit).Problems -match 'packages') '空の台帳'
$index.repositories[0].releases = @($current)
Confirm-Audit ((Get-ExampleAudit).Problems -match '未反映 v1.0.9') '通常版の索引欠落'
$tool.repositoryUrl = $null
Confirm-Audit ((Get-ExampleAudit).Problems -match '未登録') 'GitHubにだけ公開'
$tool.id = 'script-sync'
Confirm-Audit (!(Get-ExampleAudit).Problems.Count) '一覧限定のScriptSync'
$repository = $null
Confirm-Audit ((Get-ExampleAudit).Problems -match '不完全') '取得失敗は未確認'
foreach ($sample in @(
    @('http-selector','HttpSelector','0.0.5.0','HttpSelector_0.0.5.0_x64_dev.msix'),
    @('md-visualizer','MdVisualizer','0.0.19.7','MdVisualizer_0.0.19.7_x64.msix'),
    @('shortcut-key-counter','ShortcutKeyCounter','0.1.5','ShortcutKeyCounter-v0.1.5-win-x64.zip'),
    @('transcription-server','TranscriptionServer','0.1.25.1','TranscriptionServer-v0.1.25.1-setup-x64.exe')
)) {
    $entry = New-IndexRelease "v$($sample[2])" $false @($sample[3],'SHA256SUMS.txt')
    Confirm-Audit (!(Get-ManagedReleaseProblem @{id=$sample[0];name=$sample[1]} $entry)) $sample[1]
}
