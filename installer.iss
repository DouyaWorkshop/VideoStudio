#define MyAppName "超清视频工坊"
#define MyAppVersion "1.82"
#define MyAppExe "VideoStudio.exe"

[Setup]
AppId={{B7E3F2A1-6C4A-4D9E-9F2A-3D5B7C8E9001}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher="超清视频工坊"
DefaultDirName={autopf}\VideoStudio
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=installer
OutputBaseFilename=超清视频工坊_安装包_v1.82
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
UninstallDisplayIcon={app}\{#MyAppExe}
SetupIconFile=src\app.ico

[Languages]
Name: "chinesesimp"; MessagesFile: "installer\ChineseSimplified.isl"

[Files]
Source: "publish\VideoStudio.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"
Name: "{commondesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式:";

[Run]
Filename: "{app}\{#MyAppExe}"; Description: "安装完成后立即启动"; Flags: nowait postinstall



