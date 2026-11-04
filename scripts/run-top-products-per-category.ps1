param(
    [ValidateSet("Development", "Test", "Benchmark")]
    [string]$Target = "Development",
    [string]$StartDate = "2026-01-01",
    [string]$EndDate = "2026-04-01",
    [ValidateSet("revenue", "quantity")]
    [string]$Metric = "revenue",
    [ValidateRange(1, 100)]
    [int]$TopN = 1,
    [switch]$Verify,
    [ValidateNotNullOrEmpty()]
    [string]$DatabaseUser = "ecommerce_dev"
)
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path $PSScriptRoot -Parent
$queryPath = Join-Path $repositoryRoot "database/queries/top_products_per_category.sql"
$checksPath = Join-Path $repositoryRoot "database/tests/0004_top_products_per_category_checks.sql"
$querySource = Get-Content -LiteralPath $queryPath -Raw -Encoding UTF8 -ErrorAction Stop
$checksSource = Get-Content -LiteralPath $checksPath -Raw -Encoding UTF8 -ErrorAction Stop
$culture = [Globalization.CultureInfo]::InvariantCulture
$start = [DateTime]::MinValue
$end = [DateTime]::MinValue
if ($StartDate.Length -ne 10 -or -not [DateTime]::TryParseExact(
    $StartDate, "yyyy-MM-dd", $culture, [Globalization.DateTimeStyles]::None, [ref]$start)) {
    throw "StartDate must be a valid yyyy-MM-dd date."
}
if ($EndDate.Length -ne 10 -or -not [DateTime]::TryParseExact(
    $EndDate, "yyyy-MM-dd", $culture, [Globalization.DateTimeStyles]::None, [ref]$end)) {
    throw "EndDate must be a valid yyyy-MM-dd date."
}
$days = ($end - $start).Days
if ($days -le 0 -or $days -gt 366) { throw "Date range must contain 1 to 366 days." }
$Metric = $Metric.ToLowerInvariant()
$databases = @{
    Development = "ecommerce_analytics"
    Test = "ecommerce_analytics_tests"
    Benchmark = "ecommerce_analytics_benchmark"
}
$database = $databases[$Target]
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$resultDirectory = Join-Path $repositoryRoot "docs/verification/top-products-per-category/$stamp"
New-Item -ItemType Directory -Path $resultDirectory | Out-Null
$encoding = [Text.UTF8Encoding]::new($false)
$previousConsole = [Console]::OutputEncoding
$previousOutput = $OutputEncoding
$queryExit = $null
$checkExit = $null
$checkPassed = $null
$passedScenarios = @()
$returnedRows = $null
$sourceCommit = $null
$runSucceeded = $false

function Invoke-TopNSql {
    param([string]$Sql, [string]$Database, [string]$LogName)
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $lines = @(
            $Sql | docker compose exec -T postgres psql -X -q -A -t `
                -v ON_ERROR_STOP=1 -P pager=off -U $DatabaseUser -d $Database 2>&1 |
                ForEach-Object { $_.ToString() }
        )
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    [IO.File]::WriteAllText(
        (Join-Path $resultDirectory $LogName), ($lines -join "`n") + "`n", $encoding)
    return [pscustomobject]@{ ExitCode = $code; Lines = $lines; Text = ($lines -join "`n") }
}

Push-Location $repositoryRoot
try {
    [Console]::OutputEncoding = $encoding
    $OutputEncoding = $encoding
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read source commit." }

    # Dates/metric/N were validated above; they cannot inject SQL syntax.
    $payload = "BEGIN;`nSET LOCAL statement_timeout = '30s';`n" + $querySource + "`n" +
        "CREATE TEMP TABLE tn_output ON COMMIT DROP AS EXECUTE analytics_top_products_per_category(" +
        "TIMESTAMP '$StartDate', TIMESTAMP '$EndDate', '$Metric', $TopN);`n" +
        "SELECT COALESCE(json_agg(r ORDER BY category_id, category_position), '[]'::json) FROM tn_output r;`n" +
        "ROLLBACK;`n"
    [IO.File]::WriteAllText((Join-Path $resultDirectory "query-executed.sql"), $payload, $encoding)
    $queryResult = Invoke-TopNSql -Sql $payload -Database $database -LogName "query-raw.txt"
    $queryExit = $queryResult.ExitCode
    if ($queryExit -ne 0) {
        $queryResult.Lines | Out-Host
        throw "Query failed. Inspect the saved query log."
    }
    $json = $queryResult.Text.Trim()
    $parsed = ConvertFrom-Json -InputObject $json -ErrorAction Stop
    [object[]]$rows = @()
    if ($null -ne $parsed) { $rows = @($parsed) }
    $savedJson = ConvertTo-Json -InputObject $rows -Depth 6
    $returnedRows = $rows.Count
    [IO.File]::WriteAllText((Join-Path $resultDirectory "query-results.json"), $savedJson + "`n", $encoding)
    $rows | Format-Table category_code, sku, quantity_sold, revenue, category_rank -AutoSize | Out-Host

    if ($Verify) {
        $checkPayload = $querySource + "`n" + $checksSource
        [IO.File]::WriteAllText((Join-Path $resultDirectory "checks-executed.sql"), $checkPayload, $encoding)
        $checkResult = Invoke-TopNSql -Sql $checkPayload -Database "ecommerce_analytics_tests" -LogName "checks-console.txt"
        $checkExit = $checkResult.ExitCode
        $checkResult.Lines | Out-Host
        $passedScenarios = @(
            [regex]::Matches($checkResult.Text, 'PASS:\s*(TOPN_0[1-5])\b') |
                ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
        )
        $checkPassed = $checkExit -eq 0 -and $passedScenarios.Count -eq 5
        if (-not $checkPassed) { throw "Expected five passed Top-N SQL scenarios. Inspect checks-console.txt." }
        Write-Host "PASS: 5 isolated Top-N SQL scenarios passed; fixtures rolled back."
    }
    $runSucceeded = $true
    Write-Host "PASS: Category-local Top-N query completed and results saved."
}
finally {
    [Console]::OutputEncoding = $previousConsole
    $OutputEncoding = $previousOutput
    Pop-Location
    [ordered]@{
        Issue = 43
        SourceCommit = $sourceCommit
        RecordedAtUtc = [DateTime]::UtcNow.ToString("o")
        QueryDatabase = $database
        StartDate = $StartDate
        EndDate = $EndDate
        Metric = $Metric
        TopN = $TopN
        QueryExitCode = $queryExit
        ReturnedRows = $returnedRows
        ChecksRequested = [bool]$Verify
        ChecksDatabase = $(if ($Verify) { "ecommerce_analytics_tests" } else { $null })
        ChecksExitCode = $checkExit
        ChecksPassed = $checkPassed
        PassedScenarios = @($passedScenarios)
        RunSucceeded = $runSucceeded
        QuerySqlSha256 = (Get-FileHash -LiteralPath $queryPath -Algorithm SHA256).Hash
        ChecksSqlSha256 = (Get-FileHash -LiteralPath $checksPath -Algorithm SHA256).Hash
        RunnerSha256 = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash
    } | ConvertTo-Json -Depth 6 |
        Set-Content -LiteralPath (Join-Path $resultDirectory "summary.json") -Encoding UTF8
    Write-Host "Logs: $resultDirectory"
}
