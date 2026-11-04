param(
    [ValidateNotNullOrEmpty()]
    [string]$DatabaseUser = "ecommerce_dev"
)
$ErrorActionPreference = "Stop"
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$sqlPath = Join-Path $root "benchmarks/sql/0021_pg_stat_statements_preflight.sql"
$sql = Get-Content -LiteralPath $sqlPath -Raw -Encoding UTF8 -ErrorAction Stop
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$directory = Join-Path $root "benchmarks/results/medium/pg-stat-statements/$stamp-preflight"
New-Item -ItemType Directory -Path $directory | Out-Null
$encoding = [Text.UTF8Encoding]::new($false)
$savedConsole = [Console]::OutputEncoding
$savedOutput = $OutputEncoding
$exitCode = $null
$succeeded = $false
$sourceCommit = $null
Push-Location $root
try {
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read source commit." }
    [Console]::OutputEncoding = $encoding
    $OutputEncoding = $encoding
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $lines = @(
            $sql | docker compose exec -T postgres psql -X -q -A -t `
                -v ON_ERROR_STOP=1 -P pager=off -U $DatabaseUser `
                -d ecommerce_analytics_benchmark 2>&1 |
                ForEach-Object { $_.ToString() }
        )
        $exitCode = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    $raw = ($lines -join "`n") + "`n"
    [IO.File]::WriteAllText((Join-Path $directory "preflight-console.txt"), $raw, $encoding)
    if ($exitCode -ne 0) {
        $lines | Out-Host
        throw "Preflight failed. Inspect preflight-console.txt."
    }
    $snapshot = ConvertFrom-Json -InputObject $raw -ErrorAction Stop
    if ($snapshot.database -ne "ecommerce_analytics_benchmark") {
        throw "Unexpected database in preflight output."
    }
    $json = ConvertTo-Json -InputObject $snapshot -Depth 8
    [IO.File]::WriteAllText((Join-Path $directory "preflight.json"), $json + "`n", $encoding)
    $snapshot | Select-Object database, currentUser, isSuperuser, extensionAvailable, `
        availableVersion, sharedPreloadLibraries, computeQueryId, installedExtension |
        Format-List | Out-Host
    $snapshot.settings | Format-Table name, setting, unit, pendingRestart -AutoSize | Out-Host
    $succeeded = $true
    Write-Host "PASS: Read-only preflight saved. No settings or extensions changed."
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
        ExitCode = $exitCode
        RunSucceeded = $succeeded
        SqlSha256 = (Get-FileHash -LiteralPath $sqlPath -Algorithm SHA256).Hash
        RunnerSha256 = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash
    } | ConvertTo-Json -Depth 6
    [IO.File]::WriteAllText((Join-Path $directory "summary.json"), $summary + "`n", $encoding)
    Write-Host "Logs: $directory"
}
