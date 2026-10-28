# Issue #38. Run once from the repository; uses local Docker PostgreSQL.
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$sqlFile = Join-Path $repositoryRoot "benchmarks/sql/0014_create_daily_revenue_materialized_view.sql"
$sql = Get-Content -LiteralPath $sqlFile -Raw -Encoding UTF8
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$logDirectory = Join-Path $repositoryRoot "benchmarks/results/medium/revenue-materialized-view"
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
$logFile = Join-Path $logDirectory "$stamp-setup.txt"

Push-Location $repositoryRoot
try {
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read the source commit." }
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $setupLines = @(
            $sql | docker compose exec -T postgres psql `
                -X -v ON_ERROR_STOP=1 -P pager=off `
                -U ecommerce_dev -d ecommerce_analytics_benchmark 2>&1 |
                ForEach-Object { $_.ToString() }
        )
        $code = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $savedPreference
    }
    @(
        "Issue: 38",
        "SourceCommit: $sourceCommit",
        "RecordedAtUtc: $([DateTime]::UtcNow.ToString('o'))",
        "SqlSha256: $((Get-FileHash -Algorithm SHA256 -LiteralPath $sqlFile).Hash)",
        "ExitCode: $code",
        ""
    ) + $setupLines | Set-Content -LiteralPath $logFile -Encoding UTF8
    $setupLines | Out-Host
    Write-Host "Saved: $logFile"
    if ($code -ne 0) { throw "Materialized view setup failed. Inspect the saved log before retrying." }
    Write-Host "PASS: Daily revenue materialized view created WITH NO DATA."
}
finally {
    Pop-Location
}
