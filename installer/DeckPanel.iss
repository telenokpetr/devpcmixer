; Установщик DeckPanel Agent для Windows. Собирается в CI (job installer) командой:
;   iscc /DAppVersion=0.1.0 /DSourceDir=..\publish installer\DeckPanel.iss
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish"
#endif

[Setup]
AppId={{6F0B8C3E-5D0F-4B7B-9C55-0DECC0DE0001}
AppName=DeckPanel
AppVersion={#AppVersion}
AppPublisher=DeckPanel
DefaultDirName={autopf}\DeckPanel
DefaultGroupName=DeckPanel
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=DeckPanel-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
; Агенту нужны права администратора для датчиков (температуры, частоты), правила брандмауэра тоже требуют их
PrivilegesRequired=admin
UninstallDisplayIcon={app}\DeckPanel.Agent.exe
WizardStyle=modern
SetupIconFile=..\agent\DeckPanel.Agent\Assets\deckpanel.ico
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "Ярлык на рабочем столе"; GroupDescription: "Ярлыки:"
Name: "autostart"; Description: "Запускать DeckPanel при входе в Windows"; GroupDescription: "Запуск:"
Name: "firewall"; Description: "Разрешить подключение планшета и телефона в домашней сети (правило брандмауэра, порты 4780 и 4781)"; GroupDescription: "Сеть:"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion
; Windows enumerates SCR files in its system folder. Only the tiny native launcher
; belongs there; the renderer and its private runtime remain in {app}.
Source: "{#SourceDir}\DeckPanel.scr"; DestDir: "{sys}"; Flags: ignoreversion

[Icons]
Name: "{group}\DeckPanel"; Filename: "{app}\DeckPanel.Agent.exe"
Name: "{group}\DeckPanel (от администратора)"; Filename: "{app}\DeckPanel.Agent.exe"; Parameters: "--elevate"
Name: "{group}\Настройки заставки DeckPanel"; Filename: "{app}\screensaver\DeckPanel.Screensaver.exe"; Parameters: "/c"
Name: "{group}\Руководство пользователя"; Filename: "{app}\wwwroot\help.html"
Name: "{group}\Удалить DeckPanel"; Filename: "{uninstallexe}"
Name: "{autodesktop}\DeckPanel"; Filename: "{app}\DeckPanel.Agent.exe"; Tasks: desktopicon

[Registry]
; Тот же ключ, который включает и выключает переключатель автозапуска в трее
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DeckPanel"; \
  ValueData: """{app}\DeckPanel.Agent.exe"""; Flags: uninsdeletevalue; Tasks: autostart

[InstallDelete]
; Old saver runtime shared the agent directory. The new renderer is isolated.
Type: files; Name: "{app}\DeckPanel.Screensaver.exe"
Type: files; Name: "{app}\DeckPanel.Screensaver.dll"
Type: files; Name: "{app}\DeckPanel.Screensaver.deps.json"
Type: files; Name: "{app}\DeckPanel.Screensaver.runtimeconfig.json"

[Run]
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""DeckPanel TCP"" dir=in action=allow protocol=TCP localport=4780 profile=private"; \
  Flags: runhidden; Tasks: firewall; StatusMsg: "Настройка брандмауэра…"
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""DeckPanel UDP"" dir=in action=allow protocol=UDP localport=4781 profile=private"; \
  Flags: runhidden; Tasks: firewall
Filename: "{app}\DeckPanel.Agent.exe"; Description: "Запустить DeckPanel"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""DeckPanel TCP"""; Flags: runhidden; RunOnceId: "FwTcp"
Filename: "netsh"; Parameters: "advfirewall firewall delete rule name=""DeckPanel UDP"""; Flags: runhidden; RunOnceId: "FwUdp"

[UninstallDelete]
; Конфиг (профили, токены сопряжения) лежит в профиле пользователя и остаётся при удалении
Type: filesandordirs; Name: "{app}"
