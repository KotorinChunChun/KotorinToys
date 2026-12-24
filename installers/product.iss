#ifndef ProductName
  #error ProductName is required
#endif
[Setup]
AppId={#ProductAppId}
AppName={#ProductName}
AppVersion={#ProductVersion}
DefaultDirName={localappdata}\Programs\{#ProductName}
DefaultGroupName={#ProductName}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
OutputDir={#OutputDirectory}
OutputBaseFilename={#ProductName}-{#ProductVersion}-setup
Compression=lzma2/fast
SolidCompression=yes
SetupLogging=yes
CloseApplications=no
RestartApplications=no
AllowNoIcons=yes
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#ProductName}.exe,0
#if ProductName == "KotorinToys"
SetupIconFile=..\src\KotorinToys\assets\KotorinToys.ico
#endif
WizardStyle=modern
[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
[Files]
Source: "{#Payload}\maintenance\*"; DestDir: "{tmp}\maintenance"; Flags: dontcopy recursesubdirs
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"
[Icons]
Name: "{userprograms}\{#ProductName}"; Filename: "{app}\{#ProductName}.exe"; IconFilename: "{app}\{#ProductName}.exe"; IconIndex: 0
[Code]
var
  MaintenancePrepared, RemovalCompleted: Boolean;
#if ProductName == "KotorinToys"
  OfferHostStartup: Boolean;
#endif
#ifdef RestoreStoppedApp
  RestoreOrigin: String;
function RestoreRequested: Boolean;
var I: Integer;
begin
  Result := RestoreOrigin <> '';
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/NORESTARTAPPLICATIONS') = 0 then Result := False;
end;
<event('CurStepChanged')>
procedure ResumeUpdatedApp(Step: TSetupStep);
var Code, I: Integer; Output: TExecOutput; Args, Detail: String;
begin
  if (Step <> ssDone) or (not RestoreRequested) then Exit;
  Args := '--product "{#ProductName}" --root "' + ExpandConstant('{app}') +
    '/" --operation resume-update --version "{#ProductVersion}" --origin ' + RestoreOrigin;
  if ExecAndCaptureOutput(ExpandConstant('{tmp}\maintenance\KotorinToys.Maintenance.exe'), Args,
     ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code, Output) and (Code = 0) then
    Log('更新後の起動を確認しました。')
  else begin
    Detail := 'インストールは完了しましたが、再起動を確認できません。';
    for I := 0 to GetArrayLength(Output.StdErr) - 1 do Detail := Detail + ' ' + Trim(Output.StdErr[I]);
    Log(Detail);
    if not WizardSilent then MsgBox(Detail, mbInformation, MB_OK);
  end;
end;
#endif
#if ProductName == "KotorinToys"
<event('CurStepChanged')>
procedure SuggestHostStartup(Step: TSetupStep);
var Code: Integer;
begin
  if (Step <> ssDone) or WizardSilent or (not OfferHostStartup) then Exit;
  OfferHostStartup := False;
  if not Exec(ExpandConstant('{app}\KotorinToys.exe'), '--offer-host-startup',
      ExpandConstant('{app}'), SW_SHOWNORMAL, ewWaitUntilTerminated, Code) or (Code <> 0) then
  begin
    Log('本体の自動起動の確認を完了できませんでした。コード ' + IntToStr(Code));
    MsgBox('インストールは完了しました。自動起動は「本体設定・自動起動」で確認してください。', mbInformation, MB_OK);
  end;
end;
#endif
function Maintain(Operation: String): Boolean;
var Code: Integer; Helper, Args: String;
begin
  Helper := ExpandConstant('{app}\maintenance\KotorinToys.Maintenance.exe');
  Args := '--product "{#ProductName}" --root "' + ExpandConstant('{app}') + '/" --operation ' + Operation;
  Result := FileExists(Helper) and Exec(Helper, Args, ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code);
  if Result then Result := Code = 0;
end;
function CheckInstalledProduct: String;
var Code, I: Integer; Helper, Args, Detail: String; Output: TExecOutput;
begin
  Result := '';
  if not FileExists(ExpandConstant('{app}\{#ProductName}.exe')) then Exit;
  try
    ExtractTemporaryFiles('{tmp}\maintenance\*');
    Helper := ExpandConstant('{tmp}\maintenance\KotorinToys.Maintenance.exe');
    Args := '--product "{#ProductName}" --root "' + ExpandConstant('{app}') + '/" --operation update';
    if not ExecAndCaptureOutput(Helper, Args, ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code, Output) then
      Result := '更新の確認プログラムを開始できません。Windowsエラー ' + IntToStr(Code) + '：' + SysErrorMessage(Code)
    else if Code <> 0 then
    begin
      Detail := '';
      for I := 0 to GetArrayLength(Output.StdErr) - 1 do
        if Trim(Output.StdErr[I]) <> '' then begin Detail := Copy(Trim(Output.StdErr[I]), 1, 700); Log(Detail); end;
      if Detail = '' then Detail := '更新の確認プログラムから理由が返りませんでした。';
      Result := Detail + #13#10 + '確認プログラムの終了コード：' + IntToStr(Code);
    end;
#ifdef RestoreStoppedApp
    if Result = '' then
      for I := 0 to GetArrayLength(Output.StdOut) - 1 do begin
        Detail := Trim(Output.StdOut[I]);
        if (Detail = 'KOTORINTOYS_RESTORE=via_kotorintoys') or (Detail = 'KOTORINTOYS_RESTORE=direct_task') or
           (Detail = 'KOTORINTOYS_RESTORE=standalone') or (Detail = 'KOTORINTOYS_RESTORE=host_manual') then
          RestoreOrigin := Copy(Detail, Length('KOTORINTOYS_RESTORE=') + 1, Length(Detail));
      end;
#endif
  except
    Result := '更新の確認プログラムを準備できません。' + GetExceptionMessage;
  end;
  if Result <> '' then begin
    Log(Result);
    Result := Result + #13#10 + 'セットアップログ：' + ExpandConstant('{log}');
  end;
end;
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
#if ProductName == "KotorinToys"
  { 登録はコピー後に作られるため、既存の登録・実体・定義を上書き前に確認する。 }
  OfferHostStartup := (not WizardSilent) and
    (not RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#ProductAppId}_is1')) and
    (not FileExists(ExpandConstant('{app}\KotorinToys.exe'))) and
    (not FileExists(ExpandConstant('{app}\tool.json')));
#endif
  repeat
    Result := CheckInstalledProduct;
    if (Result = '') or WizardSilent then Exit;
    if MsgBox(Result + #13#10#13#10 + '原因を解消したら「再試行」を選んでください。',
      mbError, MB_RETRYCANCEL or MB_DEFBUTTON2) <> IDRETRY then Exit;
  until False;
end;
function InitializeUninstall: Boolean;
begin
  Result := False;
  if not UninstallSilent then
    if MsgBox('{#ProductName}を削除します。設定・履歴は保持し、対象の管理予約だけ整理します。処理中の終了拒否・外部変更時は中止します。', mbConfirmation, MB_YESNO) <> IDYES then Exit;
  Result := Maintain('remove');
  MaintenancePrepared := Result;
  if (not Result) and (not UninstallSilent) then
    MsgBox('正常終了または管理予約の整理を確認できないため削除を中止しました。設定・履歴は削除していません。', mbError, MB_OK);
end;
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usDone then RemovalCompleted := True;
end;
procedure DeinitializeUninstall;
begin
  if MaintenancePrepared and (not RemovalCompleted) and
     FileExists(ExpandConstant('{app}\{#ProductName}.exe')) then
    if not Maintain('recover') then
      Log('取消または失敗後の予約復元を確認できません。管理設定の要対応を確認してください。');
end;
