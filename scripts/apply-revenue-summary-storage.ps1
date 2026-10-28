param(
    [ValidateSet("Development", "Tests", "Benchmark")]
    [string[]]$Targets = @("Development", "Tests", "Benchmark"),
    [switch]$UseComposeConnection
)

# Issue #40. Apply the built migration and inspect the three local databases.
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path $PSScriptRoot -Parent
$migrationFile = Join-Path $repositoryRoot "database/migrations/0004_create_revenue_summary.sql"
$verificationFile = Join-Path $repositoryRoot "database/verification/0004_revenue_summary_storage.sql"
$preflightFile = Join-Path $repositoryRoot "database/verification/0004_revenue_summary_preflight.sql"
$dropFile = Join-Path $repositoryRoot "benchmarks/sql/0020_drop_daily_revenue_materialized_view.sql"
$runnerFile = Join-Path $repositoryRoot "src/ECommerceAnalytics.Migrations/bin/Release/net10.0/ECommerceAnalytics.Migrations.dll"
foreach ($file in @($migrationFile, $verificationFile, $preflightFile, $dropFile, $runnerFile)) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing required file: $file" }
}
if ((Get-Item -LiteralPath $migrationFile).LastWriteTimeUtc -gt (Get-Item -LiteralPath $runnerFile).LastWriteTimeUtc) {
    throw "Rebuild src/ECommerceAnalytics.Migrations with -c Release first."
}

[string]$baseConnection = @(
    $env:ConnectionStrings__AnalyticsDb,
    $env:ConnectionStrings__AnalyticsBenchmarkDb,
    $env:ConnectionStrings__AnalyticsTestDb
) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -First 1

if ($UseComposeConnection) {
    # Capture resolved local configuration; never print it or its password.
    $composeEncoding = [Console]::OutputEncoding
    Push-Location $repositoryRoot
    try {
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        $composeLines = @(docker compose config --format json)
        if ($LASTEXITCODE -ne 0) { throw "Compose configuration failed." }
        $composeSettings = ($composeLines -join "`n") | ConvertFrom-Json -ErrorAction Stop
        $postgresSettings = $composeSettings.services.postgres.environment
        $portLines = @(docker compose port postgres 5432)
        if ($LASTEXITCODE -ne 0 -or $portLines.Count -eq 0) { throw "PostgreSQL port is unavailable." }
        $portMatch = [regex]::Match([string]$portLines[0], ':(\d+)\s*$')
        if (-not $portMatch.Success) { throw "Cannot read the published PostgreSQL port." }
        if ([string]::IsNullOrWhiteSpace([string]$postgresSettings.POSTGRES_USER) -or
            [string]::IsNullOrWhiteSpace([string]$postgresSettings.POSTGRES_PASSWORD)) {
            throw "PostgreSQL credentials are missing from Compose."
        }
        $localSettings = [System.Data.Common.DbConnectionStringBuilder]::new()
        $localSettings.set_Item("Host", [string]"127.0.0.1")
        $localSettings.set_Item("Port", [string]$portMatch.Groups[1].Value)
        $localSettings.set_Item("Database", [string]"ecommerce_analytics")
        $localSettings.set_Item("Username", [string]$postgresSettings.POSTGRES_USER)
        $localSettings.set_Item("Password", [string]$postgresSettings.POSTGRES_PASSWORD)
        $baseConnection = $localSettings.get_ConnectionString()
        # Explicit Compose mode repairs the current terminal's local connection.
        # Later per-database overrides are restored to this valid base value.
        $env:ConnectionStrings__AnalyticsDb = [string]$baseConnection
    }
    catch {
        # Avoid exposing resolved configuration in JSON/parser exceptions.
        throw "Cannot construct the local Compose connection. Check Docker Desktop, PostgreSQL and compose.yaml."
    }
    finally {
        [Console]::OutputEncoding = $composeEncoding
        Pop-Location
    }
}

if ([string]::IsNullOrWhiteSpace($baseConnection)) {
    $enteredConnection = Read-Host "Enter your working local PostgreSQL connection string" -AsSecureString
    $baseConnection = [System.Net.NetworkCredential]::new("", $enteredConnection).Password
}
if ([string]::IsNullOrWhiteSpace($baseConnection)) { throw "An Analytics connection string is required." }

$databases = @{
    Development = "ecommerce_analytics"
    Tests = "ecommerce_analytics_tests"
    Benchmark = "ecommerce_analytics_benchmark"
}
$resourceName = "Migrations.0004_create_revenue_summary.sql"
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$logDirectory = Join-Path $repositoryRoot "docs/verification/revenue-summary-storage/$stamp"
New-Item -ItemType Directory -Path $logDirectory | Out-Null

