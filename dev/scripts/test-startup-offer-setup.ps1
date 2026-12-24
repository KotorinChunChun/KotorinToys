param([ValidatePattern('^v\d+\.\d+\.\d+(?:\.\d+)?$')][string]$RecordVersion)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
if (!$RecordVersion) { $RecordVersion = 'v' + (Get-Content "$root/catalog/host.json" -Raw | ConvertFrom-Json).version }
$compiler = Join-Path $root 'artifacts/dependencies/inno-7.1.0/ISCC.exe'
$out = Join-Path $root "dev/history/$RecordVersion/logs/startup-offer-$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $out | Out-Null

# 実際の準備と完了の処理を抽出。OS照会とプロセス起動は模擬し、初期化だけで終了する。
$source = Get-Content -LiteralPath "$root/installers/product.iss" -Raw
$prepare = [regex]::Match($source, '(?ms)^function PrepareToInstall\b.*?^end;').Value
$finish = [regex]::Match($source, "(?ms)^<event\('CurStepChanged'\)>\s*procedure SuggestHostStartup\b.*?^end;").Value
if (!$prepare -or !$finish) { throw 'セットアップの自動起動判定を抽出できません。' }
$code = ($prepare + [Environment]::NewLine + $finish).Replace('WizardSilent','SilentFixture').
    Replace('RegKeyExists(', 'RegisteredFixture(').Replace('FileExists(', 'FileFixture(').
    Replace('ExpandConstant(', 'PathFixture(').Replace('Exec(', 'RecordLaunch(')
$fixture = @'
#define ProductName "KotorinToys"
#define ProductAppId "KotorinToys"
[Setup]
AppName=StartupOfferFixture
AppVersion=1
OutputDir=.
OutputBaseFilename=StartupOfferFixture
PrivilegesRequired=lowest
CreateAppDir=no
Uninstallable=no
[Code]
var
  OfferHostStartup, SilentFixture, Registered, HasExe, HasDefinition: Boolean;
  Launches: Integer;
function CheckInstalledProduct: String;
begin Result := ''; end;
function RegisteredFixture(Hive: Integer; Key: String): Boolean;
begin
  Result := Registered and (Hive = HKCU) and
    (Key = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\KotorinToys_is1');
end;
function PathFixture(Path: String): String;
begin Result := Path; end;
function FileFixture(Path: String): Boolean;
begin
  Result := ((Path = '{app}\KotorinToys.exe') and HasExe) or ((Path = '{app}\tool.json') and HasDefinition);
end;
function RecordLaunch(Path, Params, Dir: String; Show: Integer; Wait: TExecWait; var Code: Integer): Boolean;
begin
  if (Path = '{app}\KotorinToys.exe') and (Params = '--offer-host-startup') and (Dir = '{app}') then
    Launches := Launches + 1
  else Launches := -1;
  Code := 0;
  Result := True;
end;
%CODE%
function Verify(Silent, Existing, Exe, Definition: Boolean; Expected: Integer): Boolean;
var Restart: Boolean;
begin
  SilentFixture := Silent; Registered := Existing; HasExe := Exe; HasDefinition := Definition;
  Launches := 0;
  Result := False;
  if PrepareToInstall(Restart) <> '' then Exit;
  SuggestHostStartup(ssInstall);
  SuggestHostStartup(ssPostInstall);
  if Launches <> 0 then Exit;
  SuggestHostStartup(ssDone);
  SuggestHostStartup(ssDone);
  Result := Launches = Expected;
end;
function InitializeSetup: Boolean;
begin
  Result := False;
  if Verify(False, False, False, False, 1) and Verify(True, False, False, False, 0) and
     Verify(False, True, False, False, 0) and Verify(False, False, True, False, 0) and
     Verify(False, False, False, True, 0) and Verify(False, True, True, True, 0) then
    SaveStringToFile(ExpandConstant('{src}\result.txt'), 'PASS', False);
end;
'@
$fixture.Replace('%CODE%', $code) | Set-Content -LiteralPath "$out/fixture.iss" -Encoding utf8BOM
& $compiler '--quiet-progress' "$out/fixture.iss" *> "$out/compile.log"
if ($LASTEXITCODE) { Get-Content "$out/compile.log" -Tail 10; throw '試験スクリプトのコンパイルに失敗しました。' }
$probe = Start-Process -FilePath "$out/StartupOfferFixture.exe" -WindowStyle Hidden -PassThru -Wait -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/SP-','/NORESTART',"/LOG=`"$out/setup.log`""
# InitializeSetup が False を返すため、セットアップ開始前の終了と判定結果を両方調べる。
if ($probe.ExitCode -ne 1 -or !(Test-Path "$out/result.txt") -or (Get-Content "$out/result.txt" -Raw) -ne 'PASS') {
    throw "セットアップ判定の試験失敗。終了コード $($probe.ExitCode) 記録先 $out"
}
'PASS: 新規・無人・登録のみ・EXEのみ・定義のみ・上書きの6条件。成功完了時に1回だけ本体へ確認を依頼。'
