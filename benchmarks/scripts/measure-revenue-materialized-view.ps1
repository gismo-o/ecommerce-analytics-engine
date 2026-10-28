# Issue #38. Compare live SQL with the populated daily materialized view.
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$sqlRoot = Join-Path $repositoryRoot "benchmarks/sql"
$originalFile = Join-Path $sqlRoot "0012_revenue_parameters_not_materialized.sql"
$liveFile = Join-Path $sqlRoot "0017_revenue_live_read.sql"
$viewFile = Join-Path $sqlRoot "0018_revenue_materialized_view_read.sql"
$contextFile = Join-Path $sqlRoot "0019_revenue_materialized_view_context.sql"
$checkFile = Join-Path $sqlRoot "0016_validate_daily_revenue_materialized_view.sql"
$original = (Get-Content -LiteralPath $originalFile -Raw -Encoding UTF8).Replace("`r`n", "`n").Trim()
$liveSql = (Get-Content -LiteralPath $liveFile -Raw -Encoding UTF8).Replace("`r`n", "`n").Trim()
$viewSql = Get-Content -LiteralPath $viewFile -Raw -Encoding UTF8
$marker = "BEGIN READ ONLY;"
$offset = $original.IndexOf($marker, [StringComparison]::Ordinal)
if ($offset -lt 0) { throw "Cannot locate the current live query." }
$expectedLive = "-- Issue #38: current live revenue SQL with variable grouping.`n" +
    $original.Substring($offset).Replace("'month', '1 month'", ":'grouping', :'step'")
if ($liveSql -cne $expectedLive) { throw "Live SQL must match 0012 except for grouping arguments." }

$runStamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$resultDirectory = Join-Path $repositoryRoot "benchmarks/results/medium/revenue-materialized-view/$runStamp-read"
New-Item -ItemType Directory -Path $resultDirectory | Out-Null
$invariant = [Globalization.CultureInfo]::InvariantCulture

function Invoke-ReadSql {
    param([string]$Sql, [string]$Name, [string[]]$Options = @())
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $lines = @(
            $Sql | docker compose exec -T postgres psql `
                -X -v ON_ERROR_STOP=1 -P pager=off @Options `
                -U ecommerce_dev -d ecommerce_analytics_benchmark 2>&1 |
                ForEach-Object { $_.ToString() }
        )
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    $lines | Set-Content -LiteralPath (Join-Path $resultDirectory "$Name.txt") -Encoding UTF8
    if ($code -ne 0) {
        $lines | Out-Host
        throw "SQL failed: $Name. Saved logs: $resultDirectory"
    }
    return $lines
}

function Read-ValidatedPeriods {
    param([string[]]$Lines, [hashtable]$Scenario)
    $rows = @(
        foreach ($line in $Lines) {
            $match = [regex]::Match($line,
                '^\s*(?<date>\d{4}-\d{2}-\d{2})\s+00:00:00\s*\|\s*(?<revenue>\d+(?:\.\d+)?)\s*\|\s*(?<orders>\d+)\s*$')
            if ($match.Success) {
                [pscustomobject]@{
                    PeriodStart = $match.Groups['date'].Value
                    Revenue = [decimal]::Parse($match.Groups['revenue'].Value, $invariant)
                    OrderCount = [long]::Parse($match.Groups['orders'].Value, $invariant)
                }
            }
        }
    )
    $start = [DateTime]::ParseExact($Scenario.Start, 'yyyy-MM-dd', $invariant)
    $end = [DateTime]::ParseExact($Scenario.End, 'yyyy-MM-dd', $invariant)
    $date = if ($Scenario.Grouping -eq 'month') { $start.AddDays(1 - $start.Day) } else { $start }
    $expectedDates = @(
        while ($date -lt $end) {
            $date.ToString('yyyy-MM-dd', $invariant)
            $date = if ($Scenario.Grouping -eq 'month') { $date.AddMonths(1) } else { $date.AddDays(1) }
        }
    )
    if ($rows.Count -ne $expectedDates.Count) { throw "Unexpected period count: $($Scenario.Name)" }
    [decimal]$revenue = 0
    [long]$orders = 0
    for ($index = 0; $index -lt $rows.Count; $index++) {
        if ($rows[$index].PeriodStart -cne $expectedDates[$index]) { throw "Unexpected period order." }
        $revenue += $rows[$index].Revenue
        $orders += $rows[$index].OrderCount
        if (($Scenario.AllZero -or $Scenario.ZeroDates -contains $rows[$index].PeriodStart) -and
            ($rows[$index].Revenue -ne 0 -or $rows[$index].OrderCount -ne 0)) {
            throw "Expected a zero-sales period: $($rows[$index].PeriodStart)"
        }
    }
    if ($Scenario.ContainsKey('ExpectedRevenue') -and
        ($revenue -ne [decimal]::Parse($Scenario.ExpectedRevenue, $invariant) -or
        $orders -ne $Scenario.ExpectedOrders)) { throw "Unexpected medium dataset totals: $($Scenario.Name)" }
    return $rows
}

