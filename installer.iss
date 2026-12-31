#define MyAppName "超清视频工坊"
#define MyAppVersion "1.94"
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
OutputBaseFilename=超清视频工坊_安装包_v1.94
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
; 现在装的是文件夹版（不再是 291MB 的单文件 exe）：启动不用先自解压，点开就是窗口
Source: "publish_dir\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"
Name: "{commondesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式:";

[Run]
Filename: "{app}\{#MyAppExe}"; Description: "安装完成后立即启动"; Flags: nowait postinstall



