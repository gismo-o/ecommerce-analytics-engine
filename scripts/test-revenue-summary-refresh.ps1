# Issue #40. Four targeted PostgreSQL tests with an explicit test database.
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path $PSScriptRoot -Parent
$testFile = Join-Path $repositoryRoot "tests/ECommerceAnalytics.IntegrationTests/Analytics/Revenue/Summary/RevenueSummaryRefresherTests.cs"
if (-not (Test-Path -LiteralPath $testFile -PathType Leaf)) { throw "Missing refresh test source." }
[string]$baseConnection = @($env:ConnectionStrings__AnalyticsDb, $env:ConnectionStrings__AnalyticsTestDb) |
    Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($baseConnection)) { throw "Use the same terminal as the successful refresh runner." }
$settings = [System.Data.Common.DbConnectionStringBuilder]::new()
$settings.set_ConnectionString([string]$baseConnection)
$settings.set_Item("Database", [string]"ecommerce_analytics_tests")
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$resultDirectory = Join-Path $repositoryRoot "docs/verification/revenue-summary-refresh/$stamp-tests"
New-Item -ItemType Directory -Path $resultDirectory | Out-Null
$previousTestConnection = $env:ConnectionStrings__AnalyticsTestDb
$previousConsoleEncoding = [Console]::OutputEncoding
$previousOutputEncoding = $OutputEncoding
$exitCode = $null
$counts = $null
Push-Location $repositoryRoot
try {
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $OutputEncoding = [Text.UTF8Encoding]::new($false)
    $env:ConnectionStrings__AnalyticsTestDb = $settings.get_ConnectionString()
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read source commit." }
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $lines = @(
            dotnet test tests/ECommerceAnalytics.IntegrationTests -c Release `
                --filter "FullyQualifiedName~RevenueSummaryRefresherTests" `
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
    if ($exitCode -ne 0) { throw "Refresh tests failed. See $resultDirectory" }
    [xml]$trx = Get-Content -LiteralPath (Join-Path $resultDirectory "results.trx") -Raw -Encoding UTF8
    $counters = $trx.SelectSingleNode("/*[local-name()='TestRun']/*[local-name()='ResultSummary']/*[local-name()='Counters']")
    if ($null -eq $counters) { throw "TRX counters were not found." }
    $counts = [ordered]@{
        Total = [int]$counters.GetAttribute("total")
        Passed = [int]$counters.GetAttribute("passed")
        Failed = [int]$counters.GetAttribute("failed")
    }
    if ($counts.Total -ne 4 -or $counts.Passed -ne 4 -or $counts.Failed -ne 0) {
        throw "Expected four passed refresh tests. Inspect the TRX file."
    }
    Write-Host "PASS: All four targeted revenue summary refresh tests passed."
}
finally {
    $env:ConnectionStrings__AnalyticsTestDb = $previousTestConnection
    [Console]::OutputEncoding = $previousConsoleEncoding
    $OutputEncoding = $previousOutputEncoding
    Pop-Location
    [ordered]@{
        SourceCommit = $sourceCommit
        RecordedAtUtc = [DateTime]::UtcNow.ToString("o")
        Database = "ecommerce_analytics_tests"
        TestExitCode = $exitCode
        Counters = $counts
        TestSourceSha256 = (Get-FileHash -LiteralPath $testFile -Algorithm SHA256).Hash
    } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $resultDirectory "summary.json") -Encoding UTF8
    Write-Host "Logs: $resultDirectory"
}
