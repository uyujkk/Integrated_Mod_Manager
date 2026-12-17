[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Installer,
    [string]$WorkDirectory = 'artifacts\installer-check'
)

# Installs, upgrades and uninstalls the per-user installer silently in a scratch folder and checks:
# - a fresh install has the launcher, the file list and an uninstall entry;
# - a protected folder (Program Files) is refused;
# - installing again removes program files the new version no longer lists, also over a file list written with "/";
# - uninstalling removes program files, including ones added later by in-app updates, and keeps the user's data.
# The app is never started. The install leaves no trace once the last step passes.

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$work = [IO.Path]::GetFullPath((Join-Path $root $WorkDirectory))
if (!$work.StartsWith($root.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'WorkDirectory must be inside the repository.' }
$setup = (Resolve-Path -LiteralPath $Installer).Path
if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
New-Item -ItemType Directory -Path $work | Out-Null
$app = Join-Path $work 'Integrated Mod Manager'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{F4D32B77-A1A5-4D9C-A51E-D5E2C3A60C5C}_is1'

function Invoke-Setup([string]$file, [string[]]$arguments, [string]$log) {
    $process = Start-Process -FilePath $file -ArgumentList ($arguments + @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"")) -Wait -PassThru
    return $process.ExitCode
}
function Assert([bool]$condition, [string]$message) { if (!$condition) { throw "Installer check failed: $message" } }
function Test-File([string]$relative) { Test-Path -LiteralPath (Join-Path $app $relative) -PathType Leaf }

if (Test-Path -LiteralPath $uninstallKey) { throw 'Integrated Mod Manager is already installed for this user; uninstall it before running this check.' }

# 1. Fresh install.
$code = Invoke-Setup $setup @("/DIR=`"$app`"", '/CURRENTUSER') (Join-Path $work 'install.log')
Assert ($code -eq 0) "install exited with $code"
foreach ($file in @('IntegratedModManager.exe', 'LocalUpdateAgent.exe', 'WinUI3\ModFolderCopier.WinUI.exe', '.managed-files.txt', 'unins000.exe')) {
    Assert (Test-File $file) "$file is missing after install"
}
Assert (Test-Path -LiteralPath $uninstallKey) 'no uninstall entry'
$managed = @([IO.File]::ReadAllLines((Join-Path $app '.managed-files.txt'), [Text.Encoding]::UTF8))
Assert ($managed.Count -gt 100) 'the file list looks empty'

# 2. Program Files is refused (the app writes to its own folder).
$code = Invoke-Setup $setup @("/DIR=`"$env:ProgramFiles\Integrated Mod Manager check`"", '/CURRENTUSER') (Join-Path $work 'protected.log')
Assert ($code -ne 0) 'an install into Program Files was not refused'
Assert (!(Test-Path -LiteralPath "$env:ProgramFiles\Integrated Mod Manager check")) 'a Program Files folder was created'

# 3. State an in-app update and the user would leave: an extra program file listed in the manifest, a file an
#    older version listed, and user data.
New-Item -ItemType Directory -Path (Join-Path $app 'WinUI3\from-update'), (Join-Path $app 'cache'), (Join-Path $app 'docs\guides') -Force | Out-Null
Set-Content -LiteralPath (Join-Path $app 'WinUI3\from-update\added.dll') -Value 'update'
Set-Content -LiteralPath (Join-Path $app 'docs\guides\old-guide.md') -Value 'old'
Set-Content -LiteralPath (Join-Path $app 'cache\user.db') -Value 'user'
Set-Content -LiteralPath (Join-Path $app 'settings.json') -Value '{}'
[IO.File]::WriteAllLines((Join-Path $app '.managed-files.txt'), [string[]]($managed + 'docs\guides\old-guide.md'), [Text.UTF8Encoding]::new($false))

# 4. Install again over it: the file the new version no longer lists goes, user data stays.
$code = Invoke-Setup $setup @("/DIR=`"$app`"", '/CURRENTUSER') (Join-Path $work 'upgrade.log')
Assert ($code -eq 0) "reinstall exited with $code"
Assert (!(Test-File 'docs\guides\old-guide.md')) 'a file the new version no longer lists was kept'
Assert ((Test-File 'cache\user.db') -and (Test-File 'settings.json')) 'user data was removed by reinstalling'

# 5. Upgrade over a file list written with "/" (as some test packages wrote it): every program file the new
#    version lists stays, and only the file it no longer lists goes.
Set-Content -LiteralPath (Join-Path $app 'docs\guides\old-guide.md') -Value 'old'
$slashManaged = @($managed | ForEach-Object { $_.Replace('\', '/') }) + 'docs/guides/old-guide.md'
[IO.File]::WriteAllLines((Join-Path $app '.managed-files.txt'), [string[]]$slashManaged, [Text.UTF8Encoding]::new($false))
$code = Invoke-Setup $setup @("/DIR=`"$app`"", '/CURRENTUSER') (Join-Path $work 'upgrade-slash.log')
Assert ($code -eq 0) "upgrade over a '/' file list exited with $code"
$missing = @($managed | Where-Object { $_.Trim() -ne '' -and !(Test-File $_.Trim()) })
Assert ($missing.Count -eq 0) ("upgrading over a '/' file list removed program files it still has: " + (($missing | Select-Object -First 5) -join ', '))
Assert (!(Test-File 'docs\guides\old-guide.md')) "a file the new version no longer lists was kept after upgrading over a '/' file list"
Assert ((Test-File 'cache\user.db') -and (Test-File 'settings.json')) "user data was removed by upgrading over a '/' file list"
[IO.File]::WriteAllLines((Join-Path $app '.managed-files.txt'), [string[]]($managed + 'WinUI3/from-update/added.dll'), [Text.UTF8Encoding]::new($false))

# 6. Uninstall: program files go, including the one an update added; user data stays.
$code = Invoke-Setup (Join-Path $app 'unins000.exe') @() (Join-Path $work 'uninstall.log')
Assert ($code -eq 0) "uninstall exited with $code"
for ($wait = 0; $wait -lt 30 -and (Test-File 'unins000.exe'); $wait++) { Start-Sleep -Seconds 1 }
foreach ($file in @('IntegratedModManager.exe', 'WinUI3\ModFolderCopier.WinUI.exe', 'WinUI3\from-update\added.dll', 'unins000.exe', '.managed-files.txt')) {
    Assert (!(Test-File $file)) "$file is still there after uninstall"
}
Assert (!(Test-Path -LiteralPath (Join-Path $app 'WinUI3'))) 'the emptied WinUI3 folder is still there'
Assert ((Test-File 'cache\user.db') -and (Test-File 'settings.json')) 'user data was removed by uninstalling'
Assert (!(Test-Path -LiteralPath $uninstallKey)) 'the uninstall entry is still there'

Remove-Item -LiteralPath $work -Recurse -Force
Write-Host 'Installer check passed: install, protected-folder refusal, reinstall cleanup (also over a "/" file list), uninstall with user data kept.'
