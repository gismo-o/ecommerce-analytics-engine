# Issue #35. Run once after collecting the before-index measurements.
# Creates only the experimental index in ecommerce_analytics_benchmark.
# The rollback SQL is a separate, explicit operation.

$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$resultDirectory = Join-Path $repositoryRoot `
    "benchmarks/results/medium/revenue-date-index"

$createSql = Get-Content -Raw -Encoding UTF8 -ErrorAction Stop `
    (Join-Path $repositoryRoot "benchmarks/sql/0010_create_revenue_date_index.sql")
$inventorySql = Get-Content -Raw -Encoding UTF8 -ErrorAction Stop `
    (Join-Path $repositoryRoot "benchmarks/sql/0008_revenue_index_inventory.sql")
$baselineSql = Get-Content -Raw -Encoding UTF8 -ErrorAction Stop `
    (Join-Path $repositoryRoot "benchmarks/sql/0009_revenue_api_date_baseline.sql")

New-Item -ItemType Directory -Force $resultDirectory | Out-Null

$plannedFiles = @("index-created.txt", "indexes-after.txt")
foreach ($round in @("warmup", "run-01", "run-02")) {
    foreach ($period in @("month", "year")) {
        $plannedFiles += "after-$period-$round.txt"
    }
}

foreach ($file in $plannedFiles) {
    if (Test-Path (Join-Path $resultDirectory $file)) {
        throw "Existing result would be overwritten: $file. Preserve the previous run before repeating this script."
    }
}

function Invoke-BenchmarkSql {
    param(
        [Parameter(Mandatory = $true)][string]$Sql,
        [Parameter(Mandatory = $true)][string]$OutputFile,
        [string[]]$PsqlOptions = @()
    )

    $output = @(
        $Sql |
            docker compose exec -T postgres psql `
                -X -v ON_ERROR_STOP=1 -P pager=off `
                @PsqlOptions `
                -U ecommerce_dev -d ecommerce_analytics_benchmark
    )

    $sqlExitCode = $LASTEXITCODE
    $output | Set-Content -Encoding UTF8 -Path $OutputFile

    if ($sqlExitCode -ne 0) {
        $output | Out-Host
        throw "SQL failed. Output file: $OutputFile"
    }

    return $output
}

Push-Location $repositoryRoot
try {
    Write-Host "Creating the benchmark index..."
    $creationOutput = Invoke-BenchmarkSql -Sql $createSql `
        -OutputFile (Join-Path $resultDirectory "index-created.txt")
    $creationOutput | Out-Host

    $inventoryOutput = Invoke-BenchmarkSql -Sql $inventorySql `
        -OutputFile (Join-Path $resultDirectory "indexes-after.txt") `
        -PsqlOptions @("-x")

    $scenarios = @(
        @{ Name = "month"; EndDate = "2025-02-01" }
        @{ Name = "year"; EndDate = "2026-01-01" }
    )

    foreach ($round in @("warmup", "run-01", "run-02")) {
        foreach ($scenario in $scenarios) {
            $name = "after-$($scenario.Name)-$round"
            $output = Invoke-BenchmarkSql -Sql $baselineSql `
                -OutputFile (Join-Path $resultDirectory "$name.txt") `
                -PsqlOptions @(
                    "-v", "start_date=2025-01-01",
                    "-v", "end_date=$($scenario.EndDate)"
                )

            Write-Host "`n$name"
            $output | Select-String -Pattern `
                "Execution Time:|Sort Method:|Scan|Batches:|Index Cond:|Heap Fetches:"
        }
    }

    Write-Host "`nSaved: $resultDirectory"
    Write-Host "The experimental index remains installed in the benchmark database."
}
finally {
    Pop-Location
}
