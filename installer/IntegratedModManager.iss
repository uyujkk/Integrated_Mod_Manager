; Per-user Windows installer for Integrated Mod Manager (Inno Setup 7). scripts\package-installer.ps1 builds it
; from the verified release ZIP, so the installer and the ZIP carry exactly the same files.
;
; The app keeps its settings, caches, backups and logs in its own folder and updates itself in place, so it is
; installed for the current user (no administrator rights) into a folder that user can write to, by default
; %LOCALAPPDATA%\Programs\Integrated Mod Manager. Uninstalling removes the program files, including files added by
; in-app updates (listed in .managed-files.txt), and leaves the user's data.

#ifndef AppVersion
  #error Pass /DAppVersion=<version>, as scripts\package-installer.ps1 does.
#endif
#ifndef FileVersion
  #error Pass /DFileVersion=<x.y.z.0>.
#endif
#ifndef SourceDir
  #error Pass /DSourceDir=<unpacked release ZIP>.
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif
#ifndef OutputName
  #define OutputName "Integrated_Mod_Manager-Setup-v" + AppVersion
#endif

#define AppName "Integrated Mod Manager"
#define Launcher "IntegratedModManager.exe"
#define RepositoryUrl "https://github.com/uyujkk/Integrated_Mod_Manager"

