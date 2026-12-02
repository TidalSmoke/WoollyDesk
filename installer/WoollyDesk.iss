#define MyAppName "绒绒桌面 WoollyDesk"
#ifndef MyAppVersion
  #define MyAppVersion "0.7.0"
#endif

#ifndef SourceDir
  #define SourceDir "..\dist\WoollyDesk-0.7.0-win-x64-portable"
#endif

#define MyAppPublisher "WoollyDesk Project"
#define MyAppExeName "WoollyDesk.App.exe"

[Setup]
AppId={{9B7C2A94-3F2E-4B0A-8E7D-5E9F1A6B3C21}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppMutex=WoollyDesk.App.Instance
DefaultDirName={localappdata}\Programs\WoollyDesk
DefaultGroupName=绒绒桌面 WoollyDesk
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist\installer
OutputBaseFilename=WoollyDesk-{#MyAppVersion}-setup
SetupIconFile=..\src\WoollyDesk.App\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=no
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#MyAppVersion}.0
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoDescription=绒绒桌面 WoollyDesk 安装程序

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\绒绒桌面 WoollyDesk"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{autodesktop}\绒绒桌面 WoollyDesk"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "启动绒绒桌面"; Flags: nowait postinstall skipifsilent

; 卸载时只移除安装程序放置的文件；不删除 %LOCALAPPDATA%\WoollyDesk 用户数据，
; 也绝不触碰用户桌面文件夹或其中的任何原始文件。