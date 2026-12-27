; Inno Setup 7 script for Nax-GameBackup.
; Build with installer\build.ps1, which publishes the app and passes AppVersion and PublishDir.

#ifndef AppVersion
  #error AppVersion is not defined. Build the installer with installer\build.ps1.
#endif
#ifndef PublishDir
  #error PublishDir is not defined. Build the installer with installer\build.ps1.
#endif

#define AppName "Nax-GameBackup"
#define AppExe  "Nax-GameBackup.exe"

[Setup]
AppId={{9E5B3E62-4C8D-4F11-A7E9-3B2F68A41C09}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Naxterra
VersionInfoVersion={#AppVersion}
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
UsePreviousAppDir=yes
UsePreviousTasks=yes
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
AppMutex=Nax-GameBackup-AppMutex
CloseApplications=yes
RestartApplications=yes
SetupIconFile=..\src\NaxGameBackup\Assets\AppIcon.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern dynamic
Compression=lzma2
SolidCompression=yes
OutputDir=..\artifacts\installer
OutputBaseFilename=Nax-GameBackup-{#AppVersion}-setup

[Languages]
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
german.RuntimeMissing=Die .NET 11 Desktop Runtime (x64) wurde nicht gefunden. Ohne sie startet die App nicht.%n%nSie erhalten sie unter https://dotnet.microsoft.com/download/dotnet/11.0%n%nTrotzdem installieren?
english.RuntimeMissing=The .NET 11 Desktop Runtime (x64) was not found. The app does not start without it.%n%nYou can get it from https://dotnet.microsoft.com/download/dotnet/11.0%n%nInstall anyway?
german.DeleteSettings=Sollen auch Ihre Einstellungen und der Backup-Verlauf in %LOCALAPPDATA%\Nax-GameBackup gelöscht werden? (Ihre Backups auf dem externen Laufwerk bleiben unverändert.)
english.DeleteSettings=Do you also want to delete your settings and backup history in %LOCALAPPDATA%\Nax-GameBackup? (Your backups on the external drive are never touched.)

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#PublishDir}\*"; Excludes: "*.pdb"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; IconFilename: "{app}\Assets\AppIcon.ico"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; IconFilename: "{app}\Assets\AppIcon.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\{#AppExe}"; Parameters: "--uninstall-cleanup"; Flags: runhidden waituntilterminated; RunOnceId: "NaxGameBackupCleanup"

[Code]
function DesktopRuntimeInstalled: Boolean;
var
  FindRec: TFindRec;
begin
  Result := FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\11.*'), FindRec);
  if Result then
    FindClose(FindRec);
end;

function InitializeSetup: Boolean;
begin
  Result := DesktopRuntimeInstalled or
    (SuppressibleMsgBox(CustomMessage('RuntimeMissing'), mbConfirmation, MB_YESNO, IDNO) = IDYES);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{localappdata}\Nax-GameBackup');
    if DirExists(DataDir) then
    begin
      if SuppressibleMsgBox(CustomMessage('DeleteSettings'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
        DelTree(DataDir, True, True, True);
    end;
  end;
end;
