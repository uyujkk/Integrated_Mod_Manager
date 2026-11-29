[CmdletBinding()]
param(
    # The verified release ZIP (scripts\package-stable-release.ps1 or package-prerelease.ps1).
    [Parameter(Mandatory)] [string]$Package,
    [string]$OutputDirectory = 'artifacts\installer',
    # Inno Setup 7's command-line compiler; found in the usual install folders when not given.
    [string]$Iscc = ''
)

# Builds the per-user Windows installer (installer\IntegratedModManager.iss) from the files of a release ZIP,
# so both carry exactly the same program, and writes its SHA-256 beside it. Prints the installer's path.

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$boundary = $root.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
function Resolve-RepositoryPath([string]$relative) {
    $full = [IO.Path]::GetFullPath((Join-Path $root $relative))
    if (!$full.StartsWith($boundary, [StringComparison]::OrdinalIgnoreCase)) { throw "Path must resolve inside the repository: $full" }
    return $full
}

if ([string]::IsNullOrWhiteSpace($Iscc)) {
    $Iscc = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 7\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 7\ISCC.exe')
    ) | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
    if (!$Iscc) { throw 'Inno Setup 7 (ISCC.exe) was not found; install it or pass -Iscc.' }
}

$packagePath = (Resolve-Path -LiteralPath $Package).Path
$output = Resolve-RepositoryPath $OutputDirectory
$staging = Join-Path $output 'staging'
if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
New-Item -ItemType Directory -Path $staging -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($packagePath, $staging)

$info = Get-Content -LiteralPath (Join-Path $staging 'PACKAGE-INFO.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$version = [string]$info.Version
$fileVersion = [string]$info.FileVersion
if ($fileVersion -notmatch '^\d+\.\d+\.\d+\.\d+$' -or [string]::IsNullOrWhiteSpace($version)) { throw 'PACKAGE-INFO.json has no usable version.' }
foreach ($required in @('IntegratedModManager.exe', 'WinUI3\ModFolderCopier.WinUI.exe', '.managed-files.txt')) {
    if (!(Test-Path -LiteralPath (Join-Path $staging $required) -PathType Leaf)) { throw "The package has no $required." }
}

$name = "Integrated_Mod_Manager-Setup-v$version"
& $Iscc /Q "/DAppVersion=$version" "/DFileVersion=$fileVersion" "/DSourceDir=$staging" "/DOutputDir=$output" "/DOutputName=$name" `
    (Join-Path $root 'installer\IntegratedModManager.iss') | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed with exit code $LASTEXITCODE." }
Remove-Item -LiteralPath $staging -Recurse -Force

$installer = Join-Path $output "$name.exe"
if (!(Test-Path -LiteralPath $installer -PathType Leaf)) { throw "The installer was not written: $installer" }
$product = [Diagnostics.FileVersionInfo]::GetVersionInfo($installer)
if ("$($product.FileVersion)".Trim() -ne $fileVersion) { throw "The installer has version $($product.FileVersion), expected $fileVersion." }
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash
[IO.File]::WriteAllText("$installer.sha256", $hash + '  ' + [IO.Path]::GetFileName($installer) + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))
Write-Host ("Installer: {0} ({1:N1} MB)" -f $installer, ((Get-Item -LiteralPath $installer).Length / 1MB))
Write-Host "SHA-256: $hash"
Write-Output $installer
