; Built by build.ps1, which passes AppVersion.
#define AppName "Monitor Wizard"
#define AppExe "MonitorWizard.exe"
#define AppUrl "https://github.com/JaMinsane/monitor-wizard"

[Setup]
; Identifies the app when updating or uninstalling. Never change it.
AppId={{6E0C6E0B-5C0B-4B0E-9B8F-3D1F7A52C941}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=James Jaramillo
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
VersionInfoVersion={#AppVersion}
; Installs for the current user only, so no administrator rights are needed.
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
; StopApp closes the app instead: its window hides in the tray when asked to close.
CloseApplications=no
SetupIconFile=..\Assets\AppIcon.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\artifacts\release
OutputBaseFilename=MonitorWizard-{#AppVersion}-setup

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[InstallDelete]
; Libraries left by an older version could be loaded by mistake.
Type: files; Name: "{app}\*.dll"

[Files]
Source: "..\artifacts\Monitor Wizard\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
// Ends only the installed copy, which may be hidden in the tray.
procedure StopApp;
var
  Locator, Services, Processes: Variant;
  Path: String;
  I: Integer;
begin
  try
    Path := ExpandConstant('{app}\{#AppExe}');
    StringChangeEx(Path, '\', '\\', True);
    StringChangeEx(Path, '''', '\''', True);
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Services := Locator.ConnectServer('.', 'root\cimv2');
    Processes := Services.ExecQuery('SELECT * FROM Win32_Process WHERE ExecutablePath = ''' + Path + '''');
    for I := 0 to Processes.Count - 1 do
      Processes.ItemIndex(I).Terminate();
    if Processes.Count > 0 then
      Sleep(1000);
  except
    Log('The app could not be stopped: ' + GetExceptionMessage);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopApp;
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    StopApp;
end;
