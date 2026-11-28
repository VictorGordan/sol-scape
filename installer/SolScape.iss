; SolScape installer (Inno Setup 6). Build with build.ps1, which publishes the app to build\app first.
; Per-user install: no admin rights, no UAC prompt.

#define AppName "SolScape"
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppPublisher "Victor Gordan"
#define AppUrl "https://github.com/VictorGordan/sol-scape"
#define AppExe "SolScape.exe"
#define AppSource "..\build\app"
#define AppIdGuid "{{3E0C9B7A-5F2D-4D61-9C3A-8B1E7A6F2C40}"

[Setup]
AppId={#AppIdGuid}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
DefaultDirName={localappdata}\Programs\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableReadyPage=yes
PrivilegesRequired=lowest
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=SolScape-Setup
SetupIconFile=..\assets\icon\solscape.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; A running SolScape is closed by PrepareToInstall below (an AppMutex check would make silent upgrades give up).
CloseApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
; Only offered on a fresh install. On upgrades the app's own "Start with Windows" setting is left as it is.
Name: "autostart"; Description: "Start SolScape when I sign in to Windows"; GroupDescription: "Options:"; Check: not IsUpgrade

[Files]
Source: "{#AppSource}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#AppSource}\{#AppExe}.config"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"

[Registry]
; Same value the app's "Start with Windows" toggle manages.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "SolScape"; ValueData: """{app}\{#AppExe}"" --background"; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch SolScape"; Flags: nowait postinstall skipifsilent
; Silent installs/upgrades (e.g. updating in place from Settings): start it straight back up in the tray.
Filename: "{app}\{#AppExe}"; Parameters: "--background"; Flags: nowait; Check: WizardSilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExe}"; Flags: runhidden; RunOnceId: "StopSolScape"

[UninstallDelete]
; Rendered wallpapers, preview thumbnails and state: a cache, not user data. Settings in %APPDATA%\SolScape stay.
Type: filesandordirs; Name: "{localappdata}\SolScape"

[Code]
// Already installed for this user (i.e. this is an upgrade or a reinstall).
function IsUpgrade: Boolean;
begin
  Result := RegKeyExists(HKEY_CURRENT_USER,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#AppIdGuid}_is1');
end;

// Close a running SolScape before files are replaced (upgrades/reinstalls).
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(300);
  Result := '';
end;

// Remove autostart even if it was turned on later from the app's settings.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'SolScape');
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run', 'SolScape');
  end;
end;
