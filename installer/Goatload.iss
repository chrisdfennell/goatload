; Per-user Goatload installer. Built by scripts/build-installer.ps1, which passes /DVersion=<x.y.z>.
#ifndef Version
  #error Pass /DVersion=<x.y.z> (scripts/build-installer.ps1 does)
#endif
; It also passes /DFirefoxStore=, /DChromeStore= and /DEdgeStore= with each store page whose ID is set
; (scripts/store-pages.ps1, from installer\store-pages.json and extension\ids.json); a page not passed isn't offered.

[Setup]
AppId={{8C40E117-5240-4868-BACC-18196BB0E776}
AppName=Goatload
AppVersion={#Version}
AppPublisher=Christopher Fennell
AppPublisherURL=https://goatload.win
AppSupportURL=https://github.com/chrisdfennell/goatload/issues
VersionInfoVersion={#Version}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DefaultDirName={localappdata}\Programs\Goatload
DisableDirPage=yes
DisableProgramGroupPage=yes
WizardStyle=modern
SetupIconFile=..\src\Goatload.App\goatload.ico
UninstallDisplayIcon={app}\Goatload.exe
; Without the version in the name: winget finds the installed app by name and publisher.
UninstallDisplayName=Goatload
Compression=lzma2/ultra64
SolidCompression=yes
OutputDir=..\artifacts
OutputBaseFilename=Goatload-Setup-{#Version}
; The command line's folder goes on the user's PATH: running terminals hear about it.
ChangesEnvironment=yes

[Tasks]
Name: "autostart"; Description: "Start Goatload with Windows"
Name: "handlers"; Description: "Open magnet links and .torrent files with Goatload"

[InstallDelete]
; The unpacked extension is replaced whole, as install-local.ps1 does, so no stale file survives an upgrade.
Type: filesandordirs; Name: "{app}\extension"
; Older versions could ship the Firefox add-on file here; the add-on now comes from its store page.
Type: filesandordirs; Name: "{app}\firefox"

[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Same layout as install-local.ps1: ToolPaths searches {app}\tools, and YtDlpUpdate.IsOurs treats it as ours.
Source: "..\tools\*"; DestDir: "{app}\tools"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\extension\*"; DestDir: "{app}\extension"; Excludes: "\test,\scripts,\package.json"; Flags: ignoreversion recursesubdirs createallsubdirs

[Registry]
; goatload (cli\goatload.exe) from any terminal; uninstall takes it off again (RemoveFromPath).
Root: HKCU; Subkey: "Environment"; ValueType: expandsz; ValueName: "Path"; ValueData: "{olddata};{app}\cli"; Check: NeedsAddPath(ExpandConstant('{app}\cli'))

[Icons]
Name: "{userprograms}\Goatload"; Filename: "{app}\Goatload.exe"; WorkingDir: "{app}"; Comment: "Goatload download manager"

[Run]
; --setup runs in [Code] (CurStepChanged) so a failed registration is reported, not swallowed.
Filename: "{app}\Goatload.exe"; Parameters: "--tray"; Description: "Start Goatload"; Flags: nowait postinstall
; The store pages, each in its own browser and only when that browser is installed. Ticked on a first install,
; unticked on an upgrade (CurPageChanged). Firefox installs add-ons only from AMO or a file now, never from the registry.
#ifdef FirefoxStore
Filename: "{code:BrowserExe|firefox.exe}"; Parameters: """{#FirefoxStore}"""; Description: "Get Goatload for Firefox"; Flags: nowait postinstall skipifsilent; Check: HasBrowser('firefox.exe')
#endif
#ifdef ChromeStore
Filename: "{code:BrowserExe|chrome.exe}"; Parameters: """{#ChromeStore}"""; Description: "Get Goatload for Chrome"; Flags: nowait postinstall skipifsilent; Check: HasBrowser('chrome.exe')
#endif
#ifdef EdgeStore
Filename: "{code:BrowserExe|msedge.exe}"; Parameters: """{#EdgeStore}"""; Description: "Get Goatload for Edge"; Flags: nowait postinstall skipifsilent; Check: HasBrowser('msedge.exe')
#endif

[UninstallRun]
Filename: "{app}\Goatload.exe"; Parameters: "--quit"; Flags: runhidden; RunOnceId: "QuitGoatload"
Filename: "{app}\Goatload.exe"; Parameters: "--uninstall-cleanup"; Flags: runhidden; RunOnceId: "CleanupGoatload"

[UninstallDelete]
; yt-dlp updates itself in place and can leave files Setup never installed.
Type: filesandordirs; Name: "{app}\tools"

[Code]
const
  RuntimeKey = 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App';

function HasDesktopRuntime10(RootKey: Integer): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetValueNames(RootKey, RuntimeKey, Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if Copy(Names[I], 1, 3) = '10.' then
        Result := True;
end;

function InitializeSetup(): Boolean;
begin
  // The .NET installer writes this key in the 32-bit view; check both views and the per-user one.
  Result := HasDesktopRuntime10(HKLM32) or HasDesktopRuntime10(HKLM64) or HasDesktopRuntime10(HKCU);
  if not Result then
    SuppressibleMsgBox('Goatload needs the .NET 10 Desktop Runtime: https://dotnet.microsoft.com/download/dotnet/10.0',
      mbCriticalError, MB_OK, IDOK);
end;

var
  // True when this run replaces an installed Goatload (set in PrepareToInstall, before the files are copied).
  Upgrade: Boolean;

// A browser's exe (firefox.exe, chrome.exe, msedge.exe) from App Paths, per-user install first, or '' when it isn't installed.
function BrowserExe(Exe: String): String;
begin
  if not RegQueryStringValue(HKCU, 'SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\' + Exe, '', Result) then
    if not RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\' + Exe, '', Result) then
      Result := '';
  Result := RemoveQuotes(Result);
  if (Result <> '') and not FileExists(Result) then
    Result := '';
end;

function HasBrowser(Exe: String): Boolean;
begin
  Result := BrowserExe(Exe) <> '';
end;

// An upgrade already has the extensions it wants: its "Get Goatload for <browser>" boxes start unticked.
procedure CurPageChanged(CurPageID: Integer);
var
  I: Integer;
begin
  if (CurPageID <> wpFinished) or not Upgrade then
    Exit;
  for I := 0 to WizardForm.RunList.Items.Count - 1 do
    if Pos('Get Goatload for ', WizardForm.RunList.ItemCaption[I]) = 1 then
      WizardForm.RunList.Checked[I] := False;
end;

// True when Dir isn't on the user's PATH yet.
function NeedsAddPath(Dir: String): Boolean;
var
  Path: String;
begin
  if not RegQueryStringValue(HKCU, 'Environment', 'Path', Path) then
    Result := True
  else
    Result := Pos(';' + Lowercase(Dir) + ';', ';' + Lowercase(Path) + ';') = 0;
end;

// Takes Dir off the user's PATH, leaving every other entry as it was.
procedure RemoveFromPath(Dir: String);
var
  Path: String;
  P: Integer;
begin
  if not RegQueryStringValue(HKCU, 'Environment', 'Path', Path) then
    Exit;
  Path := ';' + Path + ';';
  P := Pos(';' + Lowercase(Dir) + ';', Lowercase(Path));
  if P = 0 then
    Exit;
  Delete(Path, P, Length(Dir) + 1);
  Path := Copy(Path, 2, Length(Path) - 2);
  RegWriteExpandStringValue(HKCU, 'Environment', 'Path', Path);
end;

// True while a Goatload.exe, aria2c.exe or yt-dlp.exe (its daily -U can outlive Goatload) started from Dir (or below it) is running.
function RunningFrom(const Dir: String): Boolean;
var
  Locator, Wmi, Procs, P: Variant;
  I: Integer;
  Prefix, Path: String;
begin
  Result := False;
  Prefix := Lowercase(AddBackslash(Dir));
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Wmi := Locator.ConnectServer('.', 'root\CIMV2');
    Procs := Wmi.ExecQuery('SELECT ExecutablePath FROM Win32_Process WHERE Name = ''Goatload.exe'' OR Name = ''aria2c.exe'' OR Name = ''yt-dlp.exe''');
    for I := 0 to Procs.Count - 1 do
    begin
      P := Procs.ItemIndex(I);
      if not VarIsNull(P.ExecutablePath) then
      begin
        Path := P.ExecutablePath;
        if Pos(Prefix, Lowercase(Path)) = 1 then
          Result := True;
      end;
    end;
  except
    Log('Process check failed: ' + GetExceptionMessage);
  end;
end;

// Asks a running Goatload to quit (aria2 keeps its .aria2 files) and waits up to 15 s for it, aria2c and yt-dlp to exit.
function QuitGoatload(): Boolean;
var
  Exe: String;
  Code, I: Integer;
begin
  Exe := ExpandConstant('{app}\Goatload.exe');
  if FileExists(Exe) then
    Exec(Exe, '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
  for I := 1 to 30 do
  begin
    if not RunningFrom(ExpandConstant('{app}')) then
    begin
      Result := True;
      Exit;
    end;
    Sleep(500);
  end;
  Result := not RunningFrom(ExpandConstant('{app}'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  Upgrade := FileExists(ExpandConstant('{app}\Goatload.exe'));
  if not QuitGoatload() then
    Result := 'Goatload is still running. Quit it from its tray icon, close anything using the goatload command (an AI assistant''s MCP server too), then run Setup again.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Params: String;
  Code: Integer;
begin
  if CurStep <> ssPostInstall then
    Exit;
  Params := '--setup';
  if WizardIsTaskSelected('autostart') then
    Params := Params + ' --autostart';
  if WizardIsTaskSelected('handlers') then
    Params := Params + ' --handlers';
  if not Exec(ExpandConstant('{app}\Goatload.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
    SuppressibleMsgBox('Goatload was installed, but it could not register itself with the browsers and Windows (exit code ' +
      IntToStr(Code) + '). Run Setup again to retry.', mbError, MB_OK, IDOK);
end;

// Deletes only what Goatload writes in its data folder: a private or download folder may have been put inside it.
procedure DeleteGoatloadData();
var
  Data: String;
begin
  Data := ExpandConstant('{localappdata}\Goatload\');
  DeleteFile(Data + 'settings.json');
  DeleteFile(Data + 'settings.json.tmp');
  DeleteFile(Data + 'settings.bad.json');
  DeleteFile(Data + 'private.bin');
  DeleteFile(Data + 'private.bin.tmp');
  DeleteFile(Data + 'dht.dat');
  DeleteFile(Data + 'cli-session'); // the command line's private unlock (DPAPI)
  DelTree(Data + 'goatload.db*', False, True, False); // the database and its -wal/-shm/-journal files
  DelTree(Data + 'torrents', True, True, True);
  DelTree(Data + 'tmp', True, True, True);
  DelTree(Data + 'native-host', True, True, True);
  RemoveDir(RemoveBackslash(Data)); // fails, keeping the folder, if anything else is still in it
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  // Before [UninstallRun] and the file removal: files still in use would be left behind.
  if CurUninstallStep = usUninstall then
  begin
    QuitGoatload();
    RemoveFromPath(ExpandConstant('{app}\cli'));
  end;
  if CurUninstallStep = usPostUninstall then
    if SuppressibleMsgBox('Also delete Goatload''s download list and settings? Downloaded files are never touched.',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
      DeleteGoatloadData();
end;
