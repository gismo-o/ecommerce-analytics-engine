param(
    [string]$Run = "20261104T201044079Z"
)
$ErrorActionPreference = "Stop"
if ($Run -notmatch '^\d{8}T\d{9}Z$') { throw "Invalid run directory name." }
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    $branch = git branch --show-current
    if ($LASTEXITCODE -ne 0 -or $branch -ne "feat/top-products-per-category") {
        throw "Use branch feat/top-products-per-category."
    }
    $logs = "docs/verification/top-products-per-category/$Run"
    $summary = Get-Content -LiteralPath "$logs/summary.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($summary.Issue -ne 43 -or $summary.RunSucceeded -ne $true -or
        $summary.ChecksRequested -ne $true -or $summary.ChecksPassed -ne $true -or
        $summary.QueryExitCode -ne 0 -or $summary.ChecksExitCode -ne 0 -or
        $summary.ChecksDatabase -ne "ecommerce_analytics_tests") {
        throw "Expected a successful query and five checks against the test database."
    }
    $expected = @("TOPN_01", "TOPN_02", "TOPN_03", "TOPN_04", "TOPN_05")
    $actual = @($summary.PassedScenarios | Sort-Object -Unique)
    if (@(Compare-Object -ReferenceObject $expected -DifferenceObject $actual).Count -ne 0) {
        throw "The summary must contain all five scenarios."
    }
    $console = Get-Content -LiteralPath "$logs/checks-console.txt" -Raw -Encoding UTF8
    foreach ($scenario in $expected) {
        if ($console -notmatch ("PASS:\s*" + $scenario + "\b")) {
            throw "Missing scenario in the saved console log: $scenario"
        }
    }
    $sources = [ordered]@{
        QuerySqlSha256 = "database/queries/top_products_per_category.sql"
        ChecksSqlSha256 = "database/tests/0004_top_products_per_category_checks.sql"
        RunnerSha256 = "scripts/run-top-products-per-category.ps1"
    }
    foreach ($key in $sources.Keys) {
        $hash = (Get-FileHash -LiteralPath $sources[$key] -Algorithm SHA256).Hash
        if ($hash -ne [string]$summary.$key) { throw "Source changed after verification: $($sources[$key])" }
    }
    $paths = @($sources.Values) + @(
        "docs/verification/top-products-per-category/README.md",
        "scripts/prepare-top-products-per-category-commit.ps1",
        $logs
    )
    git add -- $paths
    if ($LASTEXITCODE -ne 0) { throw "Could not stage the selected files." }
    # Raw console logs are retained verbatim, including native output whitespace.
    git diff --cached --check -- . ':(exclude)docs/verification/top-products-per-category/**/*.txt'
    if ($LASTEXITCODE -ne 0) { throw "Review staged whitespace errors." }
    $staged = @(git diff --cached --name-only)
    if ($LASTEXITCODE -ne 0) { throw "Could not inspect staged files." }
    foreach ($path in $staged) {
        $allowed = $false
        foreach ($selected in $paths) {
            if ($path -eq $selected -or $path.StartsWith($selected + "/", [StringComparison]::Ordinal)) {
                $allowed = $true
                break
            }
        }
        if (-not $allowed) { throw "An unrelated file is already staged; review it before committing: $path" }
    }
    git --no-pager diff --cached --stat
    if ($LASTEXITCODE -ne 0) { throw "Could not display staged changes." }
    git status --short
    if ($LASTEXITCODE -ne 0) { throw "Could not read repository status." }
    Write-Host "PASS: Source hashes and saved checks verified; selected files staged."
}
finally { Pop-Location }
