# Issue #41. Six freshness, eight summary HTTP/DB and two existing live HTTP cases.
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path $PSScriptRoot -Parent
$unitSource = Join-Path $repositoryRoot "tests/ECommerceAnalytics.UnitTests/Analytics/Revenue/Summary/RevenueSummaryServiceTests.cs"
$integrationSource = Join-Path $repositoryRoot "tests/ECommerceAnalytics.IntegrationTests/Analytics/Revenue/Summary/RevenueSummaryEndpointTests.cs"
$sqlSource = Join-Path $repositoryRoot "database/queries/revenue_summary.sql"
foreach ($source in @($unitSource, $integrationSource, $sqlSource)) {
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "Missing source: $source" }
}
[string]$baseConnection = @($env:ConnectionStrings__AnalyticsTestDb, $env:ConnectionStrings__AnalyticsDb) |
    Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($baseConnection)) {
    throw "Use a terminal with the previously working Analytics connection variable."
}
$settings = [System.Data.Common.DbConnectionStringBuilder]::new()
$settings.set_ConnectionString([string]$baseConnection)
$settings.set_Item("Database", [string]"ecommerce_analytics_tests")
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$resultDirectory = Join-Path $repositoryRoot "docs/verification/revenue-summary-api/$stamp-tests"
New-Item -ItemType Directory -Path $resultDirectory | Out-Null
$previousTestConnection = $env:ConnectionStrings__AnalyticsTestDb
$previousApiConnection = $env:ConnectionStrings__AnalyticsDb
$previousConsoleEncoding = [Console]::OutputEncoding
$previousOutputEncoding = $OutputEncoding
$results = [System.Collections.Generic.List[object]]::new()
$allPassed = $false
$sourceCommit = $null

function Invoke-TargetedTests {
    param(
        [string]$Name,
        [string]$Project,
        [string]$Filter,
        [int]$Expected
    )
    $groupDirectory = Join-Path $resultDirectory $Name
    New-Item -ItemType Directory -Path $groupDirectory | Out-Null
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $lines = @(
            dotnet test $Project -c Release --filter $Filter `
                --logger "trx;LogFileName=results.trx" `
                --logger "console;verbosity=normal" `
                --results-directory $groupDirectory 2>&1 |
                ForEach-Object { $_.ToString() }
        )
        $exitCode = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    $lines | Set-Content -LiteralPath (Join-Path $groupDirectory "console.txt") -Encoding UTF8
    $lines | Out-Host
    $counts = $null
    $trxPath = Join-Path $groupDirectory "results.trx"
    if (Test-Path -LiteralPath $trxPath -PathType Leaf) {
        [xml]$trx = Get-Content -LiteralPath $trxPath -Raw -Encoding UTF8
        $counters = $trx.SelectSingleNode("/*[local-name()='TestRun']/*[local-name()='ResultSummary']/*[local-name()='Counters']")
        if ($null -ne $counters) {
            $counts = [ordered]@{
                Total = [int]$counters.GetAttribute("total")
                Passed = [int]$counters.GetAttribute("passed")
                Failed = [int]$counters.GetAttribute("failed")
            }
        }
    }
    $results.Add([pscustomobject]@{
        Group = $Name
        ExitCode = $exitCode
        Expected = $Expected
        Counters = $counts
    })
    if ($exitCode -ne 0 -or $null -eq $counts) {
        throw "Test group failed: $Name. Inspect $groupDirectory/console.txt"
    }
    if ($counts.Total -ne $Expected -or $counts.Passed -ne $Expected -or $counts.Failed -ne 0) {
        throw "Unexpected test counters in $Name. Inspect the saved TRX and console."
    }
}

Push-Location $repositoryRoot
try {
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $OutputEncoding = [Text.UTF8Encoding]::new($false)
    $env:ConnectionStrings__AnalyticsTestDb = $settings.get_ConnectionString()
    $env:ConnectionStrings__AnalyticsDb = $settings.get_ConnectionString()
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read source commit." }

    Invoke-TargetedTests -Name "freshness" `
        -Project "tests/ECommerceAnalytics.UnitTests" `
        -Filter "FullyQualifiedName~RevenueSummaryServiceTests" -Expected 6

    $httpFilter = "FullyQualifiedName~RevenueSummaryEndpointTests" +
        "|FullyQualifiedName~RevenueEndpointTests.Monthly_returns_expected_response" +
        "|FullyQualifiedName~RevenueEndpointTests.Daily_includes_zero_sales_days"
    Invoke-TargetedTests -Name "http-and-postgresql" `
        -Project "tests/ECommerceAnalytics.IntegrationTests" `
        -Filter $httpFilter -Expected 10

    $allPassed = $true
    Write-Host "PASS: 16 targeted revenue summary and live revenue checks passed."
}
finally {
    $env:ConnectionStrings__AnalyticsTestDb = $previousTestConnection
    $env:ConnectionStrings__AnalyticsDb = $previousApiConnection
    [Console]::OutputEncoding = $previousConsoleEncoding
    $OutputEncoding = $previousOutputEncoding
    Pop-Location
    [ordered]@{
        SourceCommit = $sourceCommit
        RecordedAtUtc = [DateTime]::UtcNow.ToString("o")
        Database = "ecommerce_analytics_tests"
        AllChecksPassed = $allPassed
        Results = @($results.ToArray())
        UnitTestSha256 = (Get-FileHash -LiteralPath $unitSource -Algorithm SHA256).Hash
        IntegrationTestSha256 = (Get-FileHash -LiteralPath $integrationSource -Algorithm SHA256).Hash
        QuerySqlSha256 = (Get-FileHash -LiteralPath $sqlSource -Algorithm SHA256).Hash
    } | ConvertTo-Json -Depth 7 |
        Set-Content -LiteralPath (Join-Path $resultDirectory "summary.json") -Encoding UTF8
    Write-Host "Logs: $resultDirectory"
}
