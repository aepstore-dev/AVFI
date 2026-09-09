#ifndef Root
#define Root ".."
#endif
#ifndef RuntimeRoot
#define RuntimeRoot Root
#endif
#ifndef AppVersion
#define AppVersion "0.7.0"
#endif
[Setup]
AppId={{209390D7-5618-49A5-B5CB-FFE14C43074F}
AppName=AVFI
AppVersion={#AppVersion}
AppPublisher=Aepstore
DefaultDirName={autopf}\AVFI
DefaultGroupName=AVFI
PrivilegesRequired=lowest
DisableDirPage=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir={#Root}\dist
OutputBaseFilename=AVFI-Setup
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\app\AVFI.exe
CloseApplications=yes
InfoAfterFile={#Root}\docs\INSTALL.txt
SetupIconFile={#Root}\winui\Assets\AVFI.ico
[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"
[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; Flags: unchecked
[Files]
Source: "{#Root}\app\*"; DestDir: "{app}\app"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#RuntimeRoot}\engine\*"; DestDir: "{app}\engine"; Excludes: "FlowframesData\config.json,FlowframesData\logs\*,*.log"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#RuntimeRoot}\runtime\dlss5-visual-enhancer-v7.0\*"; DestDir: "{app}\runtime\dlss5-visual-enhancer-v7.0"; Excludes: "__pycache__\*,*.pyc,logs\*,*.log"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Root}\models-src\*"; DestDir: "{app}\models-src"; Excludes: ".git\*,__pycache__\*,*.pyc"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Root}\model-backend\*.py"; DestDir: "{app}\model-backend"; Flags: ignoreversion
Source: "{#Root}\docs\INSTALL.txt"; DestDir: "{app}"; DestName: "WINUI.ru.md"; Flags: ignoreversion
Source: "{#Root}\sources.lock.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Root}\flowframes\LICENSE*"; DestDir: "{app}\licenses\flowframes"; Flags: ignoreversion
Source: "{#Root}\winui\*.cs"; DestDir: "{app}\sources\winui"; Flags: ignoreversion
Source: "{#Root}\winui\*.xaml"; DestDir: "{app}\sources\winui"; Flags: ignoreversion
Source: "{#Root}\winui\*.csproj"; DestDir: "{app}\sources\winui"; Flags: ignoreversion
Source: "{#Root}\winui\app.manifest"; DestDir: "{app}\sources\winui"; Flags: ignoreversion

Source: "{#Root}\winui\Assets\*"; DestDir: "{app}\sources\winui\Assets"; Flags: ignoreversion
[Icons]
Name: "{group}\AVFI"; Filename: "{app}\app\AVFI.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\AVFI"; Filename: "{app}\app\AVFI.exe"; WorkingDir: "{app}"; Tasks: desktopicon
[Run]
Filename: "{app}\app\AVFI.exe"; Description: "Запустить AVFI"; Flags: nowait postinstall skipifsilent



Filename: "{app}\app\AVFI.exe"; Flags: nowait; Check: IsAvfiUpdate
[Code]
function IsAvfiUpdate: Boolean;
begin
  Result := ExpandConstant('{param:AVFIUPDATE|0}') = '1';
end;
