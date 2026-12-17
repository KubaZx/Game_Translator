# Explicit manifest shared by CI and tools/package.ps1. Do not copy entire tools/
# or eval/ trees: local runs there may contain game text, recordings or reports.
param([Parameter(Mandatory)][string]$Destination)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dest = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if ($dest -eq $root) { throw 'Choose a separate output directory for the portable documents.' }

# Map portable path to source path. Keep directory structure for Markdown links.
$files = @{}
foreach ($relative in @(
    'README.md', 'THIRD-PARTY-NOTICES.md', 'CHANGELOG.md', 'LICENSE', 'eval/README.md',
    'docs/API_PROVIDERS.md', 'docs/ARCHITECTURE.md', 'docs/BENCHMARKS.md',
    'docs/MANUAL_TESTING.md', 'docs/PRIVACY.md', 'docs/PRODUCT_VISION.md',
    'docs/QUALITY_CHECK.md', 'docs/ROADMAP.md', 'docs/SECURITY.md',
    'docs/TECHNOLOGY_DECISIONS.md', 'docs/TESTING.md', 'docs/USER_GUIDE.md'
)) { $files[$relative] = $relative }

foreach ($tool in 'CorpusEval', 'CorpusTool', 'LiveDiag', 'MotionLab', 'OverlayPreview', 'ProviderEval', 'SceneReplay', 'UiPreview') {
    $relative = "tools/GameTranslatorOverlay.$tool/README.md"
    $files[$relative] = $relative
}
foreach ($license in 'MIT.txt', 'Apache-2.0.txt', 'SQLite-PublicDomain.txt', 'Packages.txt',
    'DotNet-Runtime-LICENSE.txt', 'DotNet-Runtime-THIRD-PARTY-NOTICES.txt') {
    $files["licenses/$license"] = "src/GameTranslatorOverlay.App/ThirdPartyLicenses/$license"
}
$files['licenses/LexendDeca-OFL.txt'] = 'src/GameTranslatorOverlay.App/Fonts/OFL.txt'
$files['licenses/ZillaSlab-OFL.txt'] = 'src/GameTranslatorOverlay.App/Fonts/ZillaSlab-OFL.txt'

# Old portable builds exposed these three files at the root. Rebase local links
# in those copies only; the originals in docs/ must stay byte-for-byte identical.
$aliases = 'USER_GUIDE.md', 'PRIVACY.md', 'SECURITY.md'
foreach ($name in $aliases) { $files[$name] = "docs/$name" }

$anchors = @{}
$paths = @()
foreach ($relative in $files.Keys) {
    $source = Join-Path $root $files[$relative]
    $target = [IO.Path]::GetFullPath((Join-Path $dest $relative))
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    if ($relative -in $aliases) {
        $body = [IO.File]::ReadAllText($source)
        $body = $body -replace '\]\((?!#|[a-z][a-z0-9+.-]*:)', '](docs/'
        [IO.File]::WriteAllText($target, $body)
    } else {
        Copy-Item -LiteralPath $source -Destination $target -Force
    }
    if ((Get-Item -LiteralPath $target).Length -eq 0) { throw "Empty package file: $relative" }
    $paths += $target
    if ($target.EndsWith('.md')) {
        $anchors[$target] = foreach ($line in [IO.File]::ReadLines($target)) {
            if ($line -match '^#{1,6}\s+(.+)$') {
                $matches[1].Trim().ToLowerInvariant() -replace '[^\p{L}\p{N}_ -]', '' -replace ' ', '-'
            }
        }
    }
}

# Check the actual copies and their relative links (including the root aliases).
# A stale file in the output directory must never make an omitted document pass.
$linkCount = 0
foreach ($file in $anchors.Keys) {
    foreach ($link in [regex]::Matches([IO.File]::ReadAllText($file), '\]\(([^)\s]+)\)')) {
        $url = $link.Groups[1].Value
        if ($url -match '^[a-z][a-z0-9+.-]*:') { continue }
        $path, $fragment = $url -split '#', 2
        $target = $file
        if ($path) {
            $target = [IO.Path]::GetFullPath((Join-Path ([IO.Path]::GetDirectoryName($file)) $path))
        }
        if ($target -cnotin $paths -or ($fragment -and $fragment -cnotin $anchors[$target])) {
            throw "Broken portable link in $file -> $url"
        }
        $linkCount++
    }
}
Write-Host "Portable documents and licenses: $($files.Count) files, $linkCount local links verified."
