$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$recordPath = "docs/verification/project-guide-and-demo/review.json"
$paths = @(
    "README.md",
    "docs/getting-started.md", "docs/demo.md", "docs/requirements.md",
    "docs/architecture/overview.md", "docs/roadmap/v1-completion-plan.md",
    "docs/demo/screenshots/README.md",
    "docs/demo/screenshots/overview.png", "docs/demo/screenshots/overview-detail.png",
    "docs/demo/screenshots/products.png", "docs/demo/screenshots/customers.png",
    "docs/demo/screenshots/cohorts.png",
    "src/ECommerceAnalytics.Dashboard/Components/Pages/Cohorts.razor.css",
    "scripts/set-local-dev-connection.ps1", "scripts/prepare-project-guide-commit.ps1",
    $recordPath
)

Push-Location $root
try {
    $branch = (& git branch --show-current).Trim()
    if ($LASTEXITCODE -ne 0 -or $branch -ne "docs/project-guide-and-demo") {
        throw "Use the docs/project-guide-and-demo branch."
    }
    $head = (& git rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or $head -ne "9f22a5bb42e87b09c671cc22b4fdceeec9f462d5") {
        throw "Expected the reviewed main baseline at HEAD."
    }
    $staged = @(& git diff --cached --name-only)
    if ($LASTEXITCODE -ne 0) { throw "Cannot inspect staged files." }
    $modified = @(& git diff --name-only)
    if ($LASTEXITCODE -ne 0) { throw "Cannot inspect modified files." }
    foreach ($file in ($staged + $modified)) {
        if ($file -notin $paths) { throw "Unrelated tracked change: $file" }
    }
    foreach ($file in $paths) {
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing package file: $file" }
    }
    $record = Get-Content -LiteralPath $recordPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($record.Issue -ne 49 -or $record.SourceBaseline -ne $head -or
        $record.ScreenshotPagesObserved -ne 4 -or $record.CommitStatus -ne "pending") {
        throw "Unexpected documentation review record."
    }
    $hashProperties = @($record.PackageSha256.PSObject.Properties)
    if ($hashProperties.Count -ne ($paths.Count - 1)) { throw "Unexpected package hash inventory." }
    foreach ($file in $paths) {
        if ($file -eq $recordPath) { continue }
        $property = $record.PackageSha256.PSObject.Properties[$file]
        if ($null -eq $property -or
            (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne [string]$property.Value) {
            throw "Package file changed or hash is missing: $file"
        }
    }
    foreach ($name in @("overview", "overview-detail", "products", "customers", "cohorts")) {
        $path = "docs/demo/screenshots/$name.png"
        $bytes = [IO.File]::ReadAllBytes((Join-Path $root $path))
        if ($bytes.Length -lt 24 -or
            [BitConverter]::ToString($bytes[0..7]) -ne "89-50-4E-47-0D-0A-1A-0A") {
            throw "Invalid PNG: $path"
        }
    }
    $css = Get-Content -LiteralPath "src/ECommerceAnalytics.Dashboard/Components/Pages/Cohorts.razor.css" -Raw -Encoding UTF8
    if ([regex]::Matches($css, '@media \(max-width: 650px\)').Count -ne 1 -or
        $css.IndexOf(".mobile-cohorts") -gt $css.IndexOf("@media") -or
        $css -notmatch '\.mobile-cohorts\s*\{\s*display:\s*none;' -or
        $css -notmatch '\.mobile-cohorts\s*\{\s*display:\s*grid;') {
        throw "Unexpected cohort breakpoint CSS."
    }
    git add -- $paths
    if ($LASTEXITCODE -ne 0) { throw "Selected files could not be staged." }
    foreach ($name in @("overview", "overview-detail", "products", "customers", "cohorts")) {
        git ls-files --error-unmatch -- "docs/demo/screenshots/$name.png" | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Screenshot missing from index: $name" }
    }
    git diff --cached --check
    if ($LASTEXITCODE -ne 0) { throw "Review staged whitespace errors." }
    git --no-pager diff --cached --stat
    if ($LASTEXITCODE -ne 0) { throw "Cannot display staged summary." }
    Write-Host "PASS: Documentation hashes, five original PNGs and cohort CSS verified; only issue #49 files staged."
    Write-Host "No build, test or database write was performed by this staging helper."
}
finally { Pop-Location }