[Setup]
AppId={{F4D32B77-A1A5-4D9C-A51E-D5E2C3A60C5C}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=uyujkk
AppPublisherURL={#RepositoryUrl}
AppSupportURL={#RepositoryUrl}/issues
AppUpdatesURL={#RepositoryUrl}/releases
VersionInfoVersion={#FileVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows App SDK 1.7 needs Windows 10 1809 or later.
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename={#OutputName}
SetupIconFile=..\src\WinUI3\Assets\AppIcon.ico
; The app icon (src\WinUI3\Assets\AppIcon.png) at 100%, 150% and 200% scale.
WizardSmallImageFile=wizard-small-58.png,wizard-small-87.png,wizard-small-116.png
WizardSmallImageFileDynamicDark=wizard-small-58.png,wizard-small-87.png,wizard-small-116.png
UninstallDisplayIcon={app}\{#Launcher}
UninstallDisplayName={#AppName}
Compression=lzma2/ultra64
SolidCompression=yes
LZMAUseSeparateProcess=yes
WizardStyle=modern dynamic
CloseApplications=yes
RestartApplications=no
ShowLanguageDialog=auto

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zh"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[CustomMessages]
en.ProtectedFolder=Integrated Mod Manager keeps its settings, cache and backups in its own folder, so it can't be installed under Program Files or Windows. Choose a folder you can write to, such as the suggested one.
zh.ProtectedFolder=Integrated Mod Manager 把设置、缓存和备份都存在自己的文件夹里，所以不能装在 Program Files 或 Windows 目录下。请选择一个可以写入的文件夹，比如默认建议的位置。
ru.ProtectedFolder=Integrated Mod Manager хранит настройки, кэш и резервные копии в своей папке, поэтому его нельзя установить в Program Files или Windows. Выберите папку, доступную для записи, например предложенную.
en.NeedsDotNet=Integrated Mod Manager needs the .NET 8 Runtime (x64), which wasn't found on this PC. Open its download page now?
zh.NeedsDotNet=Integrated Mod Manager 需要 .NET 8 运行时（x64），这台电脑上没有找到。现在打开它的下载页面吗？
ru.NeedsDotNet=Для Integrated Mod Manager нужна среда выполнения .NET 8 (x64), но на этом компьютере она не найдена. Открыть страницу загрузки?

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; A fresh install replaces every program file, so an in-app update cut off before it finished has nothing left to
; put back: its marker goes, or the launcher would undo this install on the next start (pre-release review).
Type: files; Name: "{app}\.update-in-progress"
Type: files; Name: "{app}\.update-ready-*"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#Launcher}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#Launcher}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#Launcher}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
const
  ManagedFiles = '.managed-files.txt';
  DotNetDownload = 'https://dotnet.microsoft.com/download/dotnet/8.0';

var
  PreviousManagedFiles: TArrayOfString;

// One line of a file list in the form both lists are compared in: a list written with "/" (as some test packages
// were) names the same files as one written with "\", as the in-app updater also reads it.
function NormalizedManagedLine(Line: String): String;
begin
  Result := Trim(Line);
  StringChangeEx(Result, '/', '\', True);
end;

// A program file the package lists, relative to the install folder; anything else is never touched.
function ManagedPath(Line: String; var Path: String): Boolean;
var
  Relative: String;
begin
  Relative := NormalizedManagedLine(Line);
  Result := (Relative <> '') and (Pos('..', Relative) = 0) and (Pos(':', Relative) = 0) and (Copy(Relative, 1, 1) <> '\');
  if Result then Path := ExpandConstant('{app}\') + Relative;
end;

function ReadManagedFiles(var Lines: TArrayOfString): Boolean;
begin
  Result := LoadStringsFromFile(ExpandConstant('{app}\') + ManagedFiles, Lines);
end;

// Both sides are normalized the same way, so an old "/" list never marks a file the new version still has (and
// that ManagedPath would then delete) as obsolete.
function ListContains(const Lines: TArrayOfString; Value: String): Boolean;
var
  Index: Integer;
  Wanted: String;
begin
  Result := False;
  Wanted := NormalizedManagedLine(Value);
  for Index := 0 to GetArrayLength(Lines) - 1 do
    if CompareText(NormalizedManagedLine(Lines[Index]), Wanted) = 0 then
    begin
      Result := True;
      Exit;
    end;
end;

function IsUnder(Folder, Root: String): Boolean;
begin
  Result := Pos(AddBackslash(Lowercase(Root)), AddBackslash(Lowercase(Folder))) = 1;
end;

function DotNetRuntimeInstalled: Boolean;
var
  Found: TFindRec;
  Location: String;
begin
  if not RegQueryStringValue(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Location) then
    Location := ExpandConstant('{commonpf64}\dotnet');
  Result := FindFirst(AddBackslash(Location) + 'shared\Microsoft.NETCore.App\8.*', Found);
  if Result then FindClose(Found);
end;

// Removes folders under Folder that are empty, deepest first; folders with the user's data stay.
procedure RemoveEmptyFolders(Folder: String);
var
  Found: TFindRec;
begin
  if FindFirst(AddBackslash(Folder) + '*', Found) then
  try
    repeat
      if ((Found.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0) and (Found.Name <> '.') and (Found.Name <> '..') then
        RemoveEmptyFolders(AddBackslash(Folder) + Found.Name);
    until not FindNext(Found);
  finally
    FindClose(Found);
  end;
  RemoveDir(Folder);
end;

function IsProtectedFolder(Folder: String): Boolean;
begin
  Result := IsUnder(Folder, ExpandConstant('{commonpf64}')) or IsUnder(Folder, ExpandConstant('{commonpf32}')) or IsUnder(Folder, ExpandConstant('{win}'));
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = wpSelectDir) and IsProtectedFolder(WizardDirValue) then
  begin
    MsgBox(CustomMessage('ProtectedFolder'), mbError, MB_OK);
    Result := False;
  end;
end;

// Also for silent installs, which skip the folder page: /DIR= cannot point at a protected folder either.
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if IsProtectedFolder(WizardDirValue) then Result := CustomMessage('ProtectedFolder');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Current: TArrayOfString;
  Index, ResultCode: Integer;
  Path: String;
begin
  if CurStep = ssInstall then
  begin
    // An earlier version in the same folder (installed or unzipped): remember which program files it had.
    if not ReadManagedFiles(PreviousManagedFiles) then SetArrayLength(PreviousManagedFiles, 0);
  end
  else if CurStep = ssPostInstall then
  begin
    // Program files the new version no longer has are removed, as the in-app updater does.
    if ReadManagedFiles(Current) then
      for Index := 0 to GetArrayLength(PreviousManagedFiles) - 1 do
        if (not ListContains(Current, PreviousManagedFiles[Index])) and ManagedPath(PreviousManagedFiles[Index], Path) then
          DeleteFile(Path);
    if (not WizardSilent) and (not DotNetRuntimeInstalled) then
      if MsgBox(CustomMessage('NeedsDotNet'), mbConfirmation, MB_YESNO) = IDYES then
        ShellExec('open', DotNetDownload, '', '', SW_SHOWNORMAL, ewNoWait, ResultCode);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Lines: TArrayOfString;
  Index: Integer;
  Path: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    // Files that in-app updates added after installation are program files too.
    if ReadManagedFiles(Lines) then
      for Index := 0 to GetArrayLength(Lines) - 1 do
        if ManagedPath(Lines[Index], Path) then DeleteFile(Path);
  end
  else if CurUninstallStep = usPostUninstall then
    RemoveEmptyFolders(ExpandConstant('{app}'));
end;
