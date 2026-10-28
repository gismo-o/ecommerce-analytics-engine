# Issue #42. Twelve worker/options cases and one existing summary HTTP regression.
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path $PSScriptRoot -Parent
$sources = @(
    "tests/ECommerceAnalytics.IntegrationTests/Background/RevenueSummaryRefreshWorkerTests.cs"
    "src/ECommerceAnalytics.Api/Background/RevenueSummaryRefreshWorker.cs"
    "src/ECommerceAnalytics.Api/Background/RevenueSummaryOptionsValidator.cs"
    "src/ECommerceAnalytics.Application/Analytics/Revenue/Summary/RevenueSummaryOptions.cs"
    "src/ECommerceAnalytics.Api/Program.cs"
)
foreach ($path in $sources) {
    if (-not (Test-Path -LiteralPath (Join-Path $repositoryRoot $path) -PathType Leaf)) {
        throw "Missing source: $path"
    }
}
[string]$baseConnection = @($env:ConnectionStrings__AnalyticsTestDb, $env:ConnectionStrings__AnalyticsDb) |
    Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($baseConnection)) {
    throw "Use the terminal with the previously working Analytics connection variable."
}
$settings = [System.Data.Common.DbConnectionStringBuilder]::new()
$settings.set_ConnectionString([string]$baseConnection)
$settings.set_Item("Database", [string]"ecommerce_analytics_tests")
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$resultDirectory = Join-Path $repositoryRoot "docs/verification/revenue-summary-worker/$stamp-tests"
New-Item -ItemType Directory -Path $resultDirectory | Out-Null
$previousApi = $env:ConnectionStrings__AnalyticsDb
$previousTest = $env:ConnectionStrings__AnalyticsTestDb
$previousEnabled = $env:RevenueSummary__RefreshEnabled
$previousConsole = [Console]::OutputEncoding
$previousOutput = $OutputEncoding
$sourceCommit = $null
$exitCode = $null
$counts = $null
$allPassed = $false
$filter = "FullyQualifiedName~RevenueSummaryRefreshWorkerTests" +
    "|FullyQualifiedName~RevenueSummaryEndpointTests.Monthly_matches_live_and_includes_snapshot_metadata"

Push-Location $repositoryRoot
try {
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $OutputEncoding = [Text.UTF8Encoding]::new($false)
    $env:ConnectionStrings__AnalyticsDb = $settings.get_ConnectionString()
    $env:ConnectionStrings__AnalyticsTestDb = $settings.get_ConnectionString()
    $env:RevenueSummary__RefreshEnabled = "false"
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read source commit." }

    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $lines = @(
            dotnet test tests/ECommerceAnalytics.IntegrationTests -c Release `
                --filter $filter `
                --logger "trx;LogFileName=results.trx" `
                --logger "console;verbosity=normal" `
                --results-directory $resultDirectory 2>&1 |
                ForEach-Object { $_.ToString() }
        )
        $exitCode = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    $lines | Set-Content -LiteralPath (Join-Path $resultDirectory "console.txt") -Encoding UTF8
    $lines | Out-Host
    $trxPath = Join-Path $resultDirectory "results.trx"
    if (Test-Path -LiteralPath $trxPath -PathType Leaf) {
        [xml]$trx = Get-Content -LiteralPath $trxPath -Raw -Encoding UTF8
        $counter = $trx.SelectSingleNode("/*[local-name()='TestRun']/*[local-name()='ResultSummary']/*[local-name()='Counters']")
        if ($null -ne $counter) {
            $counts = [ordered]@{
                Total = [int]$counter.GetAttribute("total")
                Passed = [int]$counter.GetAttribute("passed")
                Failed = [int]$counter.GetAttribute("failed")
            }
        }
    }
    if ($exitCode -ne 0 -or $null -eq $counts) {
        throw "Worker checks failed. Inspect $resultDirectory/console.txt"
    }
    if ($counts.Total -ne 13 -or $counts.Passed -ne 13 -or $counts.Failed -ne 0) {
        throw "Expected 13 passed cases. Inspect the saved TRX and console."
    }
    $allPassed = $true
    Write-Host "PASS: 13 targeted worker and summary checks passed."
}
finally {
    $env:ConnectionStrings__AnalyticsDb = $previousApi
    $env:ConnectionStrings__AnalyticsTestDb = $previousTest
    $env:RevenueSummary__RefreshEnabled = $previousEnabled
    [Console]::OutputEncoding = $previousConsole
    $OutputEncoding = $previousOutput
    Pop-Location
    $hashes = @($sources | ForEach-Object {
        [pscustomobject]@{
            Path = $_
            Sha256 = (Get-FileHash -LiteralPath (Join-Path $repositoryRoot $_) -Algorithm SHA256).Hash
        }
    })
    [ordered]@{
        SourceCommit = $sourceCommit
        RecordedAtUtc = [DateTime]::UtcNow.ToString("o")
        Database = "ecommerce_analytics_tests"
        Expected = 13
        TestExitCode = $exitCode
        Counters = $counts
        AllChecksPassed = $allPassed
        Filter = $filter
        SourceHashes = $hashes
    } | ConvertTo-Json -Depth 6 |
        Set-Content -LiteralPath (Join-Path $resultDirectory "summary.json") -Encoding UTF8
    Write-Host "Logs: $resultDirectory"
}
