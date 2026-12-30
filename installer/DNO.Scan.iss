; DNO.Scan — установщик (Inno Setup 6).
; Сборка: ISCC.exe installer\DNO.Scan.iss  (из корня проекта)
; Сначала нужна публикация: dotnet publish src/DNO.Scan.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false

#define MyAppName "DNO.Scan"
#define MyAppVersion "1.3.9"
#define MyAppExe "DNO.Scan.exe"
#ifndef PublishDir
  #define PublishDir "..\src\DNO.Scan.App\bin\Release\net8.0\win-x64\publish"
#endif

[Setup]
AppId={{6F1D2A8B-3C4E-4B7A-9E51-2D8C0A7F4B13}
AppName={#MyAppName}
AppPublisher=DNO-iT
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=DNO.Scan-Setup-{#MyAppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Можно ставить без прав администратора (в профиль) или для всех (в Program Files) — выбор в мастере.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
UninstallDisplayIcon={app}\DNO.Scan.ico
; Программа может быть запущена во время установки или удаления — Inno предложит закрыть её.
CloseApplications=yes
#ifexist "logo.ico"
SetupIconFile=logo.ico
#endif
#ifexist "wizard.bmp"
WizardImageFile=wizard.bmp
#endif

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "Создать значок на рабочем столе"; GroupDescription: "Значки:"; Flags: unchecked

[Files]
; Весь publish, без отладочных .pdb (около 100 МБ). NAPS2.Worker.exe нужен рядом для TWAIN.
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,DNO.Scan.App.exe,_mac\*,_macarm\*,_linux\*,_linuxarm\*,_win32\*,_winarm\*"; Flags: ignoreversion recursesubdirs createallsubdirs
; Значок для ярлыков и записи в «Приложения и возможности» (у exe значка нет).
Source: "logo.ico"; DestDir: "{app}"; DestName: "DNO.Scan.ico"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; IconFilename: "{app}\DNO.Scan.ico"
Name: "{group}\Удалить {#MyAppName}"; Filename: "{uninstallexe}"; IconFilename: "{app}\DNO.Scan.ico"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; IconFilename: "{app}\DNO.Scan.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExe}"; Description: "Запустить {#MyAppName}"; Flags: nowait postinstall skipifsilent
