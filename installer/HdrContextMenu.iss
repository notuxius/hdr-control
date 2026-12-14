; This bootstrapper delegates installation to Setup.ps1.
#ifndef SourceRoot
  #error SourceRoot is required
#endif
#ifndef AppVersion
  #error AppVersion is required
#endif
#ifndef BuildOutput
  #error BuildOutput is required
#endif

[Setup]
AppId=HdrContextMenu.Bootstrap
AppName=HDR Control
AppVersion={#AppVersion}
AppPublisher=notuxius
AppPublisherURL=https://github.com/notuxius/hdr-control
AppSupportURL=https://github.com/notuxius/hdr-control/issues
AppUpdatesURL=https://github.com/notuxius/hdr-control/releases
VersionInfoVersion={#AppVersion}.0
VersionInfoProductVersion={#AppVersion}.0
VersionInfoProductTextVersion={#AppVersion}
VersionInfoDescription=HDR Control installer
SetupIconFile={#SourceRoot}\HdrEnabled.ico
InfoBeforeFile={#SourceRoot}\LICENSE
OutputDir={#BuildOutput}
OutputBaseFilename=HDR-Control-{#AppVersion}-Setup
WizardStyle=modern
DisableWelcomePage=no
DisableDirPage=yes
DisableProgramGroupPage=yes
CreateAppDir=no
Uninstallable=no
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
Compression=lzma2
SolidCompression=yes
CloseApplications=no
RestartApplications=no
SetupLogging=yes

[Messages]
WelcomeLabel2=This will install [name/ver] for your signed-in Windows account.%n%nThe tray helper will restart. Setup may restart Windows Explorer to activate the desktop menu.%n%nClick Next to continue.

[Files]
Source: "{#SourceRoot}\*"; DestDir: "{tmp}\HdrContextMenu"; Flags: dontcopy noencryption

[Code]
var
  SetupProgress: TOutputMarqueeProgressWizardPage;

procedure InitializeWizard;
begin
  SetupProgress := CreateOutputMarqueeProgressPage('Installing HDR Control',
    'Setup is preparing the app for your Windows account.');
end;

procedure LogWorkerLine(const Line: String; const Error, FirstLine: Boolean);
begin
  Log('HDR Control: ' + Line);
  if not WizardSilent and not Error and
    ((Pos('Checking ', Line) = 1) or (Pos('Verifying ', Line) = 1) or
     (Pos('Stopping ', Line) = 1) or (Pos('Replacing ', Line) = 1) or
     (Pos('Registering ', Line) = 1) or (Pos('Waiting ', Line) = 1) or
     (Pos('Restoring ', Line) = 1) or (Pos('Refreshing ', Line) = 1)) then
    SetupProgress.SetText(Line, '');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  Parameters: String;
begin
  Result := '';
  ExtractTemporaryFiles('{tmp}\HdrContextMenu\*');
  Parameters := '-NoProfile -NonInteractive -STA -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + ExpandConstant('{tmp}\HdrContextMenu\Setup.ps1') + '"';
  if ExpandConstant('{param:NoRestartShell|0}') = '1' then
    Parameters := Parameters + ' -NoRestart';
  if ExpandConstant('{param:InAppUpdate|0}') = '1' then
    Parameters := Parameters + ' -RequireUpgrade';
  if not WizardSilent then begin
    SetupProgress.SetText('Starting Windows PowerShell.', '');
    SetupProgress.Show;
    SetupProgress.Animate;
  end;
  try
    if not ExecAndLogOutput(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Parameters,
      ExpandConstant('{tmp}\HdrContextMenu'), SW_HIDE, ewWaitUntilTerminated, ResultCode, @LogWorkerLine) then
      Result := 'Windows could not start the HDR Control installer. ' + SysErrorMessage(ResultCode)
    else if ResultCode <> 0 then
      Result := 'HDR Control could not be installed. Setup returned error ' + IntToStr(ResultCode) + '.';
  finally
    if not WizardSilent then
      SetupProgress.Hide;
  end;
  if Result <> '' then
    Result := Result + #13#10 + 'Setup log: ' + ExpandConstant('{log}');
end;
