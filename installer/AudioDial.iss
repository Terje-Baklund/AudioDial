#define AppVersion "1.0.8"
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"

[Setup]
AppId={{CB7652D4-4F3E-498C-B8DD-669872E3BC74}
AppName=AudioDial
AppVersion={#AppVersion}
AppPublisher=AudioDial
DefaultDirName={localappdata}\Programs\AudioDial
DefaultGroupName=AudioDial
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
AppMutex=Local\AudioDial.8F1B12A9.Instance
UninstallDisplayIcon={app}\AudioDial.exe
SetupIconFile=..\Assets\AudioDial.ico
OutputDir=..\artifacts\installer
OutputBaseFilename=AudioDial-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
Name: "startup"; Description: "Start AudioDial when I sign in"; Flags: unchecked

[Files]
Source: "..\publish\installer-payload\AudioDial.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\AudioDial"; Filename: "{app}\AudioDial.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\AudioDial"; Filename: "{app}\AudioDial.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\AudioDial.exe"; Description: "Launch AudioDial"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var Existing: String;
begin
  if CurStep = ssPostInstall then begin
    { Preserve an existing AudioDial startup preference and update its path. }
    if WizardIsTaskSelected('startup') or RegQueryStringValue(HKCU, '{#RunKey}', 'AudioDial', Existing) then
      RegWriteStringValue(HKCU, '{#RunKey}', 'AudioDial', '"' + ExpandConstant('{app}\AudioDial.exe') + '"');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var Existing, Installed: String;
begin
  if CurUninstallStep = usUninstall then begin
    Installed := '"' + ExpandConstant('{app}\AudioDial.exe') + '"';
    if RegQueryStringValue(HKCU, '{#RunKey}', 'AudioDial', Existing) then
      if CompareText(Existing, Installed) = 0 then RegDeleteValue(HKCU, '{#RunKey}', 'AudioDial');
  end;
end;
