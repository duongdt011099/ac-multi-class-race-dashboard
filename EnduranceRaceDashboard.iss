#define MyAppName "Endurance Race Dashboard"
#define MyAppVersion "2.0.10"
#define MyAppPublisher "Endurance Race Dashboard"
#define MyAppExeName "multi-class-race-dashboard.exe"
#define MyLegacyServiceName "EnduranceRace"
; The installer's own memory of last time. install.json is what the app reads; this is only used to
; pre-fill the page on an upgrade, which matters when the game sits somewhere auto-detection misses.
#define MyRegKey "Software\Endurance Race Dashboard"
#define MyRegValue "GamePath"
#define MyPublishDir "publish"

; Publish fresh output every time the script is compiled, so the installer can never bundle a stale
; publish folder. Runs at compile time (preprocessor) from the script's own folder, and aborts the
; compile if dotnet fails rather than packaging whatever was left from the last build.
#define MyPublishCmd "/c dotnet publish platforms\windows\MulticlassRace.Windows.csproj -c Release -r win-x64 --self-contained true -o " + MyPublishDir
#define MyPublishResult Exec("cmd.exe", MyPublishCmd, SourcePath, 1, 1)
#if MyPublishResult != 0
  #error "dotnet publish failed - see the console window output. Fix the build and compile again."
#endif
; The CSP Lua app that the dashboard imports results from. Only the entry script, manifest, icon and
; the src folder of modules are shipped: the dashboard never needs lib.lua, and the results and debug
; log the app keeps next to itself are the user's, not ours.
#define MyLuaAppDir "assetto-corsa-app\Multi_Class"

[Setup]
AppId={{A8E6E5B0-3F2C-4F0A-9B15-6C4A1D2E9F01}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}

; The dashboard starts Assetto Corsa, which only works from a signed-in user session, so it is a
; per-user app: it must live somewhere a normal user can write to (it keeps its log next to the
; executable) and it starts from the sign-in shortcut.
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
UsePreviousAppDir=no

OutputDir=installer
; Must match UpdateCheck:InstallerFileName in appsettings.json - the update
; notification links the .exe produced by OutputBaseFilename as its download.
OutputBaseFilename=EnduranceRaceDashboardSetup
Compression=lzma
SolidCompression=yes

