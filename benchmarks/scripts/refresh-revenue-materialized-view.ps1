# Issue #38. Fill once, refresh once, then compare stored/live daily results.
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$refreshFile = Join-Path $repositoryRoot "benchmarks/sql/0015_refresh_daily_revenue_materialized_view.sql"
$validationFile = Join-Path $repositoryRoot "benchmarks/sql/0016_validate_daily_revenue_materialized_view.sql"
foreach ($file in @($refreshFile, $validationFile)) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing SQL file: $file" }
}
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$logDirectory = Join-Path $repositoryRoot "benchmarks/results/medium/revenue-materialized-view/$stamp-refresh"
New-Item -ItemType Directory -Path $logDirectory | Out-Null

function Invoke-BenchmarkSql {
    param([string]$SqlFile, [string]$Label)
    $sql = Get-Content -LiteralPath $SqlFile -Raw -Encoding UTF8
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $lines = @(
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
        "Label: $Label",
        "ExitCode: $code",
        "SqlSha256: $((Get-FileHash -Algorithm SHA256 -LiteralPath $SqlFile).Hash)",
        ""
    ) + $lines | Set-Content -LiteralPath (Join-Path $logDirectory "$Label.txt") -Encoding UTF8
    $lines | Out-Host
    if ($code -ne 0) { throw "$Label failed. Inspect logs: $logDirectory" }
    return [pscustomobject]@{ Lines = $lines; ExitCode = $code }
}

$measurements = @()
$validationPassed = $false
Push-Location $repositoryRoot
try {
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read source commit." }
    foreach ($label in @("refresh-01", "refresh-02")) {
        Write-Host "`n$label"
        $result = Invoke-BenchmarkSql -SqlFile $refreshFile -Label $label
        $match = [regex]::Match(($result.Lines -join "`n"), 'REFRESH_MEASUREMENT\s+(\{[^\r\n]*\})')
        if (-not $match.Success) { throw "Refresh timing was not found: $label" }
        $measurement = $match.Groups[1].Value | ConvertFrom-Json
        $measurements += [pscustomobject]@{
            Run = $label
            Phase = [string]$measurement.phase
            ElapsedMs = $measurement.elapsedMs
            WorkMem = [string]$measurement.workMem
        }
    }
    Write-Host "`nComparing the populated view with live data..."
    $validation = Invoke-BenchmarkSql -SqlFile $validationFile -Label "daily-validation"
    $validationPassed = $true
}
finally {
    Pop-Location
    [ordered]@{
        SourceCommit = $sourceCommit
        RecordedAtUtc = [DateTime]::UtcNow.ToString("o")
        TimingScope = "Server-side REFRESH only; excludes COMMIT, ANALYZE, client and validation time."
        RefreshSqlSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $refreshFile).Hash
        ValidationSqlSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $validationFile).Hash
        Measurements = $measurements
        DailyValidationPassed = $validationPassed
    } | ConvertTo-Json -Depth 5 | Set-Content -Encoding UTF8 `
        -LiteralPath (Join-Path $logDirectory "summary.json")
    Write-Host "Saved: $logDirectory"
}

$measurements | Format-Table -AutoSize | Out-Host
Write-Host "PASS: Refresh measurements saved and daily source/view results match."
