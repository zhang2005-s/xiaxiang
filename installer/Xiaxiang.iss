; 遐想（Xiaxiang）安装包脚本
; 用 Inno Setup 6 编译：ISCC.exe installer\Xiaxiang.iss
;
; 要点：
;   - 打包的是自包含版本，装完不依赖 .NET 运行时
;   - 卸载时会问「数据要不要一起删」，并把路径亮出来，默认保留
;   - 数据放在 %LOCALAPPDATA%\Xiaxiang，重装不丢

#define AppName "遐想"
#define AppNameEn "Xiaxiang"
#define AppVersion "0.1.0"
#define AppPublisher "zhang2005-s"
#define AppExeName "Xiaxiang.exe"

[Setup]
AppId={{8F3C1A7E-2B4D-4E9A-9C61-7A5D3E8B4F20}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL=https://github.com/zhang2005-s/xiaxiang
AppSupportURL=https://github.com/zhang2005-s/xiaxiang/issues
AppUpdatesURL=https://github.com/zhang2005-s/xiaxiang/releases
DefaultDirName={autopf}\{#AppNameEn}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir=output
OutputBaseFilename=Xiaxiang-Setup-{#AppVersion}
SetupIconFile=app.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName} {#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=commandline dialog
MinVersion=10.0.17763

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："; Flags: unchecked

[Files]
Source: "..\chat-client\publish-sc\{#AppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{group}\卸载 {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "立即启动 {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; 程序目录清空，但用户数据不在这个目录里，见下方 [Code]
Type: filesandordirs; Name: "{app}\logs"

[Code]
const
  DataFolderName = 'Xiaxiang';

function GetDataPath(): String;
begin
  Result := ExpandConstant('{localappdata}\') + DataFolderName;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataPath: String;
  Answer: Integer;
begin
  if CurUninstallStep <> usPostUninstall then
    exit;

  DataPath := GetDataPath();
  if not DirExists(DataPath) then
    exit;

  Answer := MsgBox(
    '你的角色、对话、世界书和记忆都保存在这个文件夹：' + #13#10 + #13#10 +
    '    ' + DataPath + #13#10 + #13#10 +
    '要把它们一起删除吗？' + #13#10 + #13#10 +
    '   「是」= 连数据一起删掉，无法恢复' + #13#10 +
    '   「否」= 只卸载程序，数据留着（重新安装后还能看到）',
    mbConfirmation, MB_YESNO or MB_DEFBUTTON2);

  if Answer = IDYES then
  begin
    DelTree(DataPath, True, True, True);
    if DirExists(DataPath) then
      MsgBox('部分文件没能删除，可以手动删掉：' + #13#10 + DataPath, mbInformation, MB_OK)
    else
      MsgBox('程序和你的数据都已删除。', mbInformation, MB_OK);
  end
  else
  begin
    MsgBox('程序已卸载，数据保留在：' + #13#10 + #13#10 + DataPath, mbInformation, MB_OK);
  end;
end;

procedure InitializeWizard();
begin
  WizardForm.WelcomeLabel2.Caption :=
    '将把「{#AppName}」安装到你的电脑。' + #13#10 + #13#10 +
    '这是一个本地优先的 AI 角色聊天应用，聊天记录只存在你自己电脑上，不会上传到任何服务器。' + #13#10 + #13#10 +
    '安装包已包含运行环境，不需要另外装 .NET。';
end;
