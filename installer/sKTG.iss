; sKTG — SimpleKeyboardToGamepad
; Inno Setup 6 script. Build with:
;   dotnet publish src\sKTG\sKTG.csproj -c Release -r win-x64 --self-contained true ^
;     -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts\publish
;   & "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\sKTG.iss
; Output: artifacts\installer\sKTG-Setup-26.3.2.exe

#define AppName "sKTG"
#define AppLongName "sKTG — SimpleKeyboardToGamepad"
#define AppVersion "26.3.2"
#define AppPublisher "Kubowy123"
#define AppUrl "https://github.com/Kubowy123/sKTG"
#define AppExe "sKTG.exe"
#define DriverSetup "ViGEmBus_1.22.0_x64_x86_arm64.exe"

[Setup]
AppId={{A3E4B1E9-6D2C-4F7B-9C3D-5B0E7C21A4D8}
AppName={#AppLongName}
AppVersion={#AppVersion}
AppVerName={#AppLongName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion=26.3.2.0
VersionInfoCompany={#AppPublisher}
VersionInfoDescription={#AppLongName} installer
VersionInfoProductName={#AppLongName}
VersionInfoProductVersion={#AppVersion}
DefaultDirName={autopf}\sKTG
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
SetupIconFile=..\assets\icon.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppLongName}
OutputDir=..\artifacts\installer
OutputBaseFilename=sKTG-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no
MinVersion=10.0
SetupLogging=yes
LanguageDetectionMethod=uilanguage

[Languages]
Name: "polish"; MessagesFile: "compiler:Languages\Polish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
polish.LaunchApp=Uruchom sKTG
english.LaunchApp=Launch sKTG
polish.DesktopIcon=Utwórz skrót na pulpicie
english.DesktopIcon=Create a desktop shortcut
polish.DriverStatus=Instalowanie sterownika ViGEmBus…
english.DriverStatus=Installing the ViGEmBus driver…
polish.RemoveData=Usunąć również profile i ustawienia sKTG?%n%nFoldery profili zostaną trwale usunięte.
english.RemoveData=Also remove sKTG profiles and settings?%n%nThe profile folders will be deleted permanently.

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "vendor\{#DriverSetup}"; DestDir: "{tmp}"; Flags: deleteafterinstall

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{tmp}\{#DriverSetup}"; Parameters: "/quiet /norestart"; StatusMsg: "{cm:DriverStatus}"; Flags: waituntilterminated runhidden; Check: NeedsViGEmBus
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: ShouldRelaunch

[UninstallRun]
Filename: "{app}\{#AppExe}"; Parameters: "--cleanup"; Flags: runhidden waituntilterminated; RunOnceId: "sKTGCleanup"

[UninstallDelete]
Type: filesandordirs; Name: "{app}\logs"

[Code]
const
  ViGEmBusServiceKey = 'SYSTEM\CurrentControlSet\Services\ViGEmBus';
  LegacyFolderName = 'KeyboardToGamepad';
  LegacyExeName = 'KeyboardToGamepad.exe';

function NeedsViGEmBus(): Boolean;
begin
  Result := not RegKeyExists(HKLM64, ViGEmBusServiceKey);
end;

function ShouldRelaunch(): Boolean;
begin
  // The in-app updater starts Setup silently with /RELAUNCH=1 and expects sKTG to come back afterwards.
  Result := WizardSilent and (ExpandConstant('{param:RELAUNCH|0}') = '1');
end;

procedure KillRunningApp();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM {#AppExe} /F /T', '',
       SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

procedure RemoveLegacyInstall();
var
  LegacyDir: String;
begin
  // The previous, unrelated build used a different name and left no uninstaller behind.
  LegacyDir := ExpandConstant('{autopf}\' + LegacyFolderName);
  if FileExists(AddBackslash(LegacyDir) + LegacyExeName) then
    DelTree(LegacyDir, True, True, True);

  DeleteFile(ExpandConstant('{commonprograms}\' + LegacyFolderName + '.lnk'));
  DeleteFile(ExpandConstant('{commonprograms}\' + LegacyFolderName + '\' + LegacyFolderName + '.lnk'));
  DeleteFile(ExpandConstant('{commondesktop}\' + LegacyFolderName + '.lnk'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  KillRunningApp();
  RemoveLegacyInstall();
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usUninstall then
    KillRunningApp();

  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{userappdata}\sKTG');
    // Silent uninstalls keep the user's profiles; interactive ones ask first.
    if (not UninstallSilent) and DirExists(DataDir) then
    begin
      if MsgBox(ExpandConstant('{cm:RemoveData}'), mbConfirmation, MB_YESNO) = IDYES then
        DelTree(DataDir, True, True, True);
    end;
  end;
end;
