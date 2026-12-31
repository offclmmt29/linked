; Installs Linked for the current person only, so no administrator rights are needed.
#ifndef Version
  #define Version "1.2.0"
#endif
[Setup]
AppId={{6F0B4A53-9C1E-4B7E-A0D3-5E2C8F1B7D44}
AppName=Linked
AppVersion={#Version}
AppVerName=Linked {#Version}
AppPublisher=Linked
DefaultDirName={localappdata}\Programs\Linked
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
OutputDir=..\dist
OutputBaseFilename=Linked-{#Version}-Setup
SetupIconFile=..\src\Linked.App\linked.ico
UninstallDisplayIcon={app}\Linked.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
RestartApplications=no
VersionInfoVersion={#Version}

[Tasks]
Name: desktop; Description: "Add a shortcut to the desktop"

[InstallDelete]
Type: files; Name: "{app}\*.dll"

[Files]
Source: "..\dist\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\Linked"; Filename: "{app}\Linked.exe"
Name: "{autodesktop}\Linked"; Filename: "{app}\Linked.exe"; Tasks: desktop

[Run]
Filename: "{app}\Linked.exe"; Description: "Open Linked"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Linked.exe"; Flags: nowait; Check: IsUpdate

[Code]
// an update started from inside the app (/SILENT) opens the app again; /VERYSILENT does not
function IsUpdate: Boolean;
var i: Integer;
begin
  Result := WizardSilent;
  for i := 1 to ParamCount do
    if CompareText(ParamStr(i), '/VERYSILENT') = 0 then Result := False;
end;
