# Issue #36. Read-only SQL comparison with the #35 index held constant.
# Each query runs in a fresh psql connection. No index or API code is changed.
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$baselineFile = Join-Path $repositoryRoot "benchmarks/sql/0009_revenue_api_date_baseline.sql"
$candidateFile = Join-Path $repositoryRoot "benchmarks/sql/0012_revenue_parameters_not_materialized.sql"
$contextFile = Join-Path $repositoryRoot "benchmarks/sql/0013_revenue_cte_context.sql"
$baselineSql = (Get-Content -Raw -Encoding UTF8 -ErrorAction Stop $baselineFile).
    Replace("`r`n", "`n").Trim()
$candidateSql = (Get-Content -Raw -Encoding UTF8 -ErrorAction Stop $candidateFile).
    Replace("`r`n", "`n").Trim()
$contextSql = Get-Content -Raw -Encoding UTF8 -ErrorAction Stop $contextFile

$needle = "WITH parameters AS ("
if ([regex]::Matches($baselineSql, [regex]::Escape($needle)).Count -ne 1 -or
    $candidateSql -cne $baselineSql.Replace($needle, "WITH parameters AS NOT MATERIALIZED (")) {
    throw "Candidate must differ only by the parameters CTE NOT MATERIALIZED clause."
}

$runStamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$resultDirectory = Join-Path $repositoryRoot `
    "benchmarks/results/medium/revenue-cte-planning/$runStamp"
New-Item -ItemType Directory -Path $resultDirectory | Out-Null
$invariant = [System.Globalization.CultureInfo]::InvariantCulture

function Invoke-BenchmarkSql {
    param([string]$Sql, [string]$OutputFile, [string[]]$PsqlOptions = @())
    $output = @(
        $Sql | docker compose exec -T postgres psql `
            -X -v ON_ERROR_STOP=1 -P pager=off @PsqlOptions `
            -U ecommerce_dev -d ecommerce_analytics_benchmark
    )
    $sqlExitCode = $LASTEXITCODE
    $output | Set-Content -Encoding UTF8 -Path $OutputFile
    if ($sqlExitCode -ne 0) {
        $output | Out-Host
        throw "SQL failed. Saved output: $OutputFile"
    }
    return $output
}

function Get-ValidatedRows {
    param([string[]]$Lines, [string]$Range)
    $rows = @(
        foreach ($line in $Lines) {
            $match = [regex]::Match($line,
                '^\s*(?<Date>2025-\d{2}-\d{2})\s+00:00:00\s*\|\s*(?<Revenue>\d+(?:\.\d+)?)\s*\|\s*(?<Orders>\d+)\s*$')
            if ($match.Success) {
                [pscustomobject]@{
                    PeriodStart = $match.Groups["Date"].Value
                    Revenue = [decimal]::Parse($match.Groups["Revenue"].Value, $invariant)
                    OrderCount = [long]::Parse($match.Groups["Orders"].Value, $invariant)
                }
            }
        }
    )

    $expectedPeriods = if ($Range -eq "month") { 1 } else { 12 }
    [long]$expectedOrders = if ($Range -eq "month") { 6624 } else { 79995 }
    [decimal]$expectedRevenue = if ($Range -eq "month") {
        [decimal]::Parse("22675606.92", $invariant)
    } else { [decimal]::Parse("271610927.93", $invariant) }
    if ($rows.Count -ne $expectedPeriods) {
        throw "Unexpected period count or result formatting: $Range."
    }

    [long]$orders = 0
    [decimal]$revenue = 0
    for ($index = 0; $index -lt $rows.Count; $index++) {
        $expectedDate = ([DateTime]::new(2025, 1, 1)).AddMonths($index).
            ToString("yyyy-MM-dd", $invariant)
        if ($rows[$index].PeriodStart -cne $expectedDate) {
            throw "Unexpected period order: $Range."
        }
        $orders += $rows[$index].OrderCount
        $revenue += $rows[$index].Revenue
    }
    if ($orders -ne $expectedOrders -or $revenue -ne $expectedRevenue) {
        throw "Unexpected medium v1/seed 42 totals: $Range."
    }
    return $rows
}

Push-Location $repositoryRoot
try {
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read Git source commit." }
    $contextOutput = Invoke-BenchmarkSql -Sql $contextSql `
        -OutputFile (Join-Path $resultDirectory "database-context.txt") `
        -PsqlOptions @("-x")

    $variants = @{ baseline = $baselineSql; candidate = $candidateSql }
    $scenarios = @(
        @{ Name = "month"; EndDate = "2025-02-01" },
        @{ Name = "year"; EndDate = "2026-01-01" }
    )
    $references = @{}
    $measurements = @()

    foreach ($round in @("warmup", "run-01", "run-02")) {
        $variantOrder = if ($round -eq "run-02") {
            @("candidate", "baseline")
        } else { @("baseline", "candidate") }

        foreach ($scenario in $scenarios) {
            foreach ($variant in $variantOrder) {
                $name = "$($scenario.Name)-$variant-$round"
                $output = Invoke-BenchmarkSql -Sql $variants[$variant] `
                    -OutputFile (Join-Path $resultDirectory "$name.txt") `
                    -PsqlOptions @(
                        "-v", "start_date=2025-01-01",
                        "-v", "end_date=$($scenario.EndDate)"
                    )

                $rows = @(Get-ValidatedRows -Lines $output -Range $scenario.Name)
                if (-not $references.ContainsKey($scenario.Name)) {
                    $references[$scenario.Name] = $rows
                }
                $differences = @(Compare-Object `
                    -ReferenceObject $references[$scenario.Name] `
                    -DifferenceObject $rows `
                    -Property PeriodStart, Revenue, OrderCount)
                if ($differences.Count -ne 0) {
                    throw "Period results differ from the baseline: $name."
                }

                $timeMatch = [regex]::Matches(($output -join "`n"),
                    'Execution Time:\s*(\d+(?:\.\d+)?)\s+ms')
                if ($timeMatch.Count -ne 1) { throw "Cannot read one Execution Time: $name." }
                $milliseconds = [double]::Parse($timeMatch[0].Groups[1].Value, $invariant)
                $measurements += [pscustomobject]@{
                    Range = $scenario.Name
                    Variant = $variant
                    Round = $round
                    ExecutionMs = $milliseconds
                    ResultsValidated = $true
                    File = "$name.txt"
                }
                Write-Host "$name : $milliseconds ms; results validated"
            }
        }
    }

    $summary = @(
        foreach ($range in @("month", "year")) {
            foreach ($variant in @("baseline", "candidate")) {
                $values = @($measurements | Where-Object {
                    $_.Range -eq $range -and $_.Variant -eq $variant -and $_.Round -ne "warmup"
                } | ForEach-Object { $_.ExecutionMs })
                if ($values.Count -ne 2) { throw "Unexpected measured sample count." }
                $stats = $values | Measure-Object -Average -Minimum -Maximum
                [pscustomobject]@{
                    Range = $range; Variant = $variant; Count = $values.Count
                    MeanMs = [Math]::Round($stats.Average, 3)
                    MinMs = $stats.Minimum; MaxMs = $stats.Maximum
                }
            }
        }
    )

    [ordered]@{
        issue = 36
        recordedAtUtc = [DateTime]::UtcNow.ToString("o")
        sourceCommit = $sourceCommit.Trim()
        baselineSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $baselineFile).Hash
        candidateSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $candidateFile).Hash
        indexHeldConstant = "analytics.ix_orders_completed_at_completed"
        workMem = "4MB"
        warmupExcludedFromSummary = $true
        referenceResults = $references
        runs = $measurements
        summary = $summary
    } | ConvertTo-Json -Depth 8 | Set-Content -Encoding UTF8 `
        (Join-Path $resultDirectory "summary.json")

    Write-Host "`nMeasured summary (warmup excluded):"
    $summary | Format-Table -AutoSize | Out-Host
    Write-Host "Saved: $resultDirectory"
    Write-Host "`nAnnual candidate plan and result rows:"
    Get-Content -Encoding UTF8 (Join-Path $resultDirectory "year-candidate-run-01.txt") | Out-Host
}
finally {
    Pop-Location
}
