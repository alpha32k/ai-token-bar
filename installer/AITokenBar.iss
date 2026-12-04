#include "PackageVersion.iss"

[Setup]
AppId=AITokenBar
AppName=AI Token Bar
AppVersion={#PackageVersion}
AppPublisher=alpha32k
DefaultDirName={localappdata}\Programs\AITokenBar
DisableDirPage=no
DirExistsWarning=no
DisableProgramGroupPage=yes
DisableWelcomePage=no
DisableReadyPage=yes
DisableStartupPrompt=yes
ShowLanguageDialog=yes
LanguageDetectionMethod=uilanguage
UsePreviousAppDir=no
UsePreviousLanguage=no
PrivilegesRequired=lowest
SetupArchitecture=x64
ArchitecturesAllowed=x64os
MinVersion=10.0.19044
SetupMutex=Local\AITokenBar.Setup
CloseApplications=no
RestartApplications=no
WizardStyle=modern dynamic
WizardImageFile=
WizardSmallImageFile=
OutputDir=.
OutputBaseFilename=Setup
Compression=lzma2
SolidCompression=yes
RedirectionGuard=yes
UninstallDisplayIcon={app}\AITokenBar.exe

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"

[CustomMessages]
en.DesktopOption=Create a &desktop shortcut
tr.DesktopOption=&Masaüstü kısayolu oluştur
en.StartupOption=Start AI Token Bar with &Windows
tr.StartupOption=AI Token Bar'ı &Windows ile başlat
en.LaunchOption=&Launch AI Token Bar
tr.LaunchOption=AI Token Bar'ı &başlat
en.ExistingInstall=AI Token Bar is already registered for this user. Use its installed update or uninstall workflow first.
tr.ExistingInstall=AI Token Bar bu kullanıcı için zaten kayıtlı. Önce kurulu sürümün güncelleme veya kaldırma işlemini kullanın.
en.InvalidTarget=Choose a new folder on a fixed local drive. Use a writable folder outside Windows, Program Files and the AI Token Bar settings folder.
tr.InvalidTarget=Sabit bir yerel sürücüde yeni bir klasör seçin. Windows, Program Files ve AI Token Bar ayar klasörü dışında yazılabilir bir klasör kullanın.
en.ShortcutConflict=The selected shortcut location is unavailable or already contains an AI Token Bar shortcut. Clear the corresponding checkbox or resolve the shortcut conflict first.
tr.ShortcutConflict=Seçilen kısayol konumu kullanılamıyor veya zaten bir AI Token Bar kısayolu içeriyor. İlgili kutunun işaretini kaldırın veya kısayol çakışmasını giderin.
en.RunNormally=Run this operation from your regular Windows account without elevation.
tr.RunNormally=Bu işlemi normal Windows hesabınızla, yönetici yetkisi kullanmadan çalıştırın.
en.CloseApp=Exit AI Token Bar from its tray menu and try uninstalling again.
tr.CloseApp=Bildirim alanı menüsünden AI Token Bar'dan çıkın ve kaldırmayı yeniden deneyin.
en.OwnershipConflict=An installed file or shortcut has changed or could not be checked. Restore the original files or move the changed shortcut to a safe location before retrying removal.
tr.OwnershipConflict=Kurulu bir dosya veya kısayol değişmiş ya da denetlenemiyor. Kaldırmayı yeniden denemeden önce orijinal dosyaları geri yükleyin veya değişen kısayolu güvenli bir konuma taşıyın.
en.RemovePreferences=Remove AI Token Bar preferences and their backup as well? Choose No to keep them for a later installation.
tr.RemovePreferences=AI Token Bar tercihleri ve yedekleri de silinsin mi? Daha sonraki bir kurulum için saklamak istiyorsanız Hayır'ı seçin.
en.PreferencesKept=Some preferences could not be removed safely. They remain in the AI Token Bar folder under Local AppData.
tr.PreferencesKept=Bazı tercihler güvenli biçimde silinemedi. Local AppData altındaki AI Token Bar klasöründe kaldılar.

[Files]
#include "PayloadFiles.iss"

[Icons]
Name: "{userdesktop}\AI Token Bar"; Filename: "{app}\AITokenBar.exe"; WorkingDir: "{app}"; Check: WantDesktopShortcut
Name: "{userstartup}\AI Token Bar"; Filename: "{app}\AITokenBar.exe"; WorkingDir: "{app}"; Check: WantStartupShortcut

[Run]
Filename: "{app}\AITokenBar.exe"; WorkingDir: "{app}"; Description: "{cm:LaunchOption}"; Flags: postinstall nowait skipifsilent

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\AITokenBar_is1';
  InvalidAttributes = $FFFFFFFF;
  AttributeDirectory = $10;
  AttributeReparsePoint = $400;
  ErrorFileNotFound = 2;
  ErrorPathNotFound = 3;
  FixedDrive = 3;

var
  DesktopOption: TNewCheckBox;
  StartupOption: TNewCheckBox;
  RemovePreferences: Boolean;

function GetFileAttributesW(const FileName: String): Cardinal;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function GetDriveTypeW(const RootPathName: String): Cardinal;
  external 'GetDriveTypeW@kernel32.dll stdcall';

function CreateFileW(const FileName: String; Access, ShareMode: Cardinal; Security: NativeUInt;
  CreationDisposition, Flags: Cardinal; Template: NativeUInt): NativeInt;
  external 'CreateFileW@kernel32.dll stdcall';

function CloseHandle(Handle: NativeInt): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

function ReadAttributes(const Path: String; var Attributes: Cardinal): Boolean;
var
  ErrorCode: Integer;
begin
  Attributes := GetFileAttributesW(Path);
  if Attributes <> InvalidAttributes then begin
    Result := True;
    Exit;
  end;
  ErrorCode := DLLGetLastError;
  Result := (ErrorCode = ErrorFileNotFound) or (ErrorCode = ErrorPathNotFound);
end;

function OrdinaryPath(Path: String): Boolean;
var
  Attributes: Cardinal;
  Parent: String;
begin
  Result := False;
  while Path <> '' do begin
    if not ReadAttributes(Path, Attributes) then Exit;
    if (Attributes <> InvalidAttributes) and ((Attributes and AttributeReparsePoint) <> 0) then Exit;
    Parent := ExtractFileDir(Path);
    if SameText(Parent, Path) then Break;
    Path := Parent;
  end;
  Result := True;
end;

function AtOrBelow(const Path, Root: String): Boolean;
begin
  Result := SameText(Path, Root) or PathStartsWith(Path, AddBackslash(Root), True);
end;

function IsReservedComponent(const Name: String): Boolean;
var
  Stem: String;
  Dot: Integer;
begin
  Stem := Uppercase(Name);
  Dot := Pos('.', Stem);
  if Dot > 0 then Stem := Trim(Copy(Stem, 1, Dot - 1));
  Result := (Stem = 'CON') or (Stem = 'PRN') or (Stem = 'AUX') or (Stem = 'NUL') or
    (Copy(Stem, 1, 3) = 'COM') and (Length(Stem) = 4) or
    (Copy(Stem, 1, 3) = 'LPT') and (Length(Stem) = 4);
end;

function HasSafeComponents(const Path: String): Boolean;
var
  Components: TArrayOfString;
  Index: Integer;
  Component: String;
begin
  Result := False;
  if PathHasInvalidCharacters(Path, True) or (Pos('/', Path) <> 0) or (Pos('~', Path) <> 0) then Exit;
  Components := StringSplit(Copy(Path, 4, Length(Path)), ['\'], stAll);
  for Index := 0 to GetArrayLength(Components) - 1 do begin
    Component := Components[Index];
    if (Component = '') or (Component <> Trim(Component)) or
       (Copy(Component, Length(Component), 1) = '.') or IsReservedComponent(Component) then Exit;
  end;
  Result := True;
end;

function ValidTarget(Path: String): Boolean;
var
  Attributes: Cardinal;
  Root: String;
begin
  Result := False;
  Path := RemoveBackslashUnlessRoot(Path);
  Root := Copy(Path, 1, 3);
  if (Length(Path) < 4) or (Copy(Root, 2, 2) <> ':\') or
     (Pos(Uppercase(Copy(Root, 1, 1)), 'ABCDEFGHIJKLMNOPQRSTUVWXYZ') = 0) then Exit;
  if not HasSafeComponents(Path) then Exit;
  if not SameText(Path, ExpandFileName(Path)) then Exit;
  if GetDriveTypeW(Root) <> FixedDrive then Exit;
  if AtOrBelow(Path, ExpandConstant('{win}')) or AtOrBelow(Path, ExpandConstant('{commonpf64}')) or
     AtOrBelow(Path, ExpandConstant('{commonpf32}')) or AtOrBelow(Path, ExpandConstant('{commonappdata}')) or
     AtOrBelow(Path, ExpandConstant('{localappdata}\AITokenBar')) or
     AtOrBelow(Path, ExpandConstant('{tmp}')) then Exit;
  if not OrdinaryPath(Path) or not ReadAttributes(Path, Attributes) then Exit;
  Result := Attributes = InvalidAttributes;
end;

function DesktopShortcut: String;
begin
  Result := ExpandConstant('{userdesktop}\AI Token Bar.lnk');
end;

function StartupShortcut: String;
begin
  Result := ExpandConstant('{userstartup}\AI Token Bar.lnk');
end;

function ShortcutAvailable(const Path: String): Boolean;
var
  Attributes: Cardinal;
begin
  Result := OrdinaryPath(Path) and ReadAttributes(Path, Attributes) and (Attributes = InvalidAttributes);
end;

function WantDesktopShortcut: Boolean;
begin
  Result := DesktopOption.Checked and ShortcutAvailable(DesktopShortcut);
end;

function WantStartupShortcut: Boolean;
begin
  Result := StartupOption.Checked and ShortcutAvailable(StartupShortcut);
end;

function ValidateOptions: String;
begin
  Result := '';
  if RegKeyExists(HKCU64, UninstallKey) then
    Result := CustomMessage('ExistingInstall')
  else if not ValidTarget(WizardDirValue) then
    Result := CustomMessage('InvalidTarget')
  else if (DesktopOption.Checked and not ShortcutAvailable(DesktopShortcut)) or
          (StartupOption.Checked and not ShortcutAvailable(StartupShortcut)) then
    Result := CustomMessage('ShortcutConflict');
end;

function InitializeSetup: Boolean;
begin
  Result := not IsAdmin;
  if not Result then
    SuppressibleMsgBox(CustomMessage('RunNormally'), mbError, MB_OK, IDOK);
end;

procedure InitializeWizard;
begin
  DesktopOption := TNewCheckBox.Create(WizardForm);
  DesktopOption.Parent := WizardForm.SelectDirPage;
  DesktopOption.Left := WizardForm.DirEdit.Left;
  DesktopOption.Top := WizardForm.DirEdit.Top + WizardForm.DirEdit.Height + ScaleY(18);
  DesktopOption.Width := WizardForm.DirEdit.Width;
  DesktopOption.Caption := CustomMessage('DesktopOption');
  DesktopOption.Checked := True;
  StartupOption := TNewCheckBox.Create(WizardForm);
  StartupOption.Parent := WizardForm.SelectDirPage;
  StartupOption.Left := DesktopOption.Left;
  StartupOption.Top := DesktopOption.Top + DesktopOption.Height + ScaleY(7);
  StartupOption.Width := DesktopOption.Width;
  StartupOption.Caption := CustomMessage('StartupOption');
  StartupOption.Checked := True;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Problem: String;
begin
  Result := True;
  if CurPageID <> wpSelectDir then Exit;
  Problem := ValidateOptions;
  Result := Problem = '';
  if not Result then
    SuppressibleMsgBox(Problem, mbError, MB_OK, IDOK);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := ValidateOptions;
end;

function CheckInstalledFile(const Path, ExpectedHash: String): Boolean;
var
  Attributes: Cardinal;
begin
  Result := False;
  if not OrdinaryPath(Path) or not ReadAttributes(Path, Attributes) then Exit;
  if Attributes = InvalidAttributes then begin
    Result := True;
    Exit;
  end;
  if (Attributes and AttributeDirectory) <> 0 then Exit;
  Result := SameText(GetSHA256OfFile(Path), ExpectedHash);
end;

function VerifyInstalledPayload(const Root: String): Boolean;
begin
  Result := False;
#include "PayloadIntegrity.iss"
  Result := True;
end;

function ShortcutStillOwned(const Path, ExePath: String): Boolean;
var
  Attributes: Cardinal;
  Shell, Link: Variant;
begin
  Result := False;
  if not OrdinaryPath(Path) or not ReadAttributes(Path, Attributes) then Exit;
  if Attributes = InvalidAttributes then begin
    Result := True;
    Exit;
  end;
  if (Attributes and AttributeDirectory) <> 0 then Exit;
  Shell := CreateOleObject('WScript.Shell');
  Link := Shell.CreateShortcut(Path);
  Result := SameText(Link.TargetPath, ExePath) and (Link.Arguments = '');
end;

function ApplicationClosed(const Path: String): Boolean;
var
  Handle: NativeInt;
begin
  Result := True;
  if not FileExists(Path) then Exit;
  Handle := CreateFileW(Path, $40000000, 0, 0, 3, $80, 0);
  Result := Handle <> -1;
  if Result then CloseHandle(Handle);
end;

function InitializeUninstall: Boolean;
var
  AppRoot, ExePath: String;
begin
  Result := False;
  if IsAdmin then begin
    SuppressibleMsgBox(CustomMessage('RunNormally'), mbError, MB_OK, IDOK);
    Exit;
  end;
  AppRoot := ExpandConstant('{app}');
  ExePath := AppRoot + '\AITokenBar.exe';
  try
    if not VerifyInstalledPayload(AppRoot) or
       not ShortcutStillOwned(DesktopShortcut, ExePath) or
       not ShortcutStillOwned(StartupShortcut, ExePath) then begin
      SuppressibleMsgBox(CustomMessage('OwnershipConflict'), mbError, MB_OK, IDOK);
      Exit;
    end;
  except
    SuppressibleMsgBox(CustomMessage('OwnershipConflict'), mbError, MB_OK, IDOK);
    Exit;
  end;
  if not ApplicationClosed(ExePath) then begin
    SuppressibleMsgBox(CustomMessage('CloseApp'), mbError, MB_OK, IDOK);
    Exit;
  end;
  if not UninstallSilent then
    RemovePreferences := SuppressibleMsgBox(CustomMessage('RemovePreferences'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
  Result := True;
end;

function DeletePreference(const Path: String): Boolean;
var
  Attributes: Cardinal;
begin
  Result := False;
  if not OrdinaryPath(Path) or not ReadAttributes(Path, Attributes) then Exit;
  if Attributes = InvalidAttributes then
    Result := True
  else if (Attributes and AttributeDirectory) = 0 then
    Result := DeleteFile(Path);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Root: String;
  RemovedMain, RemovedBackup: Boolean;
begin
  if (CurUninstallStep <> usPostUninstall) or not RemovePreferences then Exit;
  Root := ExpandConstant('{localappdata}\AITokenBar\');
  RemovedMain := DeletePreference(Root + 'settings.json');
  RemovedBackup := DeletePreference(Root + 'settings.backup.json');
  if not RemovedMain or not RemovedBackup then
    SuppressibleMsgBox(CustomMessage('PreferencesKept'), mbError, MB_OK, IDOK);
end;
