; The installer. Built by tools/build-installer.ps1 with Inno Setup 6.
; Installs for one user, without administrator rights. Settings live in %APPDATA%\Tributary and are never touched.
; What a PC lacks, .NET or WebView2, comes from Microsoft while the setup runs. The Net... values describe .NET and come from the build script.
; The other defines exist for tools/installer-check.ps1, which installs a second copy beside the real one and stands in for Microsoft.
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
; Microsoft's full package. The small one downloads as well, but without saying how far it is.
#ifndef WebUrl
  #define WebUrl "https://go.microsoft.com/fwlink/p/?LinkId=2124701"
#endif
#ifndef NetUrl
  #define NetUrl "https://builds.dotnet.microsoft.com/dotnet"
#endif
; Where to look for a .NET that all apps share, if not where Windows says.
#ifndef NetRoot
  #define NetRoot ""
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
WizardSmallImageFile=icon\*.png
WizardSmallImageFileDynamicDark=icon\*.png
UninstallDisplayIcon={app}\Tributary.exe
OutputDir=..\dist
OutputBaseFilename={#StringChange(Name, " ", "-")}-Setup
Compression=lzma2/max
SolidCompression=yes
; To unpack Microsoft's .zip files.
ArchiveExtraction=full
; Tributary has to unplug its sound device before it closes, so it is asked below. Windows' own way of closing apps can cut that short.
CloseApplications=no
RestartApplications=no

[InstallDelete]
; The interface is replaced as a whole, or files of an older version would stay behind. Up to 1.0 .NET was in here too.
; Only where Tributary already is. In a folder of anything else, these could be somebody's files.
Type: filesandordirs; Name: "{app}\ui"; Check: Ours
Type: filesandordirs; Name: "{app}\runtimes"; Check: Ours
Type: files; Name: "{app}\*.dll"; Check: Ours
Type: files; Name: "{app}\createdump.exe"; Check: Ours

[UninstallDelete]
Type: filesandordirs; Name: "{app}\dotnet"
Type: filesandordirs; Name: "{app}\dotnet-new"
; Made for .NET, before the setup makes it itself.
Type: dirifempty; Name: "{app}"

[Files]
Source: "{#Files}\*"; Excludes: "*.xml"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\{#Name}"; Filename: "{app}\Tributary.exe"

[Run]
Filename: "{app}\Tributary.exe"; Description: "Open {#Name}"; Flags: nowait postinstall skipifsilent
; A silent update opens it again, only if it was open before. In the tray, unless Tributary itself started the update from its window.
Filename: "{app}\Tributary.exe"; Parameters: "{code:Reopened}{#Args}"; Flags: nowait skipifnotsilent; Check: WasOpen

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  QuitSignal = 'Tributary-quit{#Signal}';
  Net = 0; Desktop = 1; Web = 2; Own = 3; Last = 3;
type
  TPoint2 = record X, Y: Longint; end;
  TMessage = record Window: HWND; Id: UINT; W, L: Longint; Time: DWORD; Where: TPoint2; end;
var
  Open, Unpacked, Stopped: Boolean;
  Page: TOutputProgressWizardPage;
  Names, States: array [0..Last] of TNewStaticText;
  Missing: array [0..Last] of Boolean;
  Sizes: array [0..Last] of Int64;
  Rate, Speed, Left: TNewStaticText;
  Stop: TNewButton;
  Item: Integer;
  { Bytes: of everything, of what is finished, and at the last look at the clock. }
  Total, Before, Seen: Int64;
  SeenAt, ShownAt: DWORD;
  Now, Fastest: Double;

function OpenEvent(Access: DWORD; Inherit: BOOL; Name: String): THandle; external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Event: THandle): BOOL; external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL; external 'CloseHandle@kernel32.dll stdcall';
function GetTickCount: DWORD; external 'GetTickCount@kernel32.dll stdcall';
function PeekMessage(var M: TMessage; Window: HWND; Low, High, Remove: UINT): BOOL; external 'PeekMessageW@user32.dll stdcall';
function TranslateMessage(var M: TMessage): BOOL; external 'TranslateMessage@user32.dll stdcall';
function DispatchMessage(var M: TMessage): Longint; external 'DispatchMessageW@user32.dll stdcall';

function WasOpen: Boolean;
begin
  Result := Open;
end;

function Reopened(Param: String): String;
begin
  if ExpandConstant('{param:WINDOW|0}') = '1' then Result := '' else Result := '--minimized';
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

function WebViewIn(Root: Integer): Boolean;
var
  Version: String;
begin
  Result := RegQueryStringValue(Root, '{#WebKey}', 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0');
end;

{ Whether this folder of .NET holds a finished 10.0 of the given part, and not a preview. Any will do, or only Wanted. }
function NetIn(Root, Part, Wanted: String): Boolean;
var
  Found: TFindRec;
begin
  Result := False;
  if not FindFirst(AddBackslash(Root) + 'shared\' + Part + '\10.0.*', Found) then Exit;
  try
    repeat
      if (Pos('-', Found.Name) = 0) and ((Wanted = '') or (Found.Name = Wanted)) and FileExists(AddBackslash(Root) + 'shared\' + Part + '\' + Found.Name + '\' + Part + '.deps.json') then Result := True;
    until Result or not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

{ The .NET that all apps share, which Windows keeps up to date. }
function SharedNet: Boolean;
var
  Root: String;
begin
  Root := '{#StringChange(NetRoot, "'", "''")}';
  if (Root = '') and not RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Root) then Root := ExpandConstant('{commonpf64}\dotnet');
  Result := NetIn(Root, 'Microsoft.NETCore.App', '') and NetIn(Root, 'Microsoft.WindowsDesktop.App', '');
end;

{ A copy that is only Tributary's own, for a PC without a shared one. It needs no administrator, and is replaced when there is a newer one. }
function OwnNet(Wanted: String): Boolean;
var
  Root: String;
begin
  Root := ExpandConstant('{app}\dotnet');
  Result := NetIn(Root, 'Microsoft.NETCore.App', Wanted) and NetIn(Root, 'Microsoft.WindowsDesktop.App', Wanted);
end;

procedure Look;
begin
  Missing[Net] := not OwnNet('{#NetVersion}') and (DirExists(ExpandConstant('{app}\dotnet')) or not SharedNet);
  Missing[Desktop] := Missing[Net];
  Missing[Web] := not (WebViewIn(HKLM32) or WebViewIn(HKCU));
  Missing[Own] := True;
end;

function MB(Bytes: Int64): String;
begin
  Result := IntToStr((Bytes + 500000) div 1000000) + ' MB';
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
var
  I: Integer;
begin
  Look;
  Result := MemoDirInfo + NewLine + NewLine + 'What gets installed:';
  for I := 0 to Last do begin
    Result := Result + NewLine + Space + Names[I].Caption;
    if I = Own then Result := Result + ', from this file'
    else if Missing[I] then Result := Result + ', a download of ' + MB(Sizes[I]) + ' from Microsoft'
    else Result := Result + ' is on this PC already';
  end;
end;

procedure StopClick(Sender: TObject);
begin
  Stopped := True;
  Stop.Enabled := False;
end;

function Line(X, Y, Width: Integer; Caption: String): TNewStaticText;
begin
  Result := TNewStaticText.Create(Page);
  Result.Parent := Page.Surface;
  Result.AutoSize := False;
  Result.SetBounds(ScaleX(X), ScaleY(Y), Width, ScaleY(16));
  Result.Caption := Caption;
end;

procedure InitializeWizard;
var
  I, Half: Integer;
begin
  Sizes[Net] := {#NetSize}; Sizes[Desktop] := {#DesktopSize}; Sizes[Web] := {#WebSize};
  Page := CreateOutputProgressPage('Getting what Tributary needs', 'Straight from Microsoft, and only what this PC doesn''t have yet.');
  Half := Page.SurfaceWidth div 2;
  for I := 0 to Last do begin
    Names[I] := Line(0, 22 * I, Half + ScaleX(20), '');
    States[I] := Line(0, 22 * I, Half - ScaleX(24), '');
    States[I].Left := Page.SurfaceWidth - States[I].Width;
    States[I].Alignment := taRightJustify;
  end;
  Names[Net].Caption := 'Microsoft .NET {#NetVersion}';
  Names[Desktop].Caption := 'Microsoft .NET {#NetVersion}, desktop part';
  Names[Web].Caption := 'Microsoft Edge WebView2';
  Names[Own].Caption := 'Tributary {#Version}';
  Page.ProgressBar.Top := ScaleY(22 * (Last + 1) + 10);
  Page.Msg1Label.Visible := False;
  Page.Msg2Label.Visible := False;
  I := 22 * (Last + 1) + 44;
  Line(0, I, ScaleX(100), 'Data rate'); Rate := Line(110, I, Half, '');
  Line(0, I + 20, ScaleX(100), 'Internet speed'); Speed := Line(110, I + 20, Half, '');
  Line(0, I + 40, ScaleX(100), 'Time left'); Left := Line(110, I + 40, Half, '');
  Stop := TNewButton.Create(Page);
  Stop.Parent := Page.Surface;
  Stop.Caption := 'Stop';
  Stop.SetBounds(Page.SurfaceWidth - WizardForm.CancelButton.Width, ScaleY(I + 34), WizardForm.CancelButton.Width, WizardForm.CancelButton.Height);
  Stop.OnClick := @StopClick;
end;

{ Lets the window draw itself and the button work in the middle of a download. }
procedure Breathe;
var
  M: TMessage;
begin
  while PeekMessage(M, 0, 0, 0, 1) do begin
    TranslateMessage(M);
    DispatchMessage(M);
  end;
end;

procedure Tell(I: Integer; State: String);
begin
  States[I].Caption := State;
  Breathe;
end;

procedure Bar(Part, Whole: Int64);
begin
  if Whole > 0 then Page.SetProgress(Part * 1000 div Whole, 1000);
end;

{ Megabytes for the data rate, megabits for the internet speed, because that is what providers count in. }
function Downloading(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
var
  Time: DWORD;
  Seconds: Integer;
begin
  Time := GetTickCount;
  if ProgressMax > 0 then begin
    Total := Total + ProgressMax - Sizes[Item];
    Sizes[Item] := ProgressMax;
  end;
  if Time - SeenAt >= 1000 then begin
    Now := (Before + Progress - Seen) / (Time - SeenAt) * 1000;
    Seen := Before + Progress;
    SeenAt := Time;
    if Now > Fastest then Fastest := Now;
    Rate.Caption := Format('%.1f MB/s', [Now / 1000000]);
    Speed.Caption := Format('%.0f Mbit/s', [Fastest * 8 / 1000000]);
    if Now > 0 then begin
      Seconds := Round((Total - Seen) / Now) + 1;
      if Seconds >= 90 then Left.Caption := IntToStr((Seconds + 30) div 60) + ' minutes' else Left.Caption := IntToStr(Seconds) + ' seconds';
    end;
  end;
  if Time - ShownAt >= 100 then begin
    ShownAt := Time;
    States[Item].Caption := IntToStr(Progress div 1000000) + ' of ' + MB(Sizes[Item]);
    Bar(Before + Progress, Total);
    Breathe;
  end;
  Result := not Stopped;
end;

function Unpacking(const ArchiveName, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  if GetTickCount - ShownAt >= 100 then begin
    ShownAt := GetTickCount;
    Bar(Progress, ProgressMax);
    Breathe;
  end;
  Result := True;
end;

{ Downloads one thing, and again as often as the user wants. Returns why it is not there, or nothing. }
function Download(I: Integer; Url, FileName, Hash: String): String;
var
  Again: Boolean;
begin
  repeat
    Result := ''; Again := False; Stopped := False; Stop.Enabled := True;
    Item := I; Seen := Before; SeenAt := GetTickCount;
    try
      DownloadTemporaryFile(Url, FileName, Hash, @Downloading);
      Tell(I, 'Downloaded');
    except
      Result := GetExceptionMessage;
      if Stopped then Result := 'The download was stopped.';
      Tell(I, 'Not downloaded');
      Again := SuppressibleMsgBox(Names[I].Caption + ' could not be downloaded.' + #13#10#13#10 + Result, mbError, MB_RETRYCANCEL, IDCANCEL) = IDRETRY;
    end;
  until not Again;
  Before := Before + Sizes[I];
end;

{ Fetches what is missing while an older Tributary still plays, and puts .NET beside the one in use. Returns what makes installing pointless, or nothing. }
function Fetch: String;
var
  I, Code: Integer;
  Why, Fresh: String;
begin
  Result := '';
  Look;
  if not (Missing[Net] or Missing[Web]) then Exit;
  Total := 0; Before := 0; Fastest := 0;
  for I := 0 to Last do
    if I = Own then States[I].Caption := 'Comes last'
    else if Missing[I] then begin States[I].Caption := MB(Sizes[I]); Total := Total + Sizes[I]; end
    else States[I].Caption := 'On this PC already';
  Rate.Caption := ''; Speed.Caption := 'Measuring'; Left.Caption := '';
  Fresh := ExpandConstant('{app}\dotnet-new');
  Page.SetProgress(0, 1000);
  Page.Show;
  try
    if Missing[Net] then begin
      Result := Download(Net, '{#NetUrl}/{#NetPath}', 'dotnet.zip', '{#NetHash}');
      if Result = '' then Result := Download(Desktop, '{#NetUrl}/{#DesktopPath}', 'desktop.zip', '{#DesktopHash}');
      if Result = '' then try
        DelTree(Fresh, True, True, True);
        if not ForceDirectories(Fresh) then RaiseException('The folder ' + Fresh + ' could not be made.');
        Tell(Net, 'Installing');
        ExtractArchive(ExpandConstant('{tmp}\dotnet.zip'), Fresh, '', True, @Unpacking);
        Tell(Net, 'Installed'); Tell(Desktop, 'Installing');
        ExtractArchive(ExpandConstant('{tmp}\desktop.zip'), Fresh, '', True, @Unpacking);
        Tell(Desktop, 'Installed');
        Unpacked := True;
      except
        Result := GetExceptionMessage;
        DelTree(Fresh, True, True, True);
      end;
      { An older copy still does, and the next update tries again. }
      if OwnNet('') then Result := '';
      if Result <> '' then begin
        Result := 'Tributary needs Microsoft .NET, and that could not be added. Nothing was changed. Check the internet connection and run this setup again.' + #13#10#13#10 + Result;
        Exit;
      end;
    end;
    { Without WebView2 Tributary's window stays empty, but it plays. So this doesn't keep it from being installed. }
    if Missing[Web] then begin
      Why := Download(Web, '{#WebUrl}', 'webview2.exe', '');
      if Why = '' then begin
        Stop.Enabled := False; Rate.Caption := 'All downloaded'; Left.Caption := 'About a minute';
        Tell(Web, 'Installing');
        Page.ProgressBar.Style := npbstMarquee;
        if Exec(ExpandConstant('{tmp}\webview2.exe'), '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, Code) then
          Why := 'Microsoft''s setup ended with code ' + IntToStr(Code) + '.'
        else
          Why := SysErrorMessage(Code);
        Page.ProgressBar.Style := npbstNormal;
      end;
      if WebViewIn(HKLM32) or WebViewIn(HKCU) then Tell(Web, 'Installed') else begin
        Tell(Web, 'Not installed');
        SuppressibleMsgBox('Tributary''s window needs Microsoft Edge WebView2, and that could not be added. Tributary is installed anyway. Run this setup again to retry.' + #13#10#13#10 + Why, mbError, MB_OK, IDOK);
      end;
    end;
  finally
    Page.Hide;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Folder: String;
begin
  Result := Fetch;
  if Result <> '' then Exit;
  Open := Running(False);
  if not CloseTributary then begin
    Result := 'Tributary did not close. Right-click its icon in the system tray, choose Quit, and try again.';
    Exit;
  end;
  if not Unpacked then Exit;
  Folder := ExpandConstant('{app}\dotnet');
  if DirExists(Folder) and not DelTree(Folder, True, True, True) or not RenameFile(Folder + '-new', Folder) then
    Result := 'The new .NET could not be put in place. Something may be using ' + Folder + '. Restart Windows and run this setup again.';
end;

function Ours: Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\Tributary.exe'));
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  { Whoever let Tributary start with Windows from another folder keeps that, from here. }
  if (CurStep = ssPostInstall) and RegValueExists(HKCU, RunKey, '{#Name}') then
    RegWriteStringValue(HKCU, RunKey, '{#Name}', '"' + ExpandConstant('{app}\Tributary.exe') + '" --minimized');
end;

function InitializeUninstall: Boolean;
var
  Code: Integer;
begin
  Result := CloseTributary;
  { After a crash a wireless controller is still hidden from everything but Tributary. The copy of installer-check.ps1 has its settings elsewhere, and always asks. }
  if Result and (('{#Suffix}' <> '') or FileExists(ExpandConstant('{userappdata}\Tributary\controller-hidden.txt'))) then
    Exec(ExpandConstant('{app}\Tributary.exe'), '--show-controller{#StringChange(Args, "'", "''")}', '', SW_HIDE, ewWaitUntilTerminated, Code);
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
  if FileExists(ExpandConstant('{userappdata}\Tributary\hidhide-installed-by-tributary.txt')) then
    Text := Text + #13#10#13#10 + 'HidHide, the driver for the wireless DualSense, is still in Windows too. To remove it, uninstall it under Settings > Apps, then restart Windows.';
  MsgBox(Text, mbInformation, MB_OK);
end;
