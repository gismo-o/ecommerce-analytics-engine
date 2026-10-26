param(
    [ValidateSet("Development", "Tests", "Benchmark")]
    [string[]]$Targets = @("Development", "Tests")
)

# Issue #37. Store this file in the repository's scripts directory.
# Uses the already built Release migration runner. No credentials are logged.
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path $PSScriptRoot -Parent
$migrationFile = Join-Path $repositoryRoot `
    "database/migrations/0003_add_completed_orders_date_index.sql"
$runnerFile = Join-Path $repositoryRoot `
    "src/ECommerceAnalytics.Migrations/bin/Release/net10.0/ECommerceAnalytics.Migrations.dll"

if (-not (Test-Path -PathType Leaf $migrationFile)) {
    throw "Missing migration file: $migrationFile"
}
if (-not (Test-Path -PathType Leaf $runnerFile)) {
    throw "Build src/ECommerceAnalytics.Migrations with -c Release first."
}
if ((Get-Item $migrationFile).LastWriteTimeUtc -gt (Get-Item $runnerFile).LastWriteTimeUtc) {
    throw "Migration SQL is newer than the runner. Rebuild with -c Release."
}

[string]$baseConnection = @(
    $env:ConnectionStrings__AnalyticsBenchmarkDb,
    $env:ConnectionStrings__AnalyticsTestDb,
    $env:ConnectionStrings__AnalyticsDb
) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -First 1

if ([string]::IsNullOrWhiteSpace($baseConnection)) {
    throw "Use a terminal with an Analytics database connection variable defined."
}

$databaseNames = @{
    Development = "ecommerce_analytics"
    Tests = "ecommerce_analytics_tests"
    Benchmark = "ecommerce_analytics_benchmark"
}
$dropFile = Join-Path $repositoryRoot "benchmarks/sql/0011_drop_revenue_date_index.sql"
if ($Targets -contains "Benchmark" -and -not (Test-Path -PathType Leaf $dropFile)) {
    throw "Missing benchmark index rollback SQL: $dropFile"
}
$resourceName = "Migrations.0003_add_completed_orders_date_index.sql"
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$logDirectory = Join-Path $repositoryRoot `
    "docs/verification/revenue-date-index-migration/$stamp"
New-Item -ItemType Directory -Path $logDirectory | Out-Null

function Invoke-MigrationRunner {
    param([string]$LogFile, [string[]]$RunnerOptions = @())

    # --check deliberately returns 2 and writes to stderr when scripts are pending.
    # Handle that exit code explicitly instead of treating it as a PowerShell failure.
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $lines = @(
            dotnet run --project src/ECommerceAnalytics.Migrations `
                -c Release --no-build -- @RunnerOptions 2>&1 |
                ForEach-Object { $_.ToString() }
        )
        $code = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $savedPreference
    }

    $lines | Set-Content -Encoding UTF8 -Path $LogFile
    $lines | Out-Host
    return [pscustomobject]@{ Code = $code; Lines = $lines }
}

$previousConnection = $env:ConnectionStrings__AnalyticsDb
$results = @()
Push-Location $repositoryRoot
try {
    foreach ($target in $Targets) {
        $database = $databaseNames[$target]
        $settings = [System.Data.Common.DbConnectionStringBuilder]::new()
        # Call the .NET setters directly to avoid PowerShell property-adapter
        # conversion of a wrapped pipeline value on Windows PowerShell.
        $settings.set_ConnectionString([string]$baseConnection)
        $settings.set_Item("Database", [string]$database)
        $env:ConnectionStrings__AnalyticsDb = $settings.get_ConnectionString()

        Write-Host "`nTarget: $database"
        $before = Invoke-MigrationRunner `
            -LogFile (Join-Path $logDirectory "$target-before.txt") `
            -RunnerOptions @("--check")

        if ($before.Code -notin @(0, 2)) {
            throw "Migration pre-check failed: $database"
        }
        if ($before.Code -eq 0) {
            Write-Host "No pending scripts. Index/journal inspection is still required."
            $results += [pscustomobject]@{
                Database = $database; Before = 0; Applied = $false; After = 0
            }
            continue
        }
        if (($before.Lines -join "`n") -notmatch [regex]::Escape($resourceName)) {
            throw "Expected migration resource was not listed: $resourceName"
        }

        if ($target -eq "Benchmark") {
            # This database still contains the unjournaled experimental index.
            # Its existing SQL rollback guards the exact benchmark database.
            Write-Host "Removing the experimental benchmark index before DbUp recreates it."
            $dropSql = Get-Content -LiteralPath $dropFile -Raw -Encoding UTF8
            $savedPreference = $ErrorActionPreference
            try {
                $ErrorActionPreference = "Continue"
                $dropLines = @(
                    $dropSql | docker compose exec -T postgres psql `
                        -X -v ON_ERROR_STOP=1 -P pager=off `
                        -U ecommerce_dev -d ecommerce_analytics_benchmark 2>&1 |
                        ForEach-Object { $_.ToString() }
                )
                $dropCode = $LASTEXITCODE
            }
            finally {
                $ErrorActionPreference = $savedPreference
            }
            $dropLines | Set-Content -Encoding UTF8 `
                -Path (Join-Path $logDirectory "Benchmark-remove-experimental-index.txt")
            $dropLines | Out-Host
            if ($dropCode -ne 0) {
                throw "Benchmark index rollback failed. Migration was not started."
            }
        }

        $apply = Invoke-MigrationRunner `
            -LogFile (Join-Path $logDirectory "$target-apply.txt")
        if ($apply.Code -ne 0) {
            throw "Migration application failed: $database"
        }

        $after = Invoke-MigrationRunner `
            -LogFile (Join-Path $logDirectory "$target-after.txt") `
            -RunnerOptions @("--check")
        if ($after.Code -ne 0) {
            throw "Migration post-check failed: $database"
        }

        $results += [pscustomobject]@{
            Database = $database; Before = $before.Code; Applied = $true; After = $after.Code
        }
    }
}
finally {
    $env:ConnectionStrings__AnalyticsDb = $previousConnection
    Pop-Location
    [ordered]@{
        RecordedAtUtc = [DateTime]::UtcNow.ToString("o")
        MigrationResource = $resourceName
        SqlSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $migrationFile).Hash
        RunnerSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $runnerFile).Hash
        Results = $results
    } | ConvertTo-Json -Depth 5 | Set-Content -Encoding UTF8 `
        (Join-Path $logDirectory "summary.json")
    Write-Host "`nLogs: $logDirectory"
}

$results | Format-Table -AutoSize | Out-Host
