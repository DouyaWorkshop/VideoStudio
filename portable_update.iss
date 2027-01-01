; 便携更新包：免安装版（portable exe）更新时用它。
; 它不是给人双击安装的，只被超清视频工坊自己静默调用：
;   VideoStudio_Portable_x.xx.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOICONS /DIR="目标目录"
; 解出 VideoStudio.exe 后程序会拿它覆盖自身，路径和免安装形态都不变。
; 特点：不写卸载注册表、不建快捷方式、不建开始菜单、装完不自动启动。

#define MyAppName "超清视频工坊便携更新"
#define MyAppVersion "2.07"
#define MyAppExe "VideoStudio.exe"

[Setup]
AppId={{C4A1D2E3-7B5F-4A6C-8D9E-1F2A3B4C5D02}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
DefaultDirName={tmp}\VideoStudioPortable
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableFinishedPage=yes
DisableWelcomePage=yes
AllowNoIcons=yes
Uninstallable=no
CreateUninstallRegKey=no
OutputDir=installer
OutputBaseFilename=VideoStudio_Portable_2.07
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
SetupIconFile=src\app.ico

[Files]
Source: "publish\VideoStudio.exe"; DestDir: "{app}"; Flags: ignoreversion
