; RestartKeeper（自動再起動ツール）インストーラー（Inno Setup 6）
; 通常は build.ps1 から実行する。単体でコンパイルする場合は MyAppVersion / PublishDir を指定する。
;   ISCC.exe /DMyAppVersion=1.0.0 /DPublishDir=..\publish RestartKeeper.iss

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish"
#endif

#define MyAppName "RestartKeeper（自動再起動ツール）"
#define MyAppShortName "RestartKeeper"
#define MyAppExeName "RestartKeeper.exe"
#define MyAppPublisher "NEXTAGE"

[Setup]
; ★ AppId はバージョンアップ後も絶対に変えない（変えると別アプリ扱いになる）
AppId={{7D0FC2E4-6572-4D70-A6A5-153C7C8BC424}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}

; ユーザー単位インストール（管理者権限・UAC不要 → 自動アップデートを無人で実行できる）
; インストール先：%LocalAppData%\Programs\RestartKeeper
PrivilegesRequired=lowest
DefaultDirName={autopf}\RestartKeeper
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes

; Windows 8.1 / Server 2012 R2 以降。.NET Framework 4.7.2 以上が必要（[Code] で確認）
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=6.3

OutputBaseFilename=RestartKeeper-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\app.ico

UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}

; 更新時に起動中のアプリ（RestartKeeper 自身）を閉じる。監視しているアプリには触れない
CloseApplications=force
RestartApplications=no

[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"

[Tasks]
Name: "desktopicon"; Description: "デスクトップにショートカットを作成する"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppShortName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppShortName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; アプリが作るスタートアップ登録を、アンインストール時に削除する（ここでは値を作らない）
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "RestartKeeper"; Flags: uninsdeletevalue

[Run]
; 通常インストール：完了画面の「起動する」
Filename: "{app}\{#MyAppExeName}"; Description: "{#MyAppShortName} を起動する"; Flags: nowait postinstall skipifsilent
; 自動アップデート（サイレント）：完了後にトレイ常駐で再起動
Filename: "{app}\{#MyAppExeName}"; Parameters: "/tray"; Flags: nowait; Check: WizardSilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/IM {#MyAppExeName} /F"; Flags: runhidden; RunOnceId: "KillRestartKeeper"

[UninstallDelete]
; 設定とログは %AppData%\RestartKeeper に残す。
; 完全に消したい場合は次の行のコメントを外す。
; Type: filesandordirs; Name: "{userappdata}\RestartKeeper"

[Code]
const
  // .NET Framework 4.7.2 の Release 値（これ以上なら 4.7.2 / 4.8 / 4.8.1）
  NetFx472Release = 461808;
  NetFxDownloadUrl = 'https://dotnet.microsoft.com/ja-jp/download/dotnet-framework/net48';

function IsNetFxInstalled: Boolean;
var
  Release: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release)
            and (Release >= NetFx472Release);
end;

function InitializeSetup: Boolean;
var
  ResultCode: Integer;
  OldExe: String;
begin
  Result := IsNetFxInstalled;
  if Result then Exit;

  if WizardSilent then
  begin
    // 自動アップデート中：アプリはすでに終了しているので、元のアプリを起動し直して監視を止めない
    Log('.NET Framework 4.7.2 以上がないため、インストールを中止しました');
    OldExe := ExpandConstant('{localappdata}\Programs\RestartKeeper\{#MyAppExeName}');
    if FileExists(OldExe) then
    begin
      Sleep(3000);
      Exec(OldExe, '/tray', '', SW_SHOWNORMAL, ewNoWait, ResultCode);
    end;
  end
  else
  begin
    if MsgBox('このアプリを使うには .NET Framework 4.8 が必要です。' + #13#10 + #13#10 +
              'Microsoft のダウンロードページを開きます。' + #13#10 +
              '「.NET Framework 4.8 Runtime」をダウンロードしてインストールしたあと、' +
              'もう一度このインストーラーを実行してください。' + #13#10 + #13#10 +
              'ダウンロードページを開きますか？', mbError, MB_YESNO) = IDYES then
      ShellExec('open', NetFxDownloadUrl, '', '', SW_SHOWNORMAL, ewNoWait, ResultCode);
  end;
end;
