# Issue #40. Run the built C# refresher and record first/concurrent refresh evidence.
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path $PSScriptRoot -Parent
$runnerFile = Join-Path $repositoryRoot "tools/ECommerceAnalytics.RevenueSummaryRefresh/bin/Release/net10.0/ECommerceAnalytics.RevenueSummaryRefresh.dll"
$storageSql = Join-Path $repositoryRoot "database/verification/0004_revenue_summary_storage.sql"
$dataSql = Join-Path $repositoryRoot "benchmarks/sql/0016_validate_daily_revenue_materialized_view.sql"
foreach ($file in @($runnerFile, $storageSql, $dataSql)) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing required file: $file" }
}
if ([string]::IsNullOrWhiteSpace($env:ConnectionStrings__AnalyticsDb)) {
    throw "Use the same terminal as apply-revenue-summary-storage.ps1 -UseComposeConnection. AnalyticsDb is missing."
}
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$logDirectory = Join-Path $repositoryRoot "docs/verification/revenue-summary-refresh/$stamp"
New-Item -ItemType Directory -Path $logDirectory | Out-Null

function Invoke-RecordedRefresh {
    param([string]$Database, [string]$Label)
    Write-Host "`nRunning: $Database ($Label)"
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $lines = @(
            dotnet $runnerFile --database $Database --timeout-seconds 120 2>&1 |
                ForEach-Object { $_.ToString() }
        )
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    $lines | Set-Content -LiteralPath (Join-Path $logDirectory "$Label.json") -Encoding UTF8
    $lines | Out-Host
    if ($code -ne 0) { throw "Refresh exit code $code for $Database. See $logDirectory" }
    $result = ($lines -join "`n") | ConvertFrom-Json
    if ($result.database -cne $Database -or $result.status -cne "Succeeded" -or $result.snapshotVersion -lt 1) {
        throw "Unexpected successful refresh response: $Label"
    }
    if (($result.mode -cne "InitialFill" -and $result.mode -cne "Concurrent") -or
        ($result.mode -ceq "InitialFill" -and $result.snapshotVersion -ne 1) -or
        ($result.mode -ceq "Concurrent" -and $result.snapshotVersion -lt 2)) {
        throw "Unexpected refresh mode/version pair: $Label"
    }
    return $result
}

function Invoke-RecordedCheck {
    param([string]$Database, [string]$SqlFile, [string]$Label)
    $sql = Get-Content -LiteralPath $SqlFile -Raw -Encoding UTF8
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $lines = @(
            $sql | docker compose exec -T postgres psql `
                -X -v ON_ERROR_STOP=1 -P pager=off -U ecommerce_dev -d $Database 2>&1 |
                ForEach-Object { $_.ToString() }
        )
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    $lines | Set-Content -LiteralPath (Join-Path $logDirectory "$Label.txt") -Encoding UTF8
    $lines | Out-Host
    if ($code -ne 0) { throw "Post-refresh check failed: $Label. See $logDirectory" }
}

$results = @()
$allChecksPassed = $false
$previousConsoleEncoding = [Console]::OutputEncoding
$previousOutputEncoding = $OutputEncoding
Push-Location $repositoryRoot
try {
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $OutputEncoding = [Text.UTF8Encoding]::new($false)
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read source commit." }
    foreach ($database in @("ecommerce_analytics", "ecommerce_analytics_tests", "ecommerce_analytics_benchmark")) {
        $result = Invoke-RecordedRefresh -Database $database -Label "$database-run-01"
        $results += $result
        if ($database -ceq "ecommerce_analytics_benchmark") { $benchmarkFirst = $result }
        Invoke-RecordedCheck -Database $database -SqlFile $storageSql -Label "$database-storage"
    }
    $second = Invoke-RecordedRefresh -Database "ecommerce_analytics_benchmark" -Label "ecommerce_analytics_benchmark-run-02"
    $results += $second
    if ($second.mode -cne "Concurrent" -or $second.snapshotVersion -ne ($benchmarkFirst.snapshotVersion + 1)) {
        throw "The second benchmark refresh must use Concurrent mode and increment the version once."
    }
    Invoke-RecordedCheck -Database "ecommerce_analytics_benchmark" -SqlFile $storageSql -Label "benchmark-storage-after-run-02"
    Invoke-RecordedCheck -Database "ecommerce_analytics_benchmark" -SqlFile $dataSql -Label "benchmark-daily-source-comparison"
    $allChecksPassed = $true
}
finally {
    [Console]::OutputEncoding = $previousConsoleEncoding
    $OutputEncoding = $previousOutputEncoding
    Pop-Location
    [ordered]@{
        SourceCommit = $sourceCommit
        RecordedAtUtc = [DateTime]::UtcNow.ToString("o")
        RunnerSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $runnerFile).Hash
        StorageSqlSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $storageSql).Hash
        DataSqlSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $dataSql).Hash
        Results = $results
        AllChecksPassed = $allChecksPassed
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $logDirectory "summary.json") -Encoding UTF8
    Write-Host "Logs: $logDirectory"
}

$results | Select-Object database, mode, snapshotVersion | Format-Table -AutoSize | Out-Host
Write-Host "PASS: C# refreshes, snapshot versions and benchmark source results verified."
