; The installer. Built by tools/build-installer.ps1 with Inno Setup 6.
; Installs for one user, without administrator rights. Settings live in %APPDATA%\Tributary and are never touched.
; Suffix, Signal, Args, WebKey and WebSetup exist for tools/installer-check.ps1, which installs a second copy beside the real one.
#ifndef Suffix
  #define Suffix ""
#endif
#ifndef Signal
  #define Signal ""
#endif
#ifndef Args
  #define Args ""
#endif
; Where WebView2 notes its version, says Microsoft.
#ifndef WebKey
  #define WebKey "SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
#endif
#ifndef WebSetup
  #define WebSetup "..\dist\MicrosoftEdgeWebView2RuntimeInstallerX64.exe"
#endif
#define Name "Tributary" + Suffix
#define Files "..\dist\installer-files"
#define Version RemoveFileExt(GetVersionNumbersString(AddBackslash(SourcePath) + Files + "\Tributary.exe"))

[Setup]
AppId={#Name}
AppName={#Name}
AppVersion={#Version}
AppVerName={#Name} {#Version}
AppPublisher=Tributary
VersionInfoVersion={#Version}
DefaultDirName={autopf}\{#Name}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
DisableProgramGroupPage=yes
WizardStyle=modern dynamic
SetupIconFile=..\src\Tributary.App\tributary.ico
UninstallDisplayIcon={app}\Tributary.exe
OutputDir=..\dist
OutputBaseFilename={#StringChange(Name, " ", "-")}-Setup
Compression=lzma2/max
SolidCompression=yes
; Tributary has to unplug its sound device before it closes, so it is asked below. Windows' own way of closing apps can cut that short.
CloseApplications=no
RestartApplications=no

[InstallDelete]
; The interface and .NET are replaced as a whole, or files of an older version would stay behind.
Type: filesandordirs; Name: "{app}\ui"
Type: filesandordirs; Name: "{app}\runtimes"
Type: files; Name: "{app}\*.dll"

[Files]
; Compressed already. Only unpacked on a PC that needs it.
Source: "{#WebSetup}"; Flags: dontcopy noencryption nocompression
Source: "{#Files}\*"; Excludes: "*.xml,\runtimes\win-x86,\runtimes\win-arm64"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\{#Name}"; Filename: "{app}\Tributary.exe"

[Run]
Filename: "{app}\Tributary.exe"; Description: "Open {#Name}"; Flags: nowait postinstall skipifsilent
; A silent update opens it again, in the tray, only if it was open before.
Filename: "{app}\Tributary.exe"; Parameters: "--minimized{#Args}"; Flags: nowait skipifnotsilent; Check: WasOpen

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  QuitSignal = 'Tributary-quit{#Signal}';
var
  Open: Boolean;

function OpenEvent(Access: DWORD; Inherit: BOOL; Name: String): THandle; external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Event: THandle): BOOL; external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL; external 'CloseHandle@kernel32.dll stdcall';

function WasOpen: Boolean;
begin
  Result := Open;
end;

{ Tributary holds this name from its start until its sound device is unplugged. }
function Running(Ask: Boolean): Boolean;
var
  Event: THandle;
begin
  Event := OpenEvent($100002, False, QuitSignal);
  Result := Event <> 0;
  if not Result then Exit;
  if Ask then SetEvent(Event);
  CloseHandle(Event);
end;

function CloseTributary: Boolean;
var
  I: Integer;
begin
  Result := not Running(True);
  if Result then Exit;
  for I := 1 to 120 do begin
    Sleep(250);
    Result := not Running(False);
    if Result then Break;
  end;
  { The process itself ends a moment later, and until then its files are locked. }
  if Result then Sleep(1500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Open := Running(False);
  if not CloseTributary then
    Result := 'Tributary did not close. Right-click its icon in the system tray, choose Quit, and try again.';
end;

function WebViewIn(Root: Integer): Boolean;
var
  Version: String;
begin
  Result := RegQueryStringValue(Root, '{#WebKey}', 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0');
end;

{ Windows 11 and most Windows 10 PCs have it. Without it Tributary's window stays empty, so Microsoft's full package adds it, for this user and without internet. }
procedure AddWebView;
var
  Code: Integer;
  Why: String;
begin
  if WebViewIn(HKLM32) or WebViewIn(HKCU) then Exit;
  WizardForm.StatusLabel.Caption := 'Adding Microsoft Edge WebView2, which shows the window. This can take a few minutes.';
  WizardForm.FilenameLabel.Caption := '';
  WizardForm.ProgressGauge.Style := npbstMarquee;
  { A full disk, for one, must not keep Tributary itself from being installed. }
  try
    ExtractTemporaryFile('{#ExtractFileName(WebSetup)}');
    if Exec(ExpandConstant('{tmp}\{#ExtractFileName(WebSetup)}'), '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, Code) then
      Why := 'Microsoft''s setup ended with code ' + IntToStr(Code) + '.'
    else
      Why := SysErrorMessage(Code);
  except
    Why := GetExceptionMessage;
  end;
  WizardForm.ProgressGauge.Style := npbstNormal;
  if not (WebViewIn(HKLM32) or WebViewIn(HKCU)) then
    SuppressibleMsgBox('Tributary''s window needs Microsoft Edge WebView2, and that could not be added. Tributary is installed anyway. Run this setup again to retry.' + #13#10#13#10 + Why, mbError, MB_OK, IDOK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  { Not after the files: by then a silent update has already opened Tributary again. }
  if CurStep = ssInstall then AddWebView;
  { Whoever let Tributary start with Windows from another folder keeps that, from here. }
  if (CurStep = ssPostInstall) and RegValueExists(HKCU, RunKey, '{#Name}') then
    RegWriteStringValue(HKCU, RunKey, '{#Name}', '"' + ExpandConstant('{app}\Tributary.exe') + '" --minimized');
end;

function InitializeUninstall: Boolean;
begin
  Result := CloseTributary;
  if not Result then
    SuppressibleMsgBox('Tributary did not close. Right-click its icon in the system tray, choose Quit, and try again.', mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Entry, Text: String;
begin
  if CurUninstallStep <> usPostUninstall then Exit;
  if RegQueryStringValue(HKCU, RunKey, '{#Name}', Entry) and (Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Entry)) > 0) then
    RegDeleteValue(HKCU, RunKey, '{#Name}');
  if UninstallSilent then Exit;
  Text := 'Your mixes and settings are still in ' + ExpandConstant('{userappdata}\Tributary') + '.';
  if FileExists(ExpandConstant('{userappdata}\Tributary\cable-driver-installed-by-tributary.txt')) then
    Text := Text + #13#10#13#10 + 'The driver behind Speakers (Tributary) is still in Windows too. To remove it, uninstall USBip under Settings > Apps, then restart Windows.';
  MsgBox(Text, mbInformation, MB_OK);
end;
