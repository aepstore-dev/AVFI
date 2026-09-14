#ifndef Root
#define Root ".."
#endif
#ifndef RuntimeRoot
#define RuntimeRoot Root
#endif
#ifndef AppVersion
#define AppVersion "0.8.1"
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
CloseApplications=force
InfoAfterFile={#Root}\docs\INSTALL.txt
SetupIconFile={#Root}\winui\Assets\AVFI.ico
[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"
[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; Flags: unchecked
Name: "aepanel"; Description: "After Effects — AVFI panel"; Flags: unchecked
[Files]
Source: "{#Root}\app\*"; DestDir: "{app}\app"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#RuntimeRoot}\engine\*"; DestDir: "{app}\engine"; Excludes: "FlowframesData\config.json,FlowframesData\logs\*,*.log"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#RuntimeRoot}\runtime\dlss5-visual-enhancer-v7.0\*"; DestDir: "{app}\runtime\dlss5-visual-enhancer-v7.0"; Excludes: "__pycache__\*,*.pyc,logs\*,*.log"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Root}\models-src\*"; DestDir: "{app}\models-src"; Excludes: ".git\*,__pycache__\*,*.pyc"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Root}\ae\*"; DestDir: "{userappdata}\Adobe\CEP\extensions\dev.aepstore.avfi"; Tasks: aepanel; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Root}\model-backend\*.json"; DestDir: "{app}\model-backend"; Flags: ignoreversion
Source: "{#Root}\model-backend\*.py"; DestDir: "{app}\model-backend"; Flags: ignoreversion
Source: "{#Root}\docs\INSTALL.txt"; DestDir: "{app}"; DestName: "WINUI.ru.md"; Flags: ignoreversion
Source: "{#Root}\sources.lock.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Root}\flowframes\LICENSE*"; DestDir: "{app}\licenses\flowframes"; Flags: ignoreversion
Source: "{#Root}\winui\*.cs"; DestDir: "{app}\sources\winui"; Flags: ignoreversion
Source: "{#Root}\winui\*.xaml"; DestDir: "{app}\sources\winui"; Flags: ignoreversion
Source: "{#Root}\winui\*.csproj"; DestDir: "{app}\sources\winui"; Flags: ignoreversion
Source: "{#Root}\winui\app.manifest"; DestDir: "{app}\sources\winui"; Flags: ignoreversion

Source: "{#Root}\winui\Assets\*"; DestDir: "{app}\sources\winui\Assets"; Flags: ignoreversion
Source: "{#Root}\service\*.cs"; DestDir: "{app}\sources\service"; Flags: ignoreversion
Source: "{#Root}\service\*.csproj"; DestDir: "{app}\sources\service"; Flags: ignoreversion
Source: "{#Root}\docs\AFTER-EFFECTS.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "{#Root}\docs\API.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "{#RuntimeRoot}\runtime\depth\model.onnx"; DestDir: "{app}\runtime\depth"; Flags: ignoreversion
[Registry]
Root: HKCU; Subkey: "Software\Adobe\CSXS.11"; ValueType: string; ValueName: "PlayerDebugMode"; ValueData: "1"; Tasks: aepanel
Root: HKCU; Subkey: "Software\Adobe\CSXS.12"; ValueType: string; ValueName: "PlayerDebugMode"; ValueData: "1"; Tasks: aepanel
Root: HKCU; Subkey: "Software\Adobe\CSXS.13"; ValueType: string; ValueName: "PlayerDebugMode"; ValueData: "1"; Tasks: aepanel
Root: HKCU; Subkey: "Software\Adobe\CSXS.14"; ValueType: string; ValueName: "PlayerDebugMode"; ValueData: "1"; Tasks: aepanel
[Icons]
Name: "{group}\AVFI"; Filename: "{app}\app\AVFI.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\AVFI"; Filename: "{app}\app\AVFI.exe"; WorkingDir: "{app}"; Tasks: desktopicon
[Run]
Filename: "{app}\app\AVFI.exe"; Description: "Запустить AVFI"; Flags: nowait postinstall skipifsilent



Filename: "{app}\app\AVFI.exe"; Flags: nowait; Check: IsAvfiUpdate
[Code]
function InitializeSetup: Boolean;
begin
  CreateMutex('Local\AVFI.Setup');
  Result := True;
end;

function IsAvfiUpdate: Boolean;
begin
  Result := ExpandConstant('{param:AVFIUPDATE|0}') = '1';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var AppPath: String;
begin
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('aepanel') then begin
    AppPath := ExpandConstant('{app}\app\AVFI.exe');
    StringChangeEx(AppPath, '\', '/', True);
    SaveStringToFile(ExpandConstant('{userappdata}\Adobe\CEP\extensions\dev.aepstore.avfi\installation.json'), '{"app":"' + AppPath + '"}', False);
  end;
end;
