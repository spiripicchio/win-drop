#define AppVersion "1.1.0"
[Setup]
AppId={{A2DEABCD-030E-4C92-BC9D-36F0B76F7FCA}
AppName=WinDrop
AppVersion={#AppVersion}
AppPublisher=WinDrop
VersionInfoVersion={#AppVersion}.0
DefaultDirName={localappdata}\Programs\WinDrop
DefaultGroupName=WinDrop
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
DisableProgramGroupPage=yes
AllowNoIcons=yes
WizardStyle=modern
SetupIconFile=..\WinDrop\Drop.ico
UninstallDisplayIcon={app}\WinDrop.exe
OutputDir=..\release
OutputBaseFilename=WinDrop-{#AppVersion}-Setup-x64
Compression=lzma2/fast
SolidCompression=yes
AppMutex=Local\WinDrop.PhotoReceiver
CloseApplications=no
RestartApplications=no

[Files]
Source: "..\work\payload\WinDrop.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\work\payload\Notices.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\WinDrop"; Filename: "{app}\WinDrop.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\WinDrop.exe"; Description: "Launch WinDrop in the system tray"; Flags: nowait postinstall skipifsilent

[Code]
const
  Suffix = '\WinDrop.exe" --tray';
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

function StartupCommand: String;
begin
  Result := '"' + ExpandConstant('{app}\WinDrop.exe') + '" --tray';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Command: String;
begin
  if (CurStep = ssPostInstall) and RegQueryStringValue(HKCU, RunKey, 'WinDrop', Command) then
    if CompareText(Copy(Command, Length(Command)-Length(Suffix)+1, Length(Suffix)), Suffix) = 0 then
      RegWriteStringValue(HKCU, RunKey, 'WinDrop', StartupCommand);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if (CurUninstallStep = usUninstall) and RegQueryStringValue(HKCU, RunKey, 'WinDrop', Command) then
    if CompareText(Command, StartupCommand) = 0 then
      RegDeleteValue(HKCU, RunKey, 'WinDrop');
end;