$measuredScenarios = @(
    @{ Name='month'; Start='2025-01-01'; End='2025-02-01'; Grouping='month'; Step='1 month'; ExpectedRevenue='22675606.92'; ExpectedOrders=6624 },
    @{ Name='year'; Start='2025-01-01'; End='2026-01-01'; Grouping='month'; Step='1 month'; ExpectedRevenue='271610927.93'; ExpectedOrders=79995 }
)
$validationScenarios = @(
    @{ Name='daily-boundary'; Start='2025-01-30'; End='2025-02-03'; Grouping='day'; Step='1 day' },
    @{ Name='partial-month'; Start='2025-01-15'; End='2025-02-10'; Grouping='month'; Step='1 month' },
    @{ Name='zero-days'; Start='2024-12-29'; End='2025-01-03'; Grouping='day'; Step='1 day'; ZeroDates=@('2024-12-29','2024-12-30','2024-12-31') },
    @{ Name='empty'; Start='2024-11-01'; End='2024-11-05'; Grouping='day'; Step='1 day'; AllZero=$true }
)
$variants = @{ live=$liveSql; materialized=$viewSql }
$references = @{}
$runs = @()
Push-Location $repositoryRoot
try {
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read source commit." }
    $context = Invoke-ReadSql -Sql (Get-Content -LiteralPath $contextFile -Raw -Encoding UTF8) -Name 'database-context' -Options @('-x')
    $before = Invoke-ReadSql -Sql (Get-Content -LiteralPath $checkFile -Raw -Encoding UTF8) -Name 'source-check-before'
    foreach ($round in @('warmup', 'run-01', 'run-02', 'validation')) {
        $scenarios = if ($round -eq 'validation') { $validationScenarios } else { $measuredScenarios }
        $variantOrder = if ($round -eq 'run-02') { @('materialized', 'live') } else { @('live', 'materialized') }
        foreach ($scenario in $scenarios) {
            foreach ($variant in $variantOrder) {
                $name = "$($scenario.Name)-$variant-$round"
                $output = @(Invoke-ReadSql -Sql $variants[$variant] -Name $name -Options @(
                    '-v', "start_date=$($scenario.Start)", '-v', "end_date=$($scenario.End)",
                    '-v', "grouping=$($scenario.Grouping)", '-v', "step=$($scenario.Step)"
                ))
                $rows = @(Read-ValidatedPeriods -Lines $output -Scenario $scenario)
                if (-not $references.ContainsKey($scenario.Name)) { $references[$scenario.Name] = $rows }
                $differences = @(Compare-Object -ReferenceObject $references[$scenario.Name] `
                    -DifferenceObject $rows -Property PeriodStart, Revenue, OrderCount)
                if ($differences.Count -ne 0) { throw "Live/materialized period rows differ: $name" }
                $times = [regex]::Matches(($output -join "`n"), 'Execution Time:\s*(\d+(?:\.\d+)?)\s+ms')
                if ($times.Count -ne 1) { throw "Expected one EXPLAIN Execution Time: $name" }
                $ms = [double]::Parse($times[0].Groups[1].Value, $invariant)
                $runs += [pscustomobject]@{
                    Scenario=$scenario.Name; StartDate=$scenario.Start; EndDate=$scenario.End
                    Grouping=$scenario.Grouping; Variant=$variant; Round=$round
                    ExecutionMs=$ms; RowsValidated=$true; File="$name.txt"
                }
                Write-Host "$name : $ms ms; rows match"
            }
        }
    }
    $after = Invoke-ReadSql -Sql (Get-Content -LiteralPath $checkFile -Raw -Encoding UTF8) -Name 'source-check-after'
    $summary = @(
        foreach ($scenario in $measuredScenarios) {
            foreach ($variant in @('live', 'materialized')) {
                $values = @($runs | Where-Object {
                    $_.Scenario -eq $scenario.Name -and $_.Variant -eq $variant -and $_.Round -in @('run-01','run-02')
                } | ForEach-Object { $_.ExecutionMs })
                if ($values.Count -ne 2) { throw "Expected two measured samples." }
                $stats = $values | Measure-Object -Average -Minimum -Maximum
                [pscustomobject]@{
                    Scenario=$scenario.Name; Variant=$variant; Count=$values.Count
                    MeanMs=[Math]::Round($stats.Average,3); MinMs=$stats.Minimum; MaxMs=$stats.Maximum
                }
            }
        }
    )
    [ordered]@{
        Issue=38; SourceCommit=$sourceCommit.Trim(); RecordedAtUtc=[DateTime]::UtcNow.ToString('o')
        LiveSqlSha256=(Get-FileHash -Algorithm SHA256 -LiteralPath $liveFile).Hash
        MaterializedSqlSha256=(Get-FileHash -Algorithm SHA256 -LiteralPath $viewFile).Hash
        WorkMem='4MB'; TimingScope='EXPLAIN ANALYZE Execution Time; excludes the separate result-recording EXECUTE.'
        WarmupAndValidationExcluded=$true; RefreshDuringReads=$false
        ReferenceResults=$references; Runs=$runs; Summary=$summary
    } | ConvertTo-Json -Depth 9 | Set-Content -LiteralPath (Join-Path $resultDirectory 'summary.json') -Encoding UTF8
    Write-Host "`nMeasured summary (warmup and validation excluded):"
    $summary | Format-Table -AutoSize | Out-Host
    Write-Host "Saved: $resultDirectory"
    Write-Host 'PASS: Live/materialized results match in all six scenarios.'
}
finally { Pop-Location }