; Black & red look to match the dashboard. The images are drawn by
; installer-assets\make-logo.ps1 and then make-wizard-images.ps1; several sizes are listed so Setup picks a sharp one per DPI.
WizardStyle=modern dark
WizardImageFile=installer-assets\wizard-164.bmp,installer-assets\wizard-205.bmp,installer-assets\wizard-246.bmp,installer-assets\wizard-328.bmp
WizardSmallImageFile=installer-assets\wizard-small-55.bmp,installer-assets\wizard-small-69.bmp,installer-assets\wizard-small-83.bmp,installer-assets\wizard-small-110.bmp
SetupIconFile=Assets\favicon.ico
UninstallDisplayIcon={app}\{#MyAppExeName}

PrivilegesRequired=lowest
; Offered for one case only: removing the Windows service that older versions installed.
PrivilegesRequiredOverridesAllowed=dialog
UsedUserAreasWarning=no
ArchitecturesInstallIn64BitMode=x64compatible

[Files]
Source: "{#MyPublishDir}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion; Excludes: "wwwroot\uploads,app.db*,logs"

; The CSP Lua app goes into the user's game folder rather than {app}, because Assetto Corsa only
; loads apps\lua from there. Listing the top-level files individually and recursing only into src
; keeps the debug log and saved results the app keeps beside itself out of it. The entry script
; require()s its modules from src\, so the whole src tree must travel with it. uninsneveruninstall:
; the game folder belongs to the user and the dashboard has no business tidying it away. Copying
; through a [Files] entry rather than by hand also means a write failure is reported by Inno instead
; of being swallowed into a zero exit code.
Source: "{#MyLuaAppDir}\Multi_Class.lua"; DestDir: "{code:LuaAppDestDir}"; Flags: ignoreversion uninsneveruninstall
Source: "{#MyLuaAppDir}\manifest.ini"; DestDir: "{code:LuaAppDestDir}"; Flags: ignoreversion uninsneveruninstall
Source: "{#MyLuaAppDir}\icon.png"; DestDir: "{code:LuaAppDestDir}"; Flags: ignoreversion uninsneveruninstall
; config.json holds the hidden developer-mode flag; never overwrite a user's edited copy.
Source: "{#MyLuaAppDir}\config.json"; DestDir: "{code:LuaAppDestDir}"; Flags: onlyifdoesntexist uninsneveruninstall
Source: "{#MyLuaAppDir}\src\*.lua"; DestDir: "{code:LuaAppDestDir}\src"; Flags: ignoreversion recursesubdirs uninsneveruninstall
Source: "{#MyLuaAppDir}\fonts\*.ttf"; DestDir: "{code:LuaAppDestDir}\fonts"; Flags: ignoreversion uninsneveruninstall
; Banner pictures: the lights at the top, the rest one folder per language (banners\<language>\*.png,
; made by assetto-corsa-app\banner-source\make-banners.ps1). The clips audio.lua plays.
Source: "{#MyLuaAppDir}\banners\*.png"; DestDir: "{code:LuaAppDestDir}\banners"; Flags: ignoreversion recursesubdirs uninsneveruninstall
; Pictures of the leaderboard styles, shown in the app's settings.
Source: "{#MyLuaAppDir}\previews\*.png"; DestDir: "{code:LuaAppDestDir}\previews"; Flags: ignoreversion uninsneveruninstall
Source: "{#MyLuaAppDir}\sounds\*.mp3"; DestDir: "{code:LuaAppDestDir}\sounds"; Flags: ignoreversion uninsneveruninstall

; The splash an update shows while it installs (see BuildUpdateSplash): its background with the logo,
; and the two halves of its progress bar. Never installed; made by installer-assets\make-wizard-images.ps1.
Source: "installer-assets\splash-bg.bmp"; Flags: dontcopy
Source: "installer-assets\splash-bar-track.bmp"; Flags: dontcopy
Source: "installer-assets\splash-bar-fill.bmp"; Flags: dontcopy

[InstallDelete]
; Older versions started the app at sign-in through a Startup-folder shortcut. The app now owns that
; itself (a Run registry value it keeps in step with its "Start with Windows" setting), so the shortcut
; would start a second copy and could not be turned off from the dashboard.
Type: files; Name: "{userstartup}\Endurance Race Dashboard.lnk"
; Modules renamed or removed in a newer app version would otherwise stay behind in the game folder.
; Only the src tree is cleared; the debug log and saved results beside the entry script are left alone.
Type: filesandordirs; Name: "{code:LuaAppDestDir}\src"

[UninstallDelete]
; Written from code below, so the uninstaller never learns about it and has to be told. The files this
; installer puts into the Assetto Corsa folder are deliberately not listed: the game folder belongs to
; the user, and the app sitting next to it does no harm.
Type: files; Name: "{app}\install.json"

; Written by the app on its first run. Removed with install.json so that reinstalling really is a
; fresh start: leaving a baseline behind would let results written before the reinstall come back as
; import prompts, which is exactly the behaviour it exists to prevent.
Type: files; Name: "{app}\result-scan.json"

[Tasks]
; Inno only shows a shortcut as an option when it is tied to a task, so the desktop icon needs one.
; Tasks are checked unless told otherwise, so this is pre-ticked: the dashboard is a background app
; with no window, so an easy way back into it is the point. Add "Flags: unchecked" to opt out.
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"

[Icons]
; Every entry points at the executable. The app notices it is already running, asks that copy to
; show its window and steps aside, so clicking a shortcut always lands on the dashboard - even after
; the app has been closed from the tray. The dashboard has no address to bookmark: it only opens in
; its own window and needs the Microsoft Edge WebView2 Runtime (included with current Windows).
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--open-dashboard"
Name: "{group}\Start Dashboard"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--open-dashboard"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--open-dashboard"; Tasks: desktopicon

[Registry]
; The app writes this value itself on every start while "Start with Windows" is on (the default), under
; the same name: RunValueName in platforms\windows\DesktopSettings.cs. Type none only removes it on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Endurance Race Dashboard"; Flags: uninsdeletevalue

[UninstallRun]
; The dashboard is a windowless executable, so it cannot be closed from a window. Killing it is the
; only way to release the files, and it also removes the tray icon.
Filename: "{sys}\taskkill.exe"; Parameters: "/IM {#MyAppExeName} /F"; Flags: runhidden waituntilterminated; RunOnceId: "KillEnduranceRaceProcesses"
; Older versions installed a Windows service that ran the same executable in session 0, where it
; could not start the game. Leave nothing behind for it to hold on to.
Filename: "{sys}\sc.exe"; Parameters: "stop {#MyLegacyServiceName}"; Flags: runhidden waituntilterminated skipifdoesntexist; RunOnceId: "StopLegacyService"; Check: IsAdminInstallMode
Filename: "{sys}\sc.exe"; Parameters: "delete {#MyLegacyServiceName}"; Flags: runhidden waituntilterminated skipifdoesntexist; RunOnceId: "DeleteLegacyService"; Check: IsAdminInstallMode

[Run]
; Same cleanup on the way in, so an upgrade does not leave the old session-0 copy fighting for the
; port. Only possible with administrator rights, hence the dialog on the setup page.
Filename: "{sys}\sc.exe"; Parameters: "stop {#MyLegacyServiceName}"; Flags: runhidden waituntilterminated skipifdoesntexist; Check: IsAdminInstallMode
Filename: "{sys}\sc.exe"; Parameters: "delete {#MyLegacyServiceName}"; Flags: runhidden waituntilterminated skipifdoesntexist; Check: IsAdminInstallMode
; An update runs this setup silently with /RELAUNCH=1 and has already shut the app down, so the setup is
; what brings it back, with its window open. (2.0.7.2 and older may also pass /OPEN=0, which is ignored.)
; A normal install is left alone: the user starts it from the shortcut.
Filename: "{app}\{#MyAppExeName}"; Parameters: "--open-dashboard"; Flags: nowait runasoriginaluser; Check: ShouldRelaunch

[Code]
function ShouldRelaunch: Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;

{ ---- Update splash -------------------------------------------------------------------------------
  The app installs updates by running this setup with /SILENT /RELAUNCH=1: at startup (after the
  splash screen's download step) and from the update dialog, in this version and in every older one.
  A silent setup shows only its progress window, so in that case the wizard is turned into the same
  splash the app draws (Infrastructure\SplashScreen.cs).

  Setup's dark theme ignores the colours given to its own controls, so nothing here relies on them:
  the background (with the logo) is one bitmap covering the window, the progress bar is two stretched
  bitmaps, and the text sits on top in transparent labels. Setup's own controls are all hidden. }

const
  SplashWidth = 640;
  SplashHeight = 360;
  SplashBarLeft = 0;
  SplashBarTop = 356;
  SplashBarWidth = 640;
  SplashBarHeight = 4;
  SplashText = $F5F3F3;        { #f3f3f5 as BGR }
  SplashMuted = $BEB6B4;       { #b4b6be }

var
  SplashFill: TBitmapImage;
  SplashPercent: TLabel;

{ /SPLASHDEMO=1 (with /SILENT /ACFOLDER=<game folder>) shows the update splash and fills its bar, then
  stops before anything is installed, so the splash can be checked without a release to update to. }
function IsSplashDemo: Boolean;
begin
  Result := ExpandConstant('{param:SPLASHDEMO|0}') = '1';
end;

function IsUpdateSplash: Boolean;
begin
  Result := WizardSilent and (ShouldRelaunch or IsSplashDemo);
end;

procedure SetSplashProgress(Current, Maximum: Integer);
var
  Percent: Integer;
begin
  if (SplashFill = nil) or (Maximum <= 0) then
    Exit;

  Percent := (Current * 100) div Maximum;
  if Percent > 100 then
    Percent := 100;

  SplashFill.Width := (ScaleX(SplashBarWidth) * Percent) div 100;
  SplashFill.Visible := SplashFill.Width > 0;
  SplashPercent.Caption := IntToStr(Percent) + '%';
  WizardForm.Update;
end;

{ Setup calls this as files are written; the bar follows it. }
procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
begin
  if IsUpdateSplash then
    SetSplashProgress(CurProgress, MaxProgress);
end;

procedure RunSplashDemo;
var
  I: Integer;
begin
  for I := 0 to 100 do
  begin
    SetSplashProgress(I, 100);
    Sleep(50);
  end;
  Sleep(1500);
end;

function SplashLabel(const Caption: String; Left, Top, Width, Height, FontSize: Integer; FontColor: TColor;
  Bold: Boolean; Alignment: TAlignment): TLabel;
begin
  Result := TLabel.Create(WizardForm);
  Result.Parent := WizardForm;
  Result.AutoSize := False;
  Result.WordWrap := False;
  Result.Transparent := True;
  Result.Alignment := Alignment;
  Result.SetBounds(Left, Top, Width, Height);
  Result.Font.Name := 'Segoe UI';
  Result.Font.Size := FontSize;
  Result.Font.Color := FontColor;
  if Bold then
    Result.Font.Style := [fsBold];
  Result.Caption := Caption;
end;

function SplashBitmap(const FileName: String; Left, Top, Width, Height: Integer): TBitmapImage;
begin
  ExtractTemporaryFile(FileName);
  Result := TBitmapImage.Create(WizardForm);
  Result.Parent := WizardForm;
  Result.Bitmap.LoadFromFile(ExpandConstant('{tmp}\') + FileName);
  Result.Stretch := True;
  Result.SetBounds(Left, Top, Width, Height);
end;

{ Setup's buttons are moved off the window rather than hidden: Setup shows them again on every page
  change (the Cancel button reappears on the installing page), and a silent setup cannot move past a
  page whose Next button is hidden. Done here and again from CurPageChanged. }
procedure HideSetupButtons;
begin
  WizardForm.BackButton.Left := -ScaleX(1000);
  WizardForm.NextButton.Left := -ScaleX(1000);
  WizardForm.CancelButton.Left := -ScaleX(1000);
end;

procedure BuildUpdateSplash;
var
  W: Integer;
  Status: TLabel;
begin
  WizardForm.BorderStyle := bsNone;
  WizardForm.ClientWidth := ScaleX(SplashWidth);
  WizardForm.ClientHeight := ScaleY(SplashHeight);
  WizardForm.Position := poScreenCenter;
  W := WizardForm.ClientWidth;

  WizardForm.OuterNotebook.Visible := False;
  WizardForm.Bevel.Visible := False;
  HideSetupButtons;

  { Created back to front: background, bar, then text. }
  SplashBitmap('splash-bg.bmp', 0, 0, W, WizardForm.ClientHeight);
  SplashBitmap('splash-bar-track.bmp', ScaleX(SplashBarLeft), ScaleY(SplashBarTop), ScaleX(SplashBarWidth), ScaleY(SplashBarHeight));
  SplashFill := SplashBitmap('splash-bar-fill.bmp', ScaleX(SplashBarLeft), ScaleY(SplashBarTop), 0, ScaleY(SplashBarHeight));
  SplashFill.Visible := False;

  Status := SplashLabel('INSTALLING UPDATE V{#MyAppVersion}', ScaleX(44), ScaleY(290), ScaleX(470), ScaleY(24), 13, SplashText, False, taLeftJustify);
  Status.Font.Name := 'Segoe UI Black';
  SplashLabel('The dashboard restarts by itself when it is done.', ScaleX(44), ScaleY(315), ScaleX(470), ScaleY(20), 9, SplashMuted, False, taLeftJustify);
  SplashLabel('v{#MyAppVersion}', W - ScaleX(228), ScaleY(26), ScaleX(200), ScaleY(18), 8, SplashMuted, False, taRightJustify);
  SplashPercent := SplashLabel('0%', W - ScaleX(128), ScaleY(294), ScaleX(100), ScaleY(38), 20, SplashText, False, taRightJustify);
  SplashPercent.Font.Name := 'Segoe UI Black';
end;

var
  AcPage: TInputDirWizardPage;
  AcFolder: String;
  OriginalBrowseClick: TNotifyEvent;

function IsAssettoCorsaFolder(const Path: String): Boolean;
begin
  Result := False;
  if Path = '' then
    Exit;
  { Both names ship: acs.exe on retail installs, AssettoCorsa.exe on some Steam builds. }
  Result := FileExists(Path + '\acs.exe') or FileExists(Path + '\AssettoCorsa.exe');
end;

function CanWriteTo(const Path: String): Boolean;
var
  TestFile: String;
  Written: Boolean;
begin
  Result := False;
  if Path = '' then
    Exit;

  { A folder can be listed and still refuse writes, and a failure here means the Lua app silently
    does not get installed later, so this is worth the throwaway file. }
  TestFile := Path + '\_endurance_write_test.tmp';
  Written := False;
  try
    Written := SaveStringToFile(TestFile, 'test', False);
  except
    Written := False;
  end;

  if Written then
  begin
    Result := FileExists(TestFile);
    DeleteFile(TestFile);
  end;
end;

function FirstUsableFolder(const Folders: TArrayOfString): String;
var
  I: Integer;
begin
  Result := '';
  for I := 0 to GetArrayLength(Folders) - 1 do
  begin
    if IsAssettoCorsaFolder(Folders[I]) then
    begin
      Result := Folders[I];
      Exit;
    end;
  end;
end;

function ReadSteamPath: String;
var
  Value: String;
begin
  Result := '';
  if RegQueryStringValue(HKCU, 'Software\Valve\Steam', 'SteamPath', Value) and (Value <> '') then
  begin
    Result := Value;
    Exit;
  end;

  if RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node\Valve\Steam', 'InstallPath', Value) and
     (Value <> '') and (Value <> '0') then
  begin
    Result := Value;
  end;
end;

function DetectAssettoCorsaFolder: String;
var
  Steam: String;
begin
  Steam := ReadSteamPath;

  { Both spellings exist in the wild. Retail Steam installs use "Assetto Corsa", but plenty of
    installs - including plenty of sim racing setups - use "assettocorsa". }
  if Steam <> '' then
  begin
    Result := FirstUsableFolder([
      Steam + '\steamapps\common\Assetto Corsa',
      Steam + '\steamapps\common\assettocorsa']);
    if Result <> '' then
      Exit;
  end;

  Result := FirstUsableFolder([
    ExpandConstant('{commonpf32}\Steam\steamapps\common\Assetto Corsa'),
    ExpandConstant('{commonpf32}\Steam\steamapps\common\assettocorsa'),
    ExpandConstant('{commonpf}\Steam\steamapps\common\Assetto Corsa'),
    ExpandConstant('{commonpf}\Steam\steamapps\common\assettocorsa'),
    'C:\Assetto Corsa',
    'C:\assettocorsa']);
end;

function ReadPreviousGamePath: String;
var
  Value: String;
begin
  Result := '';
  if RegQueryStringValue(HKCU, '{#MyRegKey}', '{#MyRegValue}', Value) and (Value <> '') then
    Result := Value;
end;

procedure RefreshAcNext;
begin
  { Next follows whether there is a usable game folder, so the user cannot walk past the page into
    an install that quietly produces no liveries, no track previews and no Lua app. Checked against
    the box itself rather than a copy taken when the page opened, so it stays honest while editing. }
  AcFolder := Trim(AcPage.Values[0]);
  WizardForm.NextButton.Enabled := IsAssettoCorsaFolder(AcFolder) and CanWriteTo(AcFolder);
end;

procedure AcEditChanged(Sender: TObject);
begin
  RefreshAcNext;
end;

procedure AcBrowseClicked(Sender: TObject);
begin
  { Chained rather than replaced: Setup has its own handler on this button and overwriting it would
    leave a Browse button that does nothing. Refreshed afterwards because the folder picker sets the
    edit's text without going through OnChange, which would otherwise leave Next stale. }
  if OriginalBrowseClick <> nil then
    OriginalBrowseClick(Sender);
  RefreshAcNext;
end;

procedure InitializeWizard;
begin
  if IsUpdateSplash then
    BuildUpdateSplash;

  { /ACFOLDER= exists so the setup can be tested unattended and so a scripted rollout can skip the
    guessing. What was installed last time is the next best guess, and detection after that. }
  AcFolder := ExpandConstant('{param:ACFOLDER|}');
  if AcFolder = '' then
    AcFolder := ReadPreviousGamePath;
  if AcFolder = '' then
    AcFolder := DetectAssettoCorsaFolder;

  { A directory page rather than a plain text page, so the user gets a Browse button instead of being
    asked to type a path by hand. No "make new folder" button: this folder has to exist already.
    Anchored after the tasks page on purpose - hanging a second directory page directly off the
    program's own Select Directory page makes Setup abort when it tries to leave that page. }
  AcPage := CreateInputDirPage(wpSelectTasks, '', '', '', False, '');
  AcPage.Add('Assetto Corsa Game Folder:');
  AcPage.Values[0] := AcFolder;

  AcPage.Edits[0].OnChange := @AcEditChanged;
  if AcPage.Buttons[0] <> nil then
  begin
    OriginalBrowseClick := AcPage.Buttons[0].OnClick;
    AcPage.Buttons[0].OnClick := @AcBrowseClicked;
  end;
end;

function FolderProblem: String;
var
  Folder: String;
begin
  Folder := Trim(AcPage.Values[0]);
  if Folder = '' then
  begin
    Result := 'Choose the Assetto Corsa folder, the one that contains acs.exe.';
    Exit;
  end;

  if not IsAssettoCorsaFolder(Folder) then
  begin
    Result := 'There is no acs.exe or AssettoCorsa.exe in "' + Folder + '".' + #13#10 + #13#10 +
      'Pick the Assetto Corsa folder itself, not the Steam library that holds it.';
    Exit;
  end;

  Result := 'The dashboard could not write to "' + Folder + '", so the Multiple Class Race app ' +
    'cannot be installed into it.' + #13#10 + #13#10 +
    'Go back and choose "Install for all users".';
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if IsUpdateSplash then
    HideSetupButtons;

  { Re-checked on entry as well as on edit: coming back to the page is the one moment the box can
    have changed without firing anything. }
  if CurPageID = AcPage.ID then
    RefreshAcNext;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = AcPage.ID then
  begin
    { Worked out here rather than read back off the Next button: in a silent run there is no button
      to read, and a page nobody can leave is the worst possible outcome for an unattended install. }
    AcFolder := Trim(AcPage.Values[0]);
    Result := IsAssettoCorsaFolder(AcFolder) and CanWriteTo(AcFolder);
    WizardForm.NextButton.Enabled := Result;

    if not Result then
      MsgBox(FolderProblem, mbError, MB_OK);
  end;
end;

function JsonEscape(const Value: String): String;
var
  I: Integer;
  Piece: String;
begin
  { Hand rolled rather than StringChangeEx: only backslashes and quotes can need escaping in a
    Windows path, and a loop says exactly which two without depending on the signature. }
  Result := '';
  for I := 1 to Length(Value) do
  begin
    Piece := Value[I];
    if Piece = '\' then
      Result := Result + '\\'
    else if Piece = '"' then
      Result := Result + '\"'
    else
      Result := Result + Piece;
  end;
end;

procedure WriteInstallJson;
var
  Content: String;
begin
  Content := '{"GamePath":"' + JsonEscape(AcFolder) + '"}';
  { UTF-8 because a Windows user name can carry anything, and the app reads the file with a reader
    that copes with the byte order mark this writes. }
  SaveStringsToUTF8File(ExpandConstant('{app}\install.json'), [Content], False);
  RegWriteStringValue(HKCU, '{#MyRegKey}', '{#MyRegValue}', AcFolder);
  Log('Wrote install.json with game path ' + AcFolder);
end;

{ Destination for the Lua app files named in [Files]. Asked for while files are copied, which
  is after the wizard pages, so AcFolder is already the user's answer. }
function LuaAppDestDir(Param: String): String;
begin
  Result := AcFolder + '\apps\lua\Multi_Class';
end;

procedure VerifyLuaApp;
var
  DestDir: String;
begin
  DestDir := LuaAppDestDir('');
  if FileExists(DestDir + '\Multi_Class.lua') and FileExists(DestDir + '\src\state.lua') then
  begin
    Log('Multiple Class Race app installed into ' + DestDir);
    Exit;
  end;

  { Inno reports a copy failure itself and fails the install, so reaching here means something
    quieter went wrong. Worth saying out loud rather than letting the user discover it when the app
    does not show up in Assetto Corsa. }
  MsgBox('The dashboard was installed, but the Multiple Class Race app is not in "' +
    DestDir + '".' + #13#10 + #13#10 +
    'Run the dashboard installer again to put it there, or copy Multi_Class.lua, manifest.ini, ' +
    'icon.png and the src folder from its assetto-corsa-app\Multi_Class folder into that folder by hand.',
    mbError, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  { The splash is only on screen from this step on. Abort here rolls back before any file is touched. }
  if (CurStep = ssInstall) and IsSplashDemo then
  begin
    RunSplashDemo;
    Abort;
  end;

  if CurStep = ssPostInstall then
  begin
    WriteInstallJson;
    VerifyLuaApp;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';

  if (not IsAdminInstallMode) and
     RegKeyExists(HKEY_LOCAL_MACHINE, 'SYSTEM\CurrentControlSet\Services\{#MyLegacyServiceName}') then
  begin
    Result := 'An older version installed a Windows service called {#MyLegacyServiceName}, and it is still running.' +
              Chr(13) + Chr(10) + Chr(13) + Chr(10) +
              'Choose "Install for all users" on the setup page to let the installer remove it. ' +
              'Otherwise the old copy keeps the dashboard port and the new one will not start.';
    Exit;
  end;

  { Unattended installs never show the page, so they get one final chance at the guesses made in
    InitializeWizard instead of writing an install.json that points nowhere. }
  if not IsAssettoCorsaFolder(AcFolder) then
    Result := 'No Assetto Corsa folder was given and none could be detected. Pass /ACFOLDER="<path>" ' +
              'to install unattended, or rerun the setup and choose the folder on screen.';
end;
