param(
    [ValidatePattern('^\d{8}T\d{9}Z-preflight$')]
    [string]$PreflightRun = "20261104T202838710Z-preflight",
    [ValidatePattern('^\d{8}T\d{9}Z-setup$')]
    [string]$SetupRun = "20261104T203645711Z-setup",
    [ValidatePattern('^\d{8}T\d{9}Z-observation$')]
    [string]$ObservationRun = "20261104T204356464Z-observation"
)
$ErrorActionPreference = "Stop"
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$resultsRoot = "benchmarks/results/medium/pg-stat-statements"
function Read-RunSummary([string]$Run) {
    $path = Join-Path $root "$resultsRoot/$Run/summary.json"
    $record = Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($record.Issue -ne 44 -or $record.Database -ne "ecommerce_analytics_benchmark" -or $record.RunSucceeded -ne $true) {
        throw "Expected a successful issue #44 benchmark run: $Run"
    }
    return $record
}
function Assert-SourceHash([string]$RelativePath, [string]$Expected) {
    $actual = (Get-FileHash -LiteralPath (Join-Path $root $RelativePath) -Algorithm SHA256).Hash
    if ([string]::IsNullOrWhiteSpace($Expected) -or $actual -ne $Expected) {
        throw "Source changed after verification: $RelativePath"
    }
}
Push-Location $root
try {
    $branch = git branch --show-current
    if ($LASTEXITCODE -ne 0 -or $branch -ne "feat/pg-stat-statements") { throw "Use branch feat/pg-stat-statements." }
    $preflight = Read-RunSummary $PreflightRun
    $setup = Read-RunSummary $SetupRun
    $observation = Read-RunSummary $ObservationRun
    if ($preflight.ExitCode -ne 0 -or $setup.ComposeExitCode -ne 0 -or $setup.SetupExitCode -ne 0 -or
        $setup.OrderItemCountsUnchanged -ne $true) { throw "Preflight/setup checks did not pass." }
    if ($observation.LastSqlExitCode -ne 0 -or $observation.ExecutionsPerVariant -ne 5 -or
        $observation.AllResultsValidated -ne $true -or $observation.CallsValidated -ne $true -or
        $observation.NoGlobalResetRestartOrDeallocationObserved -ne $true) { throw "Observation checks did not pass." }
    $runs = @($observation.Runs)
    $deltas = @($observation.CounterDeltas)
    if ($runs.Count -ne 10 -or $deltas.Count -ne 2) { throw "Expected 10 executions and 2 counter-delta rows." }
    $savedDeltaPath = Join-Path $root "$resultsRoot/$ObservationRun/counter-deltas.json"
    $parsedDeltas = Get-Content -LiteralPath $savedDeltaPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $savedDeltas = @($parsedDeltas)
    foreach ($variant in @("live", "materialized")) {
        $variantRuns = @($runs | Where-Object { $_.Variant -eq $variant })
        $delta = @($deltas | Where-Object { $_.Variant -eq $variant })
        $savedDelta = @($savedDeltas | Where-Object { $_.Variant -eq $variant })
        if ($variantRuns.Count -ne 5 -or $delta.Count -ne 1 -or $savedDelta.Count -ne 1 -or
            $delta[0].Calls -ne 5 -or $delta[0].ResultRows -ne 60 -or
            $savedDelta[0].Calls -ne 5 -or $savedDelta[0].ResultRows -ne 60) {
            throw "Expected 5 calls and 60 rows in both saved reports for $variant."
        }
        foreach ($run in $variantRuns) {
            if ($run.ExitCode -ne 0 -or $run.ResultRows -ne 12) { throw "A workload execution failed: $variant" }
        }
    }
    Assert-SourceHash "benchmarks/sql/0021_pg_stat_statements_preflight.sql" $preflight.SqlSha256
    Assert-SourceHash "benchmarks/scripts/check-pg-stat-statements.ps1" $preflight.RunnerSha256
    Assert-SourceHash "benchmarks/sql/0021_pg_stat_statements_preflight.sql" $setup.PreflightSqlSha256
    Assert-SourceHash "benchmarks/sql/0022_enable_pg_stat_statements.sql" $setup.SqlSha256
    Assert-SourceHash "benchmarks/scripts/enable-pg-stat-statements.ps1" $setup.RunnerSha256
    Assert-SourceHash "compose.yaml" $setup.ComposeSha256
    Assert-SourceHash "benchmarks/sql/0023_pg_stat_revenue_live.sql" $observation.SqlSha256.live
    Assert-SourceHash "benchmarks/sql/0024_pg_stat_revenue_materialized.sql" $observation.SqlSha256.materialized
    Assert-SourceHash "benchmarks/sql/0025_pg_stat_statements_snapshot.sql" $observation.SqlSha256.snapshot
    Assert-SourceHash "benchmarks/scripts/observe-pg-stat-statements.ps1" $observation.RunnerSha256
    $paths = @(
        "compose.yaml",
        "benchmarks/config/compose-before-pg-stat-statements.yaml",
        "benchmarks/sql/0021_pg_stat_statements_preflight.sql",
        "benchmarks/sql/0022_enable_pg_stat_statements.sql",
        "benchmarks/sql/0023_pg_stat_revenue_live.sql",
        "benchmarks/sql/0024_pg_stat_revenue_materialized.sql",
        "benchmarks/sql/0025_pg_stat_statements_snapshot.sql",
        "benchmarks/scripts/check-pg-stat-statements.ps1",
        "benchmarks/scripts/enable-pg-stat-statements.ps1",
        "benchmarks/scripts/observe-pg-stat-statements.ps1",
        "benchmarks/scripts/prepare-pg-stat-statements-commit.ps1",
        "$resultsRoot/README.md",
        "$resultsRoot/$PreflightRun",
        "$resultsRoot/$SetupRun",
        "$resultsRoot/$ObservationRun"
    )
    $staged = @(git diff --cached --name-only)
    if ($LASTEXITCODE -ne 0) { throw "Cannot inspect staged paths." }
    foreach ($path in $staged) {
        $allowed = $false
        foreach ($selected in $paths) {
            if ($path -eq $selected -or $path.StartsWith($selected + "/", [StringComparison]::Ordinal)) { $allowed = $true; break }
        }
        if (-not $allowed) { throw "Review an unrelated staged path before committing: $path" }
    }
    git add -- $paths
    if ($LASTEXITCODE -ne 0) { throw "Could not stage selected files." }
    # Preserve native console output; whitespace checks still cover all source/JSON/YAML/Markdown files.
    git diff --cached --check -- . ':(exclude)benchmarks/results/medium/pg-stat-statements/**/*.txt'
    if ($LASTEXITCODE -ne 0) { throw "Review staged whitespace errors." }
    $deltas | Format-Table Variant, Calls, ResultRows, TotalExecMs, MeanExecMs -AutoSize | Out-Host
    git --no-pager diff --cached --stat
    if ($LASTEXITCODE -ne 0) { throw "Cannot display staged diff." }
    git status --short
    if ($LASTEXITCODE -ne 0) { throw "Cannot read repository status." }
    Write-Host "PASS: Saved runs and source hashes verified; issue #44 files staged. No workloads rerun."
}
finally { Pop-Location }
