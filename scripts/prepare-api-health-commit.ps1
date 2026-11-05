param([string]$Run = "")
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$resultsRoot = "docs/verification/api-health"
Push-Location $root
try {
    $branch = git branch --show-current
    if ($LASTEXITCODE -ne 0 -or $branch -ne "feat/api-health-readiness") {
        throw "Use branch feat/api-health-readiness."
    }
    if ([string]::IsNullOrWhiteSpace($Run)) {
        $latest = Get-ChildItem -LiteralPath $resultsRoot -Directory |
            Where-Object { $_.Name -match '^\d{8}T\d{9}Z$' } |
            Sort-Object Name -Descending | Select-Object -First 1
        if ($null -eq $latest) { throw "No health test run found. Run scripts/test-api-health.ps1 and share its result." }
        $Run = $latest.Name
    }
    if ($Run -notmatch '^\d{8}T\d{9}Z$') { throw "Invalid run directory name." }
    $logs = "$resultsRoot/$Run"
    $summary = Get-Content -LiteralPath "$logs/summary.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($summary.Issue -ne 47 -or $summary.RunSucceeded -ne $true -or
        $summary.BuildExitCode -ne 0 -or $summary.TestExitCode -ne 0 -or
        $summary.TestCounts.Total -ne 7 -or $summary.TestCounts.Passed -ne 7 -or
        $summary.TestCounts.Failed -ne 0 -or $summary.TestCounts.Skipped -ne 0) {
        throw "Latest health run is not successful. Share its summary/test console before committing."
    }
    foreach ($name in @("build-console.txt", "test-console.txt", "health.trx")) {
        if (-not (Test-Path -LiteralPath "$logs/$name" -PathType Leaf)) { throw "Missing run artifact: $name" }
    }
    [xml]$trx = Get-Content -LiteralPath "$logs/health.trx" -Raw -Encoding UTF8
    $manager = [System.Xml.XmlNamespaceManager]::new($trx.NameTable)
    $manager.AddNamespace("t", $trx.DocumentElement.NamespaceURI)
    $counter = $trx.SelectSingleNode("//t:ResultSummary/t:Counters", $manager)
    $results = @($trx.SelectNodes("//t:Results/t:UnitTestResult", $manager))
    if ($null -eq $counter -or [int]$counter.total -ne 7 -or [int]$counter.passed -ne 7 -or
        [int]$counter.failed -ne 0 -or [int]$counter.notExecuted -ne 0 -or $results.Count -ne 7) {
        throw "Expected seven passed results in the original TRX."
    }
    foreach ($result in $results) {
        if ($result.outcome -ne "Passed" -or $result.testName -notlike '*HealthEndpointTests*') {
            throw "Unexpected test result in the health TRX."
        }
    }
    $sourceFiles = @(
        "src/ECommerceAnalytics.Api/Program.cs",
        "src/ECommerceAnalytics.Api/Health/HealthEndpoints.cs",
        "src/ECommerceAnalytics.Api/Health/PostgreSqlReadinessCheck.cs",
        "tests/ECommerceAnalytics.IntegrationTests/Health/HealthEndpointTests.cs",
        "scripts/apply-api-health.ps1",
        "scripts/test-api-health.ps1"
    )
    foreach ($file in $sourceFiles) {
        $expected = [string]$summary.SourceSha256.PSObject.Properties[$file].Value
        $actual = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
        if ([string]::IsNullOrWhiteSpace($expected) -or $actual -ne $expected) {
            throw "Source changed after the test run: $file"
        }
    }
    $reportLines = @(
        "# API Health Verification Result",
        "",
        "Issue #47. Milestone: M13 - Operational Readiness (#14).",
        "",
        "- Run (UTC): $Run",
        "- Recorded at UTC: $($summary.RecordedAtUtc)",
        "- Source base: $($summary.SourceCommit)",
        "- Release build exit: 0",
        "- Test exit: 0",
        "- Total/passed/failed/skipped: 7/7/0/0",
        "- Six source hashes match the saved run.",
        "",
        "Original evidence:",
        "",
        "- [Summary]($Run/summary.json)",
        "- [TRX]($Run/health.trx)",
        "- [Build console]($Run/build-console.txt)",
        "- [Test console]($Run/test-console.txt)",
        "",
        "Passed cases:",
        ""
    )
    foreach ($result in $results) { $reportLines += "- $($result.testName)" }
    $reportLines += @("", "These are targeted functional checks, not load or production deployment tests.")
    [IO.File]::WriteAllText((Join-Path $root "$resultsRoot/latest-run.md"),
        ($reportLines -join "`n") + "`n", [Text.UTF8Encoding]::new($false))
    $paths = @($sourceFiles) + @(
        "scripts/prepare-api-health-commit.ps1",
        "docs/operations/api-health.md",
        "$resultsRoot/README.md",
        "$resultsRoot/latest-run.md",
        $logs
    )
    $staged = @(git diff --cached --name-only)
    if ($LASTEXITCODE -ne 0) { throw "Cannot inspect staged paths." }
    foreach ($file in $staged) {
        $allowed = $false
        foreach ($selected in $paths) {
            if ($file -eq $selected -or $file.StartsWith($selected + "/", [StringComparison]::Ordinal)) { $allowed = $true; break }
        }
        if (-not $allowed) { throw "Review an unrelated staged path first: $file" }
    }
    git add -- $paths
    if ($LASTEXITCODE -ne 0) { throw "Could not stage selected health files." }
    # The verified TRX is deliberate evidence; the repository normally ignores *.trx.
    git add -f -- "$logs/health.trx"
    if ($LASTEXITCODE -ne 0) { throw "Could not stage the verified health TRX." }
    git ls-files --error-unmatch -- "$logs/health.trx" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "The verified TRX must be present in the Git index." }
    git diff --cached --check -- . ':(exclude)docs/verification/api-health/**/*.txt' ':(exclude)docs/verification/api-health/**/*.trx'
    if ($LASTEXITCODE -ne 0) { throw "Review staged whitespace errors." }
    git --no-pager diff --cached --stat
    if ($LASTEXITCODE -ne 0) { throw "Cannot display staged changes." }
    git status --short
    if ($LASTEXITCODE -ne 0) { throw "Cannot read repository status." }
    Write-Host "Verified run: $Run"
    Write-Host "PASS: 7 passed TRX cases and 6 source hashes verified; issue #47 files staged."
}
finally { Pop-Location }
