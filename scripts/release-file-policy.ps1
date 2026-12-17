# Shared by package-release.ps1, test-all.ps1 and build_winui.bat (the managed-file manifest): paths, relative to a
# release root, that belong to the user's runtime state and must never be packaged, staged or listed as the app's own.
# LocalUpdateAgent.IsPreserved keeps the same files on an update (external review P2-36).
function Test-IsUserStatePath {
    param([Parameter(Mandatory)] [string]$RelativePath)

    $normalized = $RelativePath.Replace('/', '\')
    $fileName = [IO.Path]::GetFileName($normalized)
    if ($fileName.EndsWith('.pdb', [StringComparison]::OrdinalIgnoreCase) -or
        $fileName.EndsWith('.log', [StringComparison]::OrdinalIgnoreCase) -or
        $fileName.EndsWith('.download', [StringComparison]::OrdinalIgnoreCase)) {
        return $true
    }

    # What the app writes beside its settings: a damaged file kept aside, and a write or a restore in progress.
    foreach ($stateName in @('config.ini.', 'beta-shell.json.', 'copy-review-pending.json.')) {
        if ($fileName.StartsWith($stateName, [StringComparison]::OrdinalIgnoreCase)) {
            $suffix = $fileName.Substring($stateName.Length)
            foreach ($kind in @('unreadable-', 'tmp-', 'restore-')) {
                if ($suffix.StartsWith($kind, [StringComparison]::OrdinalIgnoreCase)) {
                    return $true
                }
            }
        }
    }

    $preservedFiles = @(
        'config.ini',
        'beta-shell.json',
        'copy-review-pending.json',
        'WinUI3\copy-review-pending.json',
        'startup.log',
        'update-success.log',
        'update-rollback.log',
        'WinUI3\config.ini',
        'WinUI3\beta-shell.json',
        'WinUI3\startup.log'
    )
    if ($preservedFiles -contains $normalized) {
        return $true
    }

    $preservedPrefixes = @(
        'backups\',
        'cache\',
        'diagnostics\',
        'WinUI3\backups\',
        'WinUI3\cache\',
        'WinUI3\diagnostics\',
        'WinUI3\snapshots\'
    )
    return $preservedPrefixes.Where({ $normalized.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0
}
