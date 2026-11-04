param(
    [ValidateNotNullOrEmpty()]
    [string]$DatabaseUser = "ecommerce_dev"
)
$ErrorActionPreference = "Stop"
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$sqlPath = Join-Path $root "benchmarks/sql/0022_enable_pg_stat_statements.sql"
$preflightPath = Join-Path $root "benchmarks/sql/0021_pg_stat_statements_preflight.sql"
$composePath = Join-Path $root "compose.yaml"
$referencePath = Join-Path $root "benchmarks/config/compose-before-pg-stat-statements.yaml"
$encoding = [Text.UTF8Encoding]::new($false)
function Normalize-Text([string]$Value) { return $Value.Replace("`r`n", "`n").TrimEnd([char[]]"`r`n") + "`n" }
$reference = Normalize-Text (Get-Content -LiteralPath $referencePath -Raw -Encoding UTF8)
$original = Get-Content -LiteralPath $composePath -Raw -Encoding UTF8
$current = Normalize-Text $original
$target = $reference.Replace("    image: postgres:18`n", "    image: postgres:18`n    command:`n      - postgres`n      - -c`n      - shared_preload_libraries=pg_stat_statements`n")
if ($target -eq $reference) { throw "The Compose reference is unexpected." }
if ($current -ne $reference -and $current -ne $target) {
    throw "compose.yaml has other changes. Review it before applying this setup. No changes made."
}
$sql = Get-Content -LiteralPath $sqlPath -Raw -Encoding UTF8
$preflightSql = Get-Content -LiteralPath $preflightPath -Raw -Encoding UTF8
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$directory = Join-Path $root "benchmarks/results/medium/pg-stat-statements/$stamp-setup"
New-Item -ItemType Directory -Path $directory | Out-Null
$inventorySql = @'
BEGIN READ ONLY;
SET LOCAL statement_timeout = '15s';
SELECT json_build_object(
    'orders', (SELECT COUNT(*) FROM analytics.orders),
    'orderItems', (SELECT COUNT(*) FROM analytics.order_items)
);
ROLLBACK;
'@
$savedConsole = [Console]::OutputEncoding
$savedOutput = $OutputEncoding
$succeeded = $false
$composeChanged = $false
$serverRestarted = $null
$composeExit = $null
$setupExit = $null
$inventoryMatched = $false
$sourceCommit = $null

function Invoke-SetupSql([string]$Sql, [string]$Name) {
    [IO.File]::WriteAllText((Join-Path $directory "$Name.sql"), (Normalize-Text $Sql), $encoding)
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
    $raw = ($lines -join "`n") + "`n"
    [IO.File]::WriteAllText((Join-Path $directory "$Name-console.txt"), $raw, $encoding)
    if ($Name -eq "extension-setup") { $script:setupExit = $code }
    if ($code -ne 0) {
        $lines | Out-Host
        throw "SQL failed: $Name. Inspect the saved console log."
    }
    $record = ConvertFrom-Json -InputObject $raw -ErrorAction Stop
    $json = ConvertTo-Json -InputObject $record -Depth 10
    [IO.File]::WriteAllText((Join-Path $directory "$Name.json"), $json + "`n", $encoding)
    return $record
}

Push-Location $root
try {
    [Console]::OutputEncoding = $encoding
    $OutputEncoding = $encoding
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read source commit." }
    docker compose config --quiet
    if ($LASTEXITCODE -ne 0) { throw "Current Compose configuration is invalid." }
    $before = Invoke-SetupSql -Sql $preflightSql -Name "before-preflight"
    if ($before.database -ne "ecommerce_analytics_benchmark" -or -not $before.extensionAvailable) {
        throw "The extension is not available in the expected benchmark database."
    }
    $libraries = ([string]$before.sharedPreloadLibraries).Trim()
    if ($libraries -ne "" -and $libraries -ne "pg_stat_statements") {
        throw "Other preload libraries are active; preserve them in a reviewed Compose change first."
    }
    if ($before.computeQueryId -notin @("auto", "on")) { throw "compute_query_id must be auto or on." }
    $inventoryBefore = Invoke-SetupSql -Sql $inventorySql -Name "inventory-before"
    [IO.File]::WriteAllText((Join-Path $directory "compose-before.yaml"), $original, $encoding)
    if ($current -ne $target) {
        [IO.File]::WriteAllText($composePath, $target, $encoding)
        $composeChanged = $true
    }
    docker compose config --quiet
    if ($LASTEXITCODE -ne 0) { throw "Updated Compose configuration is invalid; inspect compose.yaml." }
    Write-Host "Starting PostgreSQL with pg_stat_statements preload; existing data volume is retained."
    docker compose up -d --wait --no-deps --pull never postgres
    $composeExit = $LASTEXITCODE
    if ($composeExit -ne 0) { throw "PostgreSQL startup failed. Inspect docker compose logs postgres." }
    $setup = Invoke-SetupSql -Sql $sql -Name "extension-setup"
    if ($setup.database -ne "ecommerce_analytics_benchmark" -or
        [string]::IsNullOrWhiteSpace([string]$setup.extensionVersion) -or
        $setup.sharedPreloadLibraries -ne "pg_stat_statements" -or
        $setup.track -eq "none") {
        throw "The extension is not ready for query observation. Inspect extension-setup.json."
    }
    $serverRestarted = [string]$before.serverStartedAt -ne [string]$setup.serverStartedAt
    $inventoryAfter = Invoke-SetupSql -Sql $inventorySql -Name "inventory-after"
    $inventoryMatched = $inventoryBefore.orders -eq $inventoryAfter.orders -and
        $inventoryBefore.orderItems -eq $inventoryAfter.orderItems
    if (-not $inventoryMatched) { throw "Order/item counts changed during setup. Inspect inventory logs." }
    $setup | Format-List | Out-Host
    $inventoryAfter | Format-List | Out-Host
    $succeeded = $true
    Write-Host "PASS: pg_stat_statements is readable in the benchmark database; order/item counts unchanged."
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
        ComposeChanged = $composeChanged
        ComposeExitCode = $composeExit
        SetupExitCode = $setupExit
        ServerRestarted = $serverRestarted
        OrderItemCountsUnchanged = $inventoryMatched
        RunSucceeded = $succeeded
        SqlSha256 = (Get-FileHash -LiteralPath $sqlPath -Algorithm SHA256).Hash
        PreflightSqlSha256 = (Get-FileHash -LiteralPath $preflightPath -Algorithm SHA256).Hash
        RunnerSha256 = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash
        ComposeSha256 = (Get-FileHash -LiteralPath $composePath -Algorithm SHA256).Hash
    } | ConvertTo-Json -Depth 6
    [IO.File]::WriteAllText((Join-Path $directory "summary.json"), $summary + "`n", $encoding)
    Write-Host "Logs: $directory"
}
