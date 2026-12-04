[CmdletBinding()]
param(
    # A folder with WinUI3\ModFolderCopier.WinUI.exe; by default the runtime test-all.ps1 staged.
    [string]$Application = 'artifacts\verification\ReleaseSource',
    [string]$Filter = '',
    # Where the TRX result goes; it is also how the script knows that some test ran.
    [string]$ResultsDirectory = 'artifacts\ui-test-results'
)

# Runs the UI automation tests against a built application. They start real windows, press a global
# hotkey and read the screen, so run them on an unlocked desktop and leave the mouse and keyboard alone.
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$app = [IO.Path]::GetFullPath((Join-Path $root $Application))
if (!(Test-Path -LiteralPath (Join-Path $app 'WinUI3\ModFolderCopier.WinUI.exe'))) {
    throw "No built application in $app. Run scripts\test-all.ps1 first."
}
$results = [IO.Path]::GetFullPath((Join-Path $root $ResultsDirectory))
$trx = Join-Path $results 'ui-tests.trx'
if (Test-Path -LiteralPath $trx) { Remove-Item -LiteralPath $trx -Force }
$env:IMM_UI_APP = $app
$arguments = @('test', (Join-Path $root 'tests\UI.Tests\IntegratedModManager.UI.Tests.csproj'), '--configuration', 'Release', '--nologo',
    '--logger', 'console;verbosity=normal', '--logger', 'trx;LogFileName=ui-tests.trx', '--results-directory', $results)
if ($Filter) { $arguments += @('--filter', $Filter) }
& dotnet @arguments
$code = $LASTEXITCODE
if ($code -eq 0) {
    # dotnet test passes when a filter matches nothing; a misspelt or renamed class must not pass that way.
    $total = if (Test-Path -LiteralPath $trx) { [int]([xml](Get-Content -LiteralPath $trx -Raw)).TestRun.ResultSummary.Counters.total } else { 0 }
    if ($total -eq 0) { throw "No UI test ran$(if ($Filter) { " for the filter $Filter" })." }
    Write-Host "UI tests run: $total"
}
exit $code
