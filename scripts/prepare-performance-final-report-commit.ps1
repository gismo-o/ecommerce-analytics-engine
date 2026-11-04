$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$manifestPath = "docs/performance/evidence-manifest.json"
$documents = @("docs/performance/final-performance-report.md", "docs/roadmap/v1-completion-plan.md")
$paths = @($documents) + @($manifestPath, "scripts/prepare-performance-final-report-commit.ps1")
function Get-CanonicalTextHash([string]$Path) {
    $value = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)
    $value = $value.TrimStart([char]0xFEFF).Replace("`r`n", "`n")
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        return [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($value))).Replace("-", "")
    }
    finally { $sha.Dispose() }
}
Push-Location $root
try {
    $branch = git branch --show-current
    if ($LASTEXITCODE -ne 0 -or $branch -ne "docs/performance-final-report") {
        throw "Use branch docs/performance-final-report."
    }
    $manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($manifest.Issue -ne 46 -or $manifest.SourceCommit -notmatch '^[0-9a-f]{40}$') {
        throw "Unexpected evidence manifest."
    }
    $entries = @($manifest.Entries)
    if ($entries.Count -ne 41) { throw "Expected 41 evidence entries." }
    foreach ($entry in $entries) {
        if ([IO.Path]::IsPathRooted($entry.Path) -or $entry.Path -match '(^|/)\.\.(/|$)') {
            throw "Invalid evidence path."
        }
        $path = Join-Path $root $entry.Path
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing evidence: $($entry.Path)" }
        if ((Get-CanonicalTextHash $path) -ne $entry.NormalizedTextSha256) {
            throw "Evidence changed since the report snapshot: $($entry.Path)"
        }
        $blob = git rev-parse "$($manifest.SourceCommit):$($entry.Path)"
        if ($LASTEXITCODE -ne 0 -or $blob -ne $entry.GitBlobSha) {
            throw "Evidence Git blob differs from the snapshot: $($entry.Path)"
        }
    }
    $linkCount = 0
    $rootPrefix = [IO.Path]::GetFullPath($root).TrimEnd([char[]]"\/") + [IO.Path]::DirectorySeparatorChar
    foreach ($document in $documents) {
        $fullDocument = Join-Path $root $document
        $text = Get-Content -LiteralPath $fullDocument -Raw -Encoding UTF8
        $links = [regex]::Matches($text, '\[[^\]]+\]\(([^)\s]+)\)')
        foreach ($link in $links) {
            $href = $link.Groups[1].Value
            if ($href -match '^https?://' -or $href.StartsWith('#')) { continue }
            $target = $href.Split('#')[0]
            $resolved = [IO.Path]::GetFullPath((Join-Path (Split-Path $fullDocument -Parent) $target))
            if (-not $resolved.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase) -or
                -not (Test-Path -LiteralPath $resolved)) {
                throw "Broken or external local link in ${document}: $href"
            }
            $linkCount++
        }
    }
    $staged = @(git diff --cached --name-only)
    if ($LASTEXITCODE -ne 0) { throw "Cannot inspect staged paths." }
    foreach ($path in $staged) {
        if ($paths -notcontains $path) { throw "Review an unrelated staged path first: $path" }
    }
    git add -- $paths
    if ($LASTEXITCODE -ne 0) { throw "Could not stage report files." }
    git diff --cached --check
    if ($LASTEXITCODE -ne 0) { throw "Review staged whitespace errors." }
    git --no-pager diff --cached --stat
    if ($LASTEXITCODE -ne 0) { throw "Cannot display staged changes." }
    git status --short
    if ($LASTEXITCODE -ne 0) { throw "Cannot read repository status." }
    Write-Host "PASS: 41 evidence hashes/blob references and $linkCount local links verified; issue #46 docs staged."
}
finally { Pop-Location }
