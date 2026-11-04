param(
    [ValidateNotNullOrEmpty()]
    [string]$DatabaseUser = "ecommerce_dev"
)
$ErrorActionPreference = "Stop"
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$sourcePaths = [ordered]@{
    live = "benchmarks/sql/0023_pg_stat_revenue_live.sql"
    materialized = "benchmarks/sql/0024_pg_stat_revenue_materialized.sql"
    snapshot = "benchmarks/sql/0025_pg_stat_statements_snapshot.sql"
}
$sql = @{}
$hashes = [ordered]@{}
foreach ($name in $sourcePaths.Keys) {
    $path = Join-Path $root $sourcePaths[$name]
    $sql[$name] = Get-Content -LiteralPath $path -Raw -Encoding UTF8
    $hashes[$name] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
}
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$directory = Join-Path $root "benchmarks/results/medium/pg-stat-statements/$stamp-observation"
New-Item -ItemType Directory -Path $directory | Out-Null
$encoding = [Text.UTF8Encoding]::new($false)
$culture = [Globalization.CultureInfo]::InvariantCulture
$savedConsole = [Console]::OutputEncoding
$savedOutput = $OutputEncoding
$succeeded = $false
$resultsValidated = $false
$callsValidated = $false
$noResetOrRestart = $false
$sourceCommit = $null
$lastSqlExit = $null
$runRecords = @()
$deltas = @()
$expectedRevenue = @(
    22675606.92d, 21206376.16d, 23052707.18d, 22754946.58d,
    23202779.84d, 22322021.31d, 22566956.69d, 23500492.82d,
    22226808.19d, 22750319.44d, 22146092.52d, 23205820.28d
)
$expectedOrders = @(6624, 6302, 6716, 6740, 6881, 6517, 6679, 6800, 6515, 6758, 6538, 6925)

function Write-Json([string]$Name, $Value) {
    $json = ConvertTo-Json -InputObject $Value -Depth 10
    [IO.File]::WriteAllText((Join-Path $directory $Name), $json + "`n", $encoding)
}

function Invoke-ObservationSql([string]$Sql, [string]$Name) {
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $lines = @(
            $Sql | docker compose exec -T postgres psql -X -q -A -t `
                -v ON_ERROR_STOP=1 -P pager=off -U $DatabaseUser `
                -d ecommerce_analytics_benchmark 2>&1 |
                ForEach-Object { $_.ToString() }
        )
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    $script:lastSqlExit = $code
    $raw = ($lines -join "`n") + "`n"
    [IO.File]::WriteAllText((Join-Path $directory "$Name-console.txt"), $raw, $encoding)
    if ($code -ne 0) {
        $lines | Out-Host
        throw "SQL failed: $Name. Inspect its saved console log."
    }
    return [pscustomobject]@{ Lines = $lines; Text = $raw; ExitCode = $code }
}

function Get-Snapshot([string]$Name) {
    $response = Invoke-ObservationSql -Sql $sql.snapshot -Name $Name
    $record = ConvertFrom-Json -InputObject $response.Text -ErrorAction Stop
    Write-Json -Name "$Name.json" -Value $record
    return $record
}

