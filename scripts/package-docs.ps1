# Documentation inside a release package. Only what is read offline ships: the start guide at the root,
# LICENSING.md and the current release notes, which What's New opens. The guides, screenshots, older release
# notes and verification records stay on GitHub, and relative links in the shipped files are pointed there.

$PackageDocsBaseUrl = 'https://github.com/uyujkk/Integrated_Mod_Manager/blob/main/'

# Turns relative Markdown links (and images) into GitHub links, resolved from the file's folder in the repository.
function ConvertTo-OnlineDocLinks {
    param([Parameter(Mandatory)] [string]$Markdown, [Parameter(Mandatory)] [string]$RepositoryFolder)
    $base = [Uri]::new($PackageDocsBaseUrl + $RepositoryFolder.Trim('/') + '/')
    return [regex]::Replace($Markdown, '\]\((?<target>(?![a-zA-Z][a-zA-Z0-9+.-]*:|#|/)[^)\s]+)\)', {
        param($match)
        '](' + [Uri]::new($base, $match.Groups['target'].Value).ToString() + ')'
    })
}

function Add-PackageDocumentation {
    param(
        [Parameter(Mandatory)] [string]$Root,
        [Parameter(Mandatory)] [string]$App,
        [Parameter(Mandatory)] [string]$Version,
        [switch]$RequireReleaseNotes
    )
    $utf8 = [Text.UTF8Encoding]::new($false)
    function Copy-Doc([string]$from, [string]$to, [string]$folder) {
        $text = [IO.File]::ReadAllText((Join-Path $Root $from), [Text.Encoding]::UTF8)
        $target = Join-Path $App $to
        New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($target)) -Force | Out-Null
        [IO.File]::WriteAllText($target, (ConvertTo-OnlineDocLinks $text $folder), $utf8)
    }

    $startGuide = 'docs\guides\' + [string]::new([char[]]@(0x5F00, 0x59CB, 0x4F7F, 0x7528)) + '.md'
    Copy-Doc $startGuide ([IO.Path]::GetFileName($startGuide)) 'docs/guides'
    Copy-Doc $startGuide 'README.md' 'docs/guides'
    Copy-Doc 'docs\LICENSING.md' 'LICENSING.md' 'docs'

    $notes = "docs\releases\v$Version.md"
    if (Test-Path -LiteralPath (Join-Path $Root $notes) -PathType Leaf) {
        Copy-Doc $notes $notes 'docs/releases'
    } elseif ($RequireReleaseNotes) {
        throw "Release notes are missing: $notes"
    }
}
