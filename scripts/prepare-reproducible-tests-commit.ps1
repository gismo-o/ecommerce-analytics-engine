[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d{8}T\d{9}Z$')]
    [string]$RunId
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$encoding = [Text.UTF8Encoding]::new($false)
$logs = Join-Path $root "artifacts/verification/$RunId"
$requiredSteps = @(
    "dotnet-info", "compose-version", "restore", "build", "provision",
    "migrations-apply", "migrations-check", "seed", "fixture-before",
    "sql-core", "sql-reference", "sql-topn", "summary-refresh",
    "summary-verify", "unit-test", "integration-test", "fixture-after"
)
$paths = @(
    "global.json", ".github/workflows/ci.yml",
    "database/setup/0001_create_test_database.sql",
    "database/setup/0002_verify_test_fixture.sql",
    "database/setup/0003_verify_test_summary.sql",
    "tests/ECommerceAnalytics.IntegrationTests/AssemblyInfo.cs",
    "scripts/verify-project.ps1", "scripts/prepare-reproducible-tests-commit.ps1",
    "docs/operations/test-and-ci.md", "docs/verification/ci/README.md",
    "docs/verification/ci/local-verification.json"
)

Push-Location $root
try {
    $branch = (& git branch --show-current).Trim()
    if ($LASTEXITCODE -ne 0 -or $branch -ne "ci/reproducible-tests") {
        throw "Use the ci/reproducible-tests branch."
    }
    $head = (& git rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw "Cannot read HEAD." }
    $summaryPath = Join-Path $logs "summary.json"
    $summary = Get-Content -LiteralPath $summaryPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($summary.Issue -ne 48 -or $summary.Mode -ne "full" -or
        $summary.RunSucceeded -ne $true -or $summary.SourceCommit -ne $head -or
        $summary.Database -ne "ecommerce_analytics_tests") {
        throw "Expected a successful full run against the test DB from the current HEAD."
    }
    foreach ($name in $requiredSteps) {
        $entries = @($summary.Steps | Where-Object { $_.Name -eq $name })
        if ($entries.Count -ne 1 -or $null -eq $entries[0].ExitCode -or $entries[0].ExitCode -ne 0) {
            throw "Missing/failed recorded step: $name"
        }
    }
    if (@($summary.Steps).Count -ne $requiredSteps.Count) { throw "Unexpected step inventory." }
    foreach ($property in $summary.SourceSha256.PSObject.Properties) {
        $path = Join-Path $root $property.Name
        if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne [string]$property.Value) {
            throw "Source changed since verification: $($property.Name)"
        }
    }
    foreach ($required in @(
        "global.json", ".github/workflows/ci.yml", "scripts/verify-project.ps1",
        "tests/ECommerceAnalytics.IntegrationTests/AssemblyInfo.cs",
        "database/setup/0001_create_test_database.sql",
        "database/setup/0002_verify_test_fixture.sql",
        "database/setup/0003_verify_test_summary.sql"
    )) {
        if ($null -eq $summary.SourceSha256.PSObject.Properties[$required]) {
            throw "Missing recorded source hash: $required"
        }
    }

    $counts = [ordered]@{}
    $evidenceHashes = [ordered]@{}
    foreach ($suite in @("unit", "integration")) {
        $relative = "$suite/$suite.trx"
        $trxPath = Join-Path $logs $relative
        [xml]$trx = Get-Content -LiteralPath $trxPath -Raw -Encoding UTF8
        $manager = [Xml.XmlNamespaceManager]::new($trx.NameTable)
        $manager.AddNamespace("t", $trx.DocumentElement.NamespaceURI)
        $counter = $trx.SelectSingleNode("//t:ResultSummary/t:Counters", $manager)
        if ($null -eq $counter) { throw "Missing $suite TRX counters." }
        $actual = [ordered]@{
            Total = [int]$counter.total; Passed = [int]$counter.passed
            Failed = [int]$counter.failed; Skipped = [int]$counter.notExecuted
        }
        $results = @($trx.SelectNodes("//t:UnitTestResult", $manager))
        if ($actual.Total -le 0 -or $actual.Total -ne $actual.Passed -or
            $actual.Failed -ne 0 -or $actual.Skipped -ne 0 -or
            $results.Count -ne $actual.Total -or
            @($results | Where-Object { $_.outcome -ne "Passed" }).Count -ne 0) {
            throw "$suite TRX must contain only passing results."
        }
        foreach ($field in @("Total", "Passed", "Failed", "Skipped")) {
            if ($actual[$field] -ne $summary.TestCounts.$suite.$field) {
                throw "$suite TRX and summary disagree: $field"
            }
        }
        $counts[$suite] = $actual
        $evidenceHashes[$relative] = (Get-FileHash -LiteralPath $trxPath -Algorithm SHA256).Hash
    }

    $inventories = [ordered]@{}
    foreach ($phase in @("fixture-before", "fixture-after")) {
        $jsonLines = @(Get-Content -LiteralPath (Join-Path $logs "$phase-console.txt") -Encoding UTF8 |
            Where-Object { $_.TrimStart().StartsWith("{") })
        if ($jsonLines.Count -ne 1) { throw "Expected one $phase inventory JSON row." }
        $inventory = $jsonLines[0] | ConvertFrom-Json
        if ($inventory.database -ne "ecommerce_analytics_tests" -or $inventory.customers -ne 4 -or
            $inventory.categories -ne 2 -or $inventory.products -ne 4 -or $inventory.orders -ne 7 -or
            $inventory.orderItems -ne 11 -or $inventory.completedOrders -ne 5 -or
            $inventory.quantitySold -ne 14 -or $inventory.revenue -ne 650) {
            throw "Unexpected $phase inventory."
        }
        $inventories[$phase] = $inventory
    }
    $topNLog = Get-Content -LiteralPath (Join-Path $logs "sql-topn-console.txt") -Raw -Encoding UTF8
    foreach ($number in 1..5) {
        if ($topNLog -notmatch ("PASS: TOPN_0" + $number)) { throw "Missing Top-N PASS marker: $number" }
    }
    foreach ($name in @("summary.json", "dotnet-info-console.txt", "compose-version-console.txt",
        "sql-core-console.txt", "sql-reference-console.txt", "sql-topn-console.txt",
        "fixture-before-console.txt", "fixture-after-console.txt", "summary-verify-console.txt")) {
        $evidenceHashes[$name] = (Get-FileHash -LiteralPath (Join-Path $logs $name) -Algorithm SHA256).Hash
    }

    # Keep existing staged changes outside this task out of the commit.
    $staged = @(& git diff --cached --name-only)
    if ($LASTEXITCODE -ne 0) { throw "Cannot inspect the index." }
    foreach ($file in $staged) {
        if ($file -notin $paths) { throw "Unrelated file is already staged: $file" }
    }
    $record = [ordered]@{
        Issue = 48; Milestone = "M13 - Operational Readiness"
        RunId = $RunId; RunRecordedAtUtc = $summary.RecordedAtUtc
        VerifiedAtUtc = [DateTime]::UtcNow.ToString("o")
        SourceCommitBeforePipelineCommit = $head
        Mode = "full"; RunSucceeded = $true
        Database = "ecommerce_analytics_tests"
        TestCounts = $counts; Inventories = $inventories
        Steps = $summary.Steps
        SourceSha256 = $summary.SourceSha256
        LocalEvidenceSha256 = $evidenceHashes
        LocalEvidenceDirectory = "artifacts/verification/$RunId"
        GitHubWorkflowStatus = "pending - verify the real workflow run after push"
    } | ConvertTo-Json -Depth 12
    $recordPath = Join-Path $root "docs/verification/ci/local-verification.json"
    [IO.File]::WriteAllText($recordPath, $record.TrimEnd() + "`n", $encoding)
    foreach ($file in $paths) {
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing commit file: $file" }
    }
    git add -- $paths
    if ($LASTEXITCODE -ne 0) { throw "Could not stage selected files." }
    git diff --cached --check
    if ($LASTEXITCODE -ne 0) { throw "Review staged whitespace errors." }
    git --no-pager diff --cached --stat
    if ($LASTEXITCODE -ne 0) { throw "Cannot display the staged summary." }
    Write-Host "PASS: 17 zero-exit steps, source hashes, TRX and fixture inventories verified; issue #48 files staged."
    Write-Host "Unit: $($counts.unit.Passed); integration: $($counts.integration.Passed). GitHub CI remains pending."
}
finally { Pop-Location }
