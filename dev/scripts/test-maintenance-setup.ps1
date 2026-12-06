param([Parameter(Mandatory)][string]$PackageDirectory, [Parameter(Mandatory)][string]$RunDirectory)
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot)
$pkg=(Resolve-Path -LiteralPath $PackageDirectory).Path
$dir=[IO.Path]::GetFullPath($RunDirectory)
if (Test-Path -LiteralPath $dir) { throw '既存の試験記録は上書きしません。' }
$src=Join-Path $dir 'source';$dst=Join-Path $dir 'installed';$out=Join-Path $dir 'out';$input=Join-Path $dir 'input'
foreach($new in @($src,$dst,$out,$input)){[void][IO.Directory]::CreateDirectory($new)}
# 専用名のテスト製品とパイプだけを使う。試験インストーラーはアンインストール登録やショートカットを作らない。
$suffix=[Guid]::NewGuid().ToString('N').Substring(0,8);$name="SetupAcceptanceFixture$suffix";$id="setup-acceptance-fixture-$suffix"
if(Get-Process -Name $name -ErrorAction SilentlyContinue){throw '別の同名試験が実行中です。'}
$engine=Join-Path $env:ProgramFiles 'dotnet/dotnet.exe';$compiler=Join-Path $root 'artifacts/dependencies/inno-7.1.0/ISCC.exe'
# v0.1.25の管理窓口を固定したfixtureを使う。アーカイブだけの環境でもGitタグは不要。
Copy-Item -LiteralPath (Join-Path $root 'tests/fixtures/maintenance-legacy/ManagementEndpoint.cs.txt') -Destination (Join-Path $src 'Endpoint.cs')
@"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>WinExe</OutputType><UseWindowsForms>true</UseWindowsForms><TargetFramework>net10.0-windows</TargetFramework><AppHostDotNetSearch>Global</AppHostDotNetSearch><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><AssemblyName>$name</AssemblyName><Product>$name</Product></PropertyGroup></Project>
"@|Set-Content (Join-Path $src 'fixture.csproj')
@"
using KotorinToys.Integration;
internal static class Entry {
 [STAThread] static void Main(string[] args) { using var c = new Control(); using var app = new ApplicationContext();
 using var endpoint = new ManagementEndpoint("$id",c,()=>{},()=>app.ExitThread(),()=>File.Exists(Path.Combine(AppContext.BaseDirectory,"busy"))?"保存処理中です。":null);
 Application.Run(app); }
}
"@|Set-Content (Join-Path $src 'Entry.cs')
$project=Join-Path $src 'fixture.csproj'
foreach($spec in @(@('0.1.25',$dst),@('0.1.27.1',$input))){
    $v=$spec[0];$where=$spec[1]
    & $engine publish $project "-p:Version=$v" -c Release -o $where --nologo *> (Join-Path $dir "build-$v.log")
    if($LASTEXITCODE){throw "試験用アプリのビルドに失敗：$v"}
    $def=[ordered]@{schemaVersion=1;name=$name;id=$id;version=$v;appId="KotorinToys.$name";summary='試験用アプリ';category='試験';manual='README.md';readme='README.md';shortcuts='config/shortcuts.json';executable="$name.exe";installedExecutable="$name.exe";distributionStatus='published';repositoryUrl="https://github.com/KotorinChunChun/$name";supportedEnvironment='windows11-x64';investigationStatus='confirmed';capabilities=@('status','show','stop','silent-start');runtimes=@()}
    $def|ConvertTo-Json|Set-Content (Join-Path $where 'tool.json') -Encoding utf8
}
Copy-Item -LiteralPath (Join-Path $pkg 'maintenance') -Destination $input -Recurse
$iss=[IO.File]::ReadAllText((Join-Path $root 'installers/product.iss')).Replace('[Setup]',"[Setup]`nUninstallable=no").Replace('[Icons]',';[Icons]')
$iss=($iss -split '\r?\n' |Where-Object {$_ -notmatch '^Name: "\{userprograms\}'}) -join [Environment]::NewLine
$script=Join-Path $dir 'fixture.iss';[IO.File]::WriteAllText($script,$iss)
& $compiler '--quiet-progress' '--define=RestoreStoppedApp=1' "--define=ProductName=$name" "--define=ProductAppId=KotorinToys.$name" '--define=ProductVersion=0.1.27.1' "--define=Payload=$input" "--define=OutputDirectory=$out" $script *> (Join-Path $dir 'compile.log');if($LASTEXITCODE){throw '試験setupのコンパイルに失敗'}
$setup=Join-Path $out "$name-0.1.27.1-setup.exe"
function Run-Setup([string]$step,[switch]$Managed){$log=Join-Path $dir "$step.log";$options=@('/VERYSILENT','/SP-','/SUPPRESSMSGBOXES','/NOICONS','/NORESTART','/NOCLOSEAPPLICATIONS',('/DIR="'+$dst+'"'),('/LOG="'+$log+'"'));if($Managed){$options+='/NORESTARTAPPLICATIONS'};$pr=Start-Process -FilePath $setup -ArgumentList $options -WindowStyle Hidden -PassThru; $pr.WaitForExit();return $pr.ExitCode}
Set-Content (Join-Path $dst 'user-history.txt') '保持対象';$original=(Get-FileHash (Join-Path $dst 'user-history.txt')).Hash
$busy=Join-Path $dst 'busy';Set-Content $busy '試験用の終了拒否'
$exe=Join-Path $dst "$name.exe";$oldHash=(Get-FileHash $exe).Hash
$pr=Start-Process -FilePath $exe -WorkingDirectory $dst -WindowStyle Hidden -PassThru
try{
    $helper=Join-Path $pkg 'maintenance/KotorinToys.Maintenance.exe'
    $observation = & $helper --product $name --root $dst --operation inspect-update
    if($LASTEXITCODE -ne 0 -or "$observation" -notmatch "実行中 PID=$($pr.Id)"){throw "試験プロセスが応答しません：$observation"}
    $code=Run-Setup 'refused'
    if($code -ne 7 -or $pr.HasExited -or (Get-FileHash $exe).Hash -ne $oldHash){throw "終了拒否時に保護されませんでした：$code"}
    if((Get-Content (Join-Path $dir 'refused.log') -Raw) -notmatch '保存処理中です。' -or (Get-Content (Join-Path $dir 'refused.log') -Raw) -notmatch '終了コード：22'){throw '終了拒否の具体的理由・補助コードがsetupログにありません。'}
    Remove-Item -LiteralPath $busy
    $code=Run-Setup 'accepted'
    if($code -ne 0 -or !$pr.HasExited -or (Get-Item $exe).VersionInfo.FileVersion -ne '0.1.27.1' -or (Get-FileHash $exe).Hash -ne (Get-FileHash (Join-Path $input "$name.exe")).Hash){throw "旧版が正常終了し更新されませんでした：$code"}
    if((Get-FileHash (Join-Path $dst 'user-history.txt')).Hash -ne $original){throw '既存データが変わりました。'}
    $resumed=@(Get-Process -Name $name -ErrorAction SilentlyContinue)
    if($resumed.Count -ne 1 -or $resumed[0].Path -ne $exe -or $resumed[0].Id -eq $pr.Id){throw '単体セットアップが更新後のプロセスを1件だけ復帰しませんでした。'}
    $check=& $helper --product $name --root $dst --operation inspect-update
    if($LASTEXITCODE -or "$check" -notmatch "実行中 PID=$($resumed[0].Id)"){throw "更新後のIPC未確認：$check"}
    if((Run-Setup 'managed' -Managed) -ne 0 -or (Get-Process -Name $name -ErrorAction SilentlyContinue)){throw '本体経由でインストーラー側が重複起動しました。'}
    if((Run-Setup 'stopped') -ne 0 -or (Get-Process -Name $name -ErrorAction SilentlyContinue)){throw '停止中のアプリを単体setupが起動しました。'}
    if((Get-FileHash (Join-Path $dst 'user-history.txt')).Hash -ne $original){throw '再実行時に履歴が変わりました。'}
    '実setup試験成功。拒否時は変更なし。実行中だけ新PIDで復帰し、停止済み・本体経由は起動せず、履歴一致。'
}finally{
    if(Get-Process -Name $name -ErrorAction SilentlyContinue){
        if(Test-Path -LiteralPath $busy){Remove-Item -LiteralPath $busy}
        & $helper --product $name --root $dst --operation update | Out-Null
    }
}
