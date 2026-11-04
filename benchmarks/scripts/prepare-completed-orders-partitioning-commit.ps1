param([string]$Run = "")
$ErrorActionPreference = "Stop"
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$resultsRoot = "benchmarks/results/medium/completed-orders-partitioning"
function Read-Json([string]$Path) {
    return Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
}
function Assert-Hash([string]$Path, [string]$Expected) {
    $actual = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
    if ([string]::IsNullOrWhiteSpace($Expected) -or $actual -ne $Expected) { throw "Source/hash mismatch: $Path" }
}
Push-Location $root
try {
    $branch = git branch --show-current
    if ($LASTEXITCODE -ne 0 -or $branch -ne "perf/completed-orders-partitioning") {
        throw "Use branch perf/completed-orders-partitioning."
    }
    if ([string]::IsNullOrWhiteSpace($Run)) {
        $latest = Get-ChildItem -LiteralPath $resultsRoot -Directory |
            Where-Object { $_.Name -match '^\d{8}T\d{9}Z$' } |
            Sort-Object Name -Descending | Select-Object -First 1
        if ($null -eq $latest) { throw "No partition experiment run directory was found." }
        $Run = $latest.Name
    }
    if ($Run -notmatch '^\d{8}T\d{9}Z$') { throw "Invalid run directory name." }
    $logs = "$resultsRoot/$Run"
    $summary = Read-Json "$logs/summary.json"
    $cleanup = Read-Json "$logs/cleanup.json"
    $validation = Read-Json "$logs/validation.json"
    if ($summary.Issue -ne 45 -or $summary.Database -ne "ecommerce_analytics_benchmark" -or
        $summary.ExitCode -ne 0 -or $summary.RunSucceeded -ne $true -or $summary.PruningValidated -ne $true) {
        throw "Latest experiment did not complete successfully. Inspect its summary and console log."
    }
    foreach ($check in @($cleanup, $summary.Cleanup)) {
        if ($check.experimentSchemaRemoved -ne $true -or $check.sourceOrders -ne 100000 -or $check.sourceOrderItems -ne 300070) {
            throw "Rollback/schema removal/source-count verification failed."
        }
    }
    if ($validation.copiesMatch -ne $true -or $validation.copiedRows -ne 80114 -or
        $validation.rangeChecksPassed -ne 4 -or $summary.Context.partitionedStorage.leafCount -ne 13) {
        throw "Copy/range validation failed."
    }
    $sqlPath = "benchmarks/sql/0026_completed_orders_partitioning_experiment.sql"
    $runnerPath = "benchmarks/scripts/measure-completed-orders-partitioning.ps1"
    Assert-Hash $sqlPath $summary.SqlSha256
    Assert-Hash "$logs/executed.sql" $summary.SqlSha256
    Assert-Hash $runnerPath $summary.RunnerSha256
    $plans = @($summary.Plans)
    $statistics = @($summary.MeasuredSummary)
    if ($plans.Count -ne 12 -or $statistics.Count -ne 4) { throw "Expected 12 plans and 4 measured summary rows." }
    $required = @("console.txt", "context.json", "plan-metrics.json", "measured-summary.json")
    foreach ($plan in $plans) { $required += "$($plan.Name)-plan.json" }
    foreach ($file in $required) {
        if (-not (Test-Path -LiteralPath "$logs/$file" -PathType Leaf)) { throw "Missing run artifact: $file" }
    }
    foreach ($scenario in @("month", "year")) {
        foreach ($variant in @("heap", "partitioned")) {
            $measured = @($plans | Where-Object { $_.Scenario -eq $scenario -and $_.Variant -eq $variant -and -not $_.Warmup })
            $warmup = @($plans | Where-Object { $_.Scenario -eq $scenario -and $_.Variant -eq $variant -and $_.Warmup })
            $row = @($statistics | Where-Object { $_.Scenario -eq $scenario -and $_.Variant -eq $variant })
            if ($measured.Count -ne 2 -or $warmup.Count -ne 1 -or $row.Count -ne 1 -or $row[0].Count -ne 2) {
                throw "Unexpected warmup/measurement counts for $scenario/$variant."
            }
            $mean = [math]::Round(($measured | Measure-Object -Property ExecutionMs -Average).Average, 3)
            if ([math]::Abs([double]$row[0].MeanMs - $mean) -gt 0.000001) { throw "Measured mean mismatch for $scenario/$variant." }
        }
    }
    $paths = @(
        $sqlPath,
        $runnerPath,
        "benchmarks/scripts/prepare-completed-orders-partitioning-commit.ps1",
        "$resultsRoot/README.md",
        $logs
    )
    $staged = @(git diff --cached --name-only)
    if ($LASTEXITCODE -ne 0) { throw "Cannot inspect staged paths." }
    foreach ($path in $staged) {
        $allowed = $false
        foreach ($selected in $paths) {
            if ($path -eq $selected -or $path.StartsWith($selected + "/", [StringComparison]::Ordinal)) { $allowed = $true; break }
        }
        if (-not $allowed) { throw "Review an unrelated staged path first: $path" }
    }
    git add -- $paths
    if ($LASTEXITCODE -ne 0) { throw "Could not stage selected files." }
    git diff --cached --check -- . ':(exclude)benchmarks/results/medium/completed-orders-partitioning/**/*.txt'
    if ($LASTEXITCODE -ne 0) { throw "Review staged whitespace errors." }
    $statistics | Format-Table -AutoSize | Out-Host
    git --no-pager diff --cached --stat
    if ($LASTEXITCODE -ne 0) { throw "Cannot display staged diff." }
    git status --short
    if ($LASTEXITCODE -ne 0) { throw "Cannot read repository status." }
    Write-Host "Verified run: $Run"
    Write-Host "PASS: Rollback, saved results and source hashes verified; issue #45 files staged. No SQL rerun."
}
finally { Pop-Location }
