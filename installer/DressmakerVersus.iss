; Dressmaker Versus installer (Inno Setup 6).
; Installs BepInEx 5 (if not already present) and the plugin into the Dressmaker game folder.
; Running a newer installer updates in place; Add/Remove Programs uninstalls.
;
; Build:  iscc /DAppVersion=0.2.1 /DBepInExDir=..\build\bepinex /DPluginDll=..\bin\Release\DressmakerVersus.dll DressmakerVersus.iss

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef BepInExDir
  #define BepInExDir "..\build\bepinex"
#endif
#ifndef PluginDll
  #define PluginDll "..\bin\Release\DressmakerVersus.dll"
#endif

[Setup]
AppId={{A6F1C0D2-5E2B-4C8F-9B6D-2F7E1D3C9A41}
AppName=Dressmaker Versus
AppVersion={#AppVersion}
AppVerName=Dressmaker Versus {#AppVersion}
AppPublisher=Dressmaker Versus (unofficial fan mod)
AppPublisherURL=https://github.com/DillanMcDonald/dressmaker-versus
DefaultDirName={code:GetGameDir}
AppendDefaultDirName=no
DirExistsWarning=no
UsePreviousAppDir=yes
DisableProgramGroupPage=yes
DisableReadyPage=no
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\build\installer
OutputBaseFilename=DressmakerVersus-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName=Dressmaker Versus {#AppVersion} (mod for Dressmaker)
CloseApplications=yes
RestartApplications=no

[Messages]
SelectDirLabel3=Setup will install Dressmaker Versus into your Dressmaker game folder (the folder containing Dressmaker.exe).
SelectDirBrowseLabel=This should be your Steam Dressmaker folder. If it isn't, click Browse and pick the folder that contains Dressmaker.exe.

[Files]
; BepInEx mod loader: only when it isn't already installed (so an existing setup, and its uninstall state, is left alone).
Source: "{#BepInExDir}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: NeedBepInEx
Source: "{#PluginDll}"; DestDir: "{app}\BepInEx\plugins\DressmakerVersus"; Flags: ignoreversion

[UninstallDelete]
Type: files; Name: "{app}\BepInEx\DressmakerVersus\catalog.txt"
Type: dirifempty; Name: "{app}\BepInEx\plugins\DressmakerVersus"

[Code]
var
  BepInExWasPresent: Boolean;

function SteamGameDirFromRegistry(): string;
var
  Path: string;
begin
  Result := '';
  { Steam writes an uninstall entry per game with its install folder (any library). }
  if RegQueryStringValue(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 4019220', 'InstallLocation', Path) or
     RegQueryStringValue(HKLM32, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 4019220', 'InstallLocation', Path) then
    if FileExists(AddBackslash(Path) + 'Dressmaker.exe') then
      Result := Path;
end;

function GetGameDir(Param: string): string;
var
  Steam: string;
begin
  Result := SteamGameDirFromRegistry();
  if Result <> '' then exit;
  if RegQueryStringValue(HKCU, 'Software\Valve\Steam', 'SteamPath', Steam) then
  begin
    StringChangeEx(Steam, '/', '\', True);
    Result := AddBackslash(Steam) + 'steamapps\common\Dressmaker';
  end
  else
    Result := ExpandConstant('{commonpf32}\Steam\steamapps\common\Dressmaker');
end;

function IsGameRunning(): Boolean;
var
  Wmi, Procs: Variant;
begin
  Result := False;
  try
    Wmi := CreateOleObject('WbemScripting.SWbemLocator');
    Procs := Wmi.ConnectServer('.', 'root\CIMV2').ExecQuery('SELECT ProcessId FROM Win32_Process WHERE Name = ''Dressmaker.exe''');
    Result := Procs.Count > 0;
  except
  end;
end;

function WaitForGameClosed(): Boolean;
begin
  Result := True;
  while IsGameRunning() do
    if MsgBox('Dressmaker is running. Please close the game, then click Retry.', mbError, MB_RETRYCANCEL) = IDCANCEL then
    begin
      Result := False;
      exit;
    end;
end;

function InitializeSetup(): Boolean;
begin
  Result := WaitForGameClosed();
end;

function InitializeUninstall(): Boolean;
begin
  Result := WaitForGameClosed();
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = wpSelectDir) and not FileExists(AddBackslash(WizardDirValue()) + 'Dressmaker.exe') then
  begin
    MsgBox('Dressmaker.exe was not found in:' + #13#10 + WizardDirValue() + #13#10#13#10 +
           'Please choose your Dressmaker game folder.', mbError, MB_OK);
    Result := False;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  { Decide once, before any file is copied, so NeedBepInEx is stable for every BepInEx file. }
  if CurStep = ssInstall then
    BepInExWasPresent := FileExists(ExpandConstant('{app}\BepInEx\core\BepInEx.dll'));
end;

function NeedBepInEx(): Boolean;
begin
  Result := not BepInExWasPresent;
end;

procedure RemoveBepInExLoader();
var
  App: string;
begin
  App := ExpandConstant('{app}');
  DeleteFile(App + '\winhttp.dll');
  DeleteFile(App + '\doorstop_config.ini');
  DeleteFile(App + '\.doorstop_version');
  DeleteFile(App + '\changelog.txt');
  DelTree(App + '\BepInEx\core', True, True, True);
  DelTree(App + '\BepInEx\cache', True, True, True);
  DelTree(App + '\BepInEx\patchers', True, True, True);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent() and
     FileExists(ExpandConstant('{app}\winhttp.dll')) then
    if MsgBox('Dressmaker Versus has been removed.' + #13#10#13#10 +
              'Also remove the BepInEx mod loader, so the game runs completely unmodded?' + #13#10 +
              'Choose No if you use other BepInEx mods.' + #13#10#13#10 +
              '(Your versus save folder, submissions and BepInEx settings are kept either way.)',
              mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      RemoveBepInExLoader();
end;
