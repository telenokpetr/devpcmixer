; Small web-only repair for the installed 0.3.13 agent. No process termination,
; runtime replacement, config changes or additional uninstall entry.
#ifndef SourceDir
  #define SourceDir "..\agent\DeckPanel.Agent\wwwroot"
#endif
[Setup]
AppId=DeckPanel-WebPatch-0.3.13-Lite12
AppName=DeckPanel — исправление радио
AppVersion=0.3.13.1
AppPublisher=DeckPanel
DefaultDirName={autopf}\DeckPanel
DisableDirPage=yes
DisableProgramGroupPage=yes
CreateAppDir=no
UsePreviousAppDir=no
Uninstallable=no
CreateUninstallRegKey=no
OutputDir=..\dist
OutputBaseFilename=DeckPanel-RadioFix-Lite12
Compression=lzma2/fast
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
PrivilegesRequired=admin
WizardStyle=modern
SetupIconFile=..\agent\DeckPanel.Agent\Assets\deckpanel.ico
CloseApplications=no
RestartApplications=no

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Files]
Source: "{#SourceDir}\radio.js"; DestDir: "{app}\wwwroot"; Flags: ignoreversion
Source: "{#SourceDir}\lite.html"; DestDir: "{app}\wwwroot"; Flags: ignoreversion
Source: "{#SourceDir}\index.html"; DestDir: "{app}\wwwroot"; Flags: ignoreversion

[Code]
function InitializeSetup(): Boolean;
var Version: String;
begin
  Result := GetVersionNumbersString(ExpandConstant('{autopf}\DeckPanel\DeckPanel.Agent.exe'), Version);
  if Result then Result := Version = '0.3.13.0';
  if not Result then MsgBox('Сначала установите DeckPanel 0.3.13 в стандартную папку. Этот патч обновляет только веб-панель этой версии.', mbError, MB_OK);
end;
