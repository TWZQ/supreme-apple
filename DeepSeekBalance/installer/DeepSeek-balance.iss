#define AppName "DeepSeek balance"
#define AppVersion "1.0.0"
#define AppExeName "DeepSeekBalance.exe"

[Setup]
AppId={{B56F905C-3BA4-4CC0-9627-8B8A5CCB8347}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
DefaultDirName=D:\PC 应用\deepseek balance
UsePreviousAppDir=no
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline
CloseApplications=no
RestartApplications=no
ChangesAssociations=no
ChangesEnvironment=no
Uninstallable=yes
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExeName}
SetupIconFile=..\DeepSeekBalance-White.ico
OutputDir=.
OutputBaseFilename=DeepSeek-balance-Setup-{#AppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
LanguageDetectionMethod=none
ShowLanguageDialog=no
VersionInfoCompany={#AppName}
VersionInfoDescription={#AppName} 安装程序
VersionInfoProductName={#AppName}
VersionInfoProductVersion={#AppVersion}
VersionInfoVersion=1.0.0.0
VersionInfoOriginalFileName=DeepSeek-balance-Setup-{#AppVersion}.exe

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Files]
Source: "..\{#AppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\使用说明.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Run]
Filename: "{app}\{#AppExeName}"; Description: "运行 {#AppName}"; Flags: nowait postinstall skipifsilent unchecked

[Code]
function InitializeSetup(): Boolean;
begin
  Result := DirExists('D:\');
  if not Result then
    MsgBox('未找到 D 盘，安装程序无法继续。', mbError, MB_OK);
end;