function Invoke-StorageRunner {
    param([string]$LogName, [string[]]$RunnerOptions = @())
    $savedPreference = $ErrorActionPreference
    try {
        # --check reports pending scripts with exit code 2 and stderr output.
        $ErrorActionPreference = "Continue"
        $lines = @(
            dotnet $runnerFile @RunnerOptions 2>&1 |
                ForEach-Object { $_.ToString() }
        )
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    $lines | Set-Content -LiteralPath (Join-Path $logDirectory "$LogName.txt") -Encoding UTF8
    $lines | Out-Host
    return [pscustomobject]@{ Code = $code; Lines = $lines }
}

function Invoke-StorageSql {
    param([string]$SqlFile, [string]$Database, [string]$LogName, [switch]$Quiet)
    $sql = Get-Content -LiteralPath $SqlFile -Raw -Encoding UTF8
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $formatOptions = if ($Quiet) { @("-q", "-A", "-t") } else { @() }
        $lines = @(
            $sql | docker compose exec -T postgres psql `
                -X -v ON_ERROR_STOP=1 -P pager=off @formatOptions `
                -U ecommerce_dev -d $Database 2>&1 |
                ForEach-Object { $_.ToString() }
        )
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    $lines | Set-Content -LiteralPath (Join-Path $logDirectory "$LogName.txt") -Encoding UTF8
    if (-not $Quiet -or $code -ne 0) { $lines | Out-Host }
    if ($code -ne 0) { throw "SQL failed: $LogName. See $logDirectory" }
    return [pscustomobject]@{ Code = $code; Lines = $lines }
}

function Read-StoragePreflight {
    param([string]$Database, [string]$LogName)
    $query = Invoke-StorageSql -SqlFile $preflightFile -Database $Database -LogName $LogName -Quiet
    $document = ($query.Lines -join "`n") | ConvertFrom-Json
    if ($document.database -cne $Database) { throw "Unexpected SQL target database." }
    return $document
}

$previousConnection = $env:ConnectionStrings__AnalyticsDb
$previousConsoleEncoding = [Console]::OutputEncoding
$previousOutputEncoding = $OutputEncoding
$results = @()
Push-Location $repositoryRoot
try {
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $OutputEncoding = [Text.UTF8Encoding]::new($false)
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read source commit." }

    foreach ($target in $Targets) {
        [string]$database = $databases[$target]
        Write-Host "`nTarget: $database"
        $preflight = Read-StoragePreflight -Database $database -LogName "$target-preflight"
        $settings = [System.Data.Common.DbConnectionStringBuilder]::new()
        # Explicit .NET setters avoid Windows PowerShell PSObject conversion.
        $settings.set_ConnectionString([string]$baseConnection)
        $settings.set_Item("Database", [string]$database)
        $env:ConnectionStrings__AnalyticsDb = $settings.get_ConnectionString()

        $before = Invoke-StorageRunner -LogName "$target-before" -RunnerOptions @("--check")
        if ($before.Code -notin @(0, 2)) { throw "Migration pre-check failed: $database" }
        $applied = $false
        if ($before.Code -eq 2) {
            $pending = @([regex]::Matches(($before.Lines -join "`n"), 'Migrations\.[A-Za-z0-9_]+\.sql') |
                ForEach-Object { $_.Value } | Select-Object -Unique)
            if ($pending.Count -ne 1 -or $pending[0] -cne $resourceName) {
                throw "Only migration 0004 may be pending. Inspect the pre-check log."
            }
            if ($preflight.migrationRecords -ne 0 -or $preflight.stateTablePresent) {
                throw "Schema/journal disagreement for $database. No automatic cleanup performed."
            }
            if ($preflight.viewPresent) {
                if ($target -ne "Benchmark" -or $preflight.viewKind -cne "m") {
                    throw "Unexpected existing summary object: $database"
                }
                Write-Host "Removing the experimental benchmark view; source tables are preserved."
                $removed = Invoke-StorageSql -SqlFile $dropFile -Database $database `
                    -LogName "$target-remove-experimental-view"
            }
            $apply = Invoke-StorageRunner -LogName "$target-apply"
            if ($apply.Code -ne 0) { throw "Migration 0004 failed: $database" }
            $applied = $true
        }

        $after = Invoke-StorageRunner -LogName "$target-after" -RunnerOptions @("--check")
        if ($after.Code -ne 0) { throw "Migration post-check failed: $database" }
        $postflight = Read-StoragePreflight -Database $database -LogName "$target-postflight"
        if ($postflight.migrationRecords -ne 1 -or -not $postflight.stateTablePresent `
            -or $postflight.viewKind -cne "m") {
            throw "Expected one journal entry and complete storage in $database. Check the target and Release build."
        }
        $verified = Invoke-StorageSql -SqlFile $verificationFile -Database $database `
            -LogName "$target-storage-verification"
        $results += [pscustomobject]@{
            Database = $database; Before = $before.Code; Applied = $applied
            After = $after.Code; StorageVerified = $true
        }
    }
}
finally {
    $env:ConnectionStrings__AnalyticsDb = $previousConnection
    [Console]::OutputEncoding = $previousConsoleEncoding
    $OutputEncoding = $previousOutputEncoding
    Pop-Location
    [ordered]@{
        SourceCommit = $sourceCommit
        RecordedAtUtc = [DateTime]::UtcNow.ToString("o")
        MigrationResource = $resourceName
        MigrationSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $migrationFile).Hash
        VerificationSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $verificationFile).Hash
        PreflightSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $preflightFile).Hash
        RunnerSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $runnerFile).Hash
        Results = $results
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $logDirectory "summary.json") -Encoding UTF8
    Write-Host "Logs: $logDirectory"
}

$results | Format-Table -AutoSize | Out-Host
Write-Host "PASS: Migration 0004 and storage verified in the selected databases."