function Assert-MonthlyResults($Response, [string]$Name) {
    $lines = @($Response.Lines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    if ($lines.Count -ne 12) { throw "$Name must return exactly 12 monthly rows." }
    $rows = @()
    for ($i = 0; $i -lt 12; $i++) {
        $fields = $lines[$i].Split('|')
        if ($fields.Count -ne 3) { throw "Unexpected result columns in $Name." }
        $date = "2025-{0:D2}-01" -f ($i + 1)
        $revenue = [decimal]::Parse($fields[1], [Globalization.NumberStyles]::Number, $culture)
        $orders = [long]::Parse($fields[2], $culture)
        if ($fields[0] -ne $date -or $revenue -ne $expectedRevenue[$i] -or $orders -ne $expectedOrders[$i]) {
            throw "Unexpected month/result in $Name at $date. Check the benchmark dataset or snapshot freshness."
        }
        $rows += [pscustomobject]@{ PeriodStart = $date; Revenue = $revenue; OrderCount = $orders }
    }
    Write-Json -Name "$Name-results.json" -Value $rows
    Write-Host "${Name}: 12 monthly rows match the recorded reference."
}

Push-Location $root
try {
    [Console]::OutputEncoding = $encoding
    $OutputEncoding = $encoding
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read source commit." }
    foreach ($name in $sourcePaths.Keys) {
        [IO.File]::WriteAllText((Join-Path $directory "$name-executed.sql"), $sql[$name], $encoding)
    }
    $before = Get-Snapshot -Name "before"
    if ($before.database -ne "ecommerce_analytics_benchmark" -or $before.track -eq "none" -or
        $before.dataset.orders -ne 100000 -or $before.dataset.orderItems -ne 300070) {
        throw "Expected enabled statistics and the existing 100000-order medium dataset."
    }

    for ($iteration = 1; $iteration -le 5; $iteration++) {
        $variants = @("live", "materialized")
        if ($iteration % 2 -eq 0) { $variants = @("materialized", "live") }
        foreach ($variant in $variants) {
            $name = "{0}-{1:D2}" -f $variant, $iteration
            $response = Invoke-ObservationSql -Sql $sql[$variant] -Name $name
            Assert-MonthlyResults -Response $response -Name $name
            $runRecords += [pscustomobject]@{ Variant = $variant; Iteration = $iteration; ExitCode = $response.ExitCode; ResultRows = 12 }
        }
    }
    $resultsValidated = $true
    $after = Get-Snapshot -Name "after"
    $noResetOrRestart = [string]$before.serverStartedAt -eq [string]$after.serverStartedAt -and
        [string]$before.statsInfo.statsReset -eq [string]$after.statsInfo.statsReset -and
        $before.statsInfo.dealloc -eq $after.statsInfo.dealloc
    if (-not $noResetOrRestart) { throw "Server restart, global reset or statistics deallocation detected during observation." }
    if ($before.dataset.orders -ne $after.dataset.orders -or $before.dataset.orderItems -ne $after.dataset.orderItems) {
        throw "Benchmark order/item counts changed during observation."
    }
    foreach ($variant in @("live", "materialized")) {
        $endEntries = @($after.entries | Where-Object { $_.variant -eq $variant })
        if ($endEntries.Count -ne 1) { throw "Expected one identifiable statistics entry for $variant." }
        $entry = $endEntries[0]
        $startEntries = @($before.entries | Where-Object { $_.queryId -eq $entry.queryId })
        if ($startEntries.Count -gt 1) { throw "Ambiguous baseline entry for $variant." }
        $baseline = $null
        if ($startEntries.Count -eq 1) {
            $baseline = $startEntries[0]
            if ([string]$baseline.statsSince -ne [string]$entry.statsSince) { throw "Target entry was reset during observation: $variant." }
        }
        $delta = @{}
        foreach ($field in @("calls", "rows", "totalExecMs", "sharedHits", "sharedReads", "tempReads", "tempWrites")) {
            $oldValue = 0d
            if ($null -ne $baseline) { $oldValue = [decimal]$baseline.$field }
            $delta[$field] = [decimal]$entry.$field - $oldValue
            if ($delta[$field] -lt 0) { throw "Counter decreased for ${variant}: $field." }
        }
        if ($delta.calls -ne 5 -or $delta.rows -ne 60) { throw "Expected 5 calls and 60 result rows for $variant; concurrent calls or tracking differences detected." }
        $deltas += [pscustomobject]@{
            Variant = $variant
            QueryId = $entry.queryId
            Calls = [long]$delta.calls
            ResultRows = [long]$delta.rows
            TotalExecMs = $delta.totalExecMs
            MeanExecMs = $delta.totalExecMs / $delta.calls
            SharedHits = [long]$delta.sharedHits
            SharedReads = [long]$delta.sharedReads
            TempReads = [long]$delta.tempReads
            TempWrites = [long]$delta.tempWrites
        }
    }
    $callsValidated = $true
    Write-Json -Name "counter-deltas.json" -Value $deltas
    $deltas | Format-Table Variant, Calls, ResultRows, TotalExecMs, MeanExecMs, SharedHits, SharedReads, TempReads, TempWrites -AutoSize | Out-Host
    $succeeded = $true
    Write-Host "PASS: Both variants returned matching results; 5 calls and 60 rows each; counter deltas saved without resetting statistics."
}
finally {
    [Console]::OutputEncoding = $savedConsole
    $OutputEncoding = $savedOutput
    Pop-Location
    $summary = [ordered]@{
        Issue = 44
        SourceCommit = $sourceCommit
        RecordedAtUtc = [DateTime]::UtcNow.ToString("o")
        Database = "ecommerce_analytics_benchmark"
        StartDate = "2025-01-01"
        EndDate = "2026-01-01"
        ExecutionsPerVariant = 5
        WarmupExcluded = $false
        LastSqlExitCode = $lastSqlExit
        AllResultsValidated = $resultsValidated
        CallsValidated = $callsValidated
        NoGlobalResetRestartOrDeallocationObserved = $noResetOrRestart
        RunSucceeded = $succeeded
        Runs = @($runRecords)
        CounterDeltas = @($deltas)
        SqlSha256 = $hashes
        RunnerSha256 = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash
    }
    Write-Json -Name "summary.json" -Value $summary
    Write-Host "Logs: $directory"
}
