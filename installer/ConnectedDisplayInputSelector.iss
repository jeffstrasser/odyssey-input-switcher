#ifndef AppVersion
  #error AppVersion must be supplied by build.ps1.
#endif
#ifndef AppFileVersion
  #error AppFileVersion must be supplied by build.ps1.
#endif
#if Ver != EncodeVer(6, 7, 3)
  #error Use Inno Setup 6.7.3 to match the release build compiler.
#endif
#define RepoRoot SourcePath + "..\"

[Setup]
AppId={{29D7D90B-4F22-4F2E-AF74-476F234D7E42}
AppName=Connected Display Input Selector
AppVersion={#AppVersion}
AppPublisher=Jeffrey Strasser
AppPublisherURL=https://github.com/jeffstrasser/odyssey-input-switcher
AppSupportURL=https://github.com/jeffstrasser/odyssey-input-switcher/issues
AppUpdatesURL=https://github.com/jeffstrasser/odyssey-input-switcher/releases
DefaultDirName={localappdata}\Programs\Connected Display Input Selector
DefaultGroupName=Connected Display Input Selector
UsePreviousGroup=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible or arm64
ArchitecturesInstallIn64BitMode=x64compatible or arm64
MinVersion=10.0.17763
OutputDir={#RepoRoot}dist
OutputBaseFilename=ConnectedDisplayInputSelector-Setup-{#AppVersion}
SetupIconFile={#RepoRoot}assets\monitor.ico
UninstallDisplayIcon={app}\ConnectedDisplayInputSelector.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=no
RestartApplications=no
SetupLogging=yes
VersionInfoVersion={#AppFileVersion}
#ifdef EnableSigning
SignTool=ConnectedDisplaySelfSigned
SignedUninstaller=yes
#endif

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#RepoRoot}dist\win-x64\ConnectedDisplayInputSelector.exe"; DestDir: "{app}"; Check: not IsArm64; Flags: ignoreversion
Source: "{#RepoRoot}dist\win-arm64\ConnectedDisplayInputSelector.exe"; DestDir: "{app}"; Check: IsArm64; Flags: ignoreversion
Source: "{#RepoRoot}README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\Connected Display Input Selector"; Filename: "{app}\ConnectedDisplayInputSelector.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\Connected Display Input Selector"; Filename: "{app}\ConnectedDisplayInputSelector.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[InstallDelete]
Type: files; Name: "{userprograms}\Odyssey Input Switcher\Odyssey Input Switcher.lnk"; Check: WasLegacyInstall
Type: files; Name: "{userdesktop}\Odyssey Input Switcher.lnk"; Check: WasLegacyInstall

[Run]
Filename: "{app}\ConnectedDisplayInputSelector.exe"; Description: "Launch Connected Display Input Selector"; Flags: nowait postinstall skipifsilent

[Code]
const
  StartupKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  StartupValue = 'ConnectedDisplayInputSelector';
  LegacyStartupValue = 'OdysseyInputSwitcher';

var
  LegacyInstall: Boolean;
  PreviousInstall: Boolean;

function WasLegacyInstall(): Boolean;
begin
  Result := LegacyInstall;
end;

function InitializeSetup(): Boolean;
var
  PreviousName: String;
begin
  PreviousInstall := RegQueryStringValue(HKCU,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{29D7D90B-4F22-4F2E-AF74-476F234D7E42}_is1',
    'DisplayName', PreviousName);
  LegacyInstall := PreviousInstall and
    (CompareText(Copy(PreviousName, 1, Length('Odyssey Input Switcher')), 'Odyssey Input Switcher') = 0);
  if not WizardSilent then
    MsgBox('Close Connected Display Input Selector before installing or upgrading: use Quit in the tray menu, or Settings > Advanced > Quit app.' + #13#10 +
      'Installation preserves your saved settings and does not enable Windows startup.',
      mbInformation, MB_OK);
  Result := True;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Command: String;
  ExistingCommand: String;
  LegacyExecutable: String;
begin
  if (CurStep = ssPostInstall) and PreviousInstall then begin
    LegacyExecutable := ExpandConstant('{app}\OdysseyInputSwitcher.exe');
    if RegQueryStringValue(HKCU, StartupKey, LegacyStartupValue, Command) and
      (CompareText(Command, '"' + LegacyExecutable + '" --tray') = 0) then begin
      // Preserve an existing startup entry for a portable copy instead of overwriting it.
      if not RegQueryStringValue(HKCU, StartupKey, StartupValue, ExistingCommand) then begin
        if not RegWriteStringValue(HKCU, StartupKey, StartupValue,
          '"' + ExpandConstant('{app}\ConnectedDisplayInputSelector.exe') + '" --tray') then
          RaiseException('Could not migrate the installed app''s Windows startup entry.');
      end;
      if not RegDeleteValue(HKCU, StartupKey, LegacyStartupValue) then
        RaiseException('Could not remove the old installed app''s Windows startup entry.');
    end;
    if FileExists(LegacyExecutable) and not DeleteFile(LegacyExecutable) then
      RaiseException('Could not remove the old executable. Close the app and run the installer again.');
  end;
end;

procedure RemoveOwnedStartup(const ValueName: String; const ExecutableName: String);
var
  Command: String;
begin
  if RegQueryStringValue(HKCU, StartupKey, ValueName, Command) and
    (CompareText(Command, '"' + ExpandConstant('{app}\' + ExecutableName) + '" --tray') = 0) then begin
    if not RegDeleteValue(HKCU, StartupKey, ValueName) then
      RaiseException('Could not remove the installed app''s Windows startup entry.');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then begin
    RemoveOwnedStartup(StartupValue, 'ConnectedDisplayInputSelector.exe');
    RemoveOwnedStartup(LegacyStartupValue, 'OdysseyInputSwitcher.exe');
  end;
end;
