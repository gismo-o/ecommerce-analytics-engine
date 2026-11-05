[CmdletBinding()]
param([switch]$PrepareOnly)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$directory = Join-Path $root "artifacts/verification/$stamp"
$encoding = [Text.UTF8Encoding]::new($false)
$savedConsole = [Console]::OutputEncoding
$savedOutput = $OutputEncoding
$savedConnection = $env:ConnectionStrings__AnalyticsDb
$savedTestConnection = $env:ConnectionStrings__AnalyticsTestDb
$succeeded = $false
$sourceCommit = $null
$testConnection = $null
$steps = [System.Collections.Generic.List[object]]::new()
$testCounts = [ordered]@{}
New-Item -ItemType Directory -Path $directory -Force | Out-Null

function Write-Utf8([string]$Name, [string]$Content) {
    [IO.File]::WriteAllText((Join-Path $directory $Name), $Content.TrimEnd() + "`n", $encoding)
}

function Invoke-RecordedCommand {
    param([string]$Tool, [string[]]$Arguments, [string]$Name,
        [AllowNull()][string]$InputText = $null)
    $savedPreference = $ErrorActionPreference
    $watch = [Diagnostics.Stopwatch]::StartNew()
    try {
        # Native stderr is retained as text, and the native exit code decides success.
        $ErrorActionPreference = "Continue"
        if (-not $PSBoundParameters.ContainsKey("InputText")) {
            $lines = @(& $Tool @Arguments 2>&1 | ForEach-Object { $_.ToString() })
        } else {
            $lines = @($InputText | & $Tool @Arguments 2>&1 | ForEach-Object { $_.ToString() })
        }
        $code = $LASTEXITCODE
    }
    finally {
        $watch.Stop()
        $ErrorActionPreference = $savedPreference
    }
    Write-Utf8 "$Name-console.txt" ($lines -join "`n")
    $steps.Add([ordered]@{ Name = $Name; ExitCode = $code; ElapsedMs = $watch.ElapsedMilliseconds })
    $lines | Out-Host
    if ($null -eq $code -or $code -ne 0) {
        throw "Step '$Name' failed. Inspect $Name-console.txt; exit code: $code."
    }
}

function Get-ComposeConnection {
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        # Config can contain passwords: never save or print these captured lines.
        $configLines = @(& docker compose config --format json 2>$null)
        $configExit = $LASTEXITCODE
        $portLines = @(& docker compose port postgres 5432 2>$null)
        $portExit = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    if ($configExit -ne 0 -or $portExit -ne 0) {
        throw "Start Docker and the local Compose postgres service before verification."
    }
    try { $config = ConvertFrom-Json -InputObject ($configLines -join "`n") -ErrorAction Stop }
    catch { throw "Cannot parse Compose configuration; no configuration was logged." }
    $environment = $config.services.postgres.environment
    $portMatch = [regex]::Match(($portLines -join "`n").Trim(), '^127\.0\.0\.1:(?<port>\d+)$')
    if ($null -eq $environment -or -not $portMatch.Success -or
        [string]::IsNullOrEmpty([string]$environment.POSTGRES_USER) -or
        [string]::IsNullOrEmpty([string]$environment.POSTGRES_PASSWORD)) {
        throw "Expected Compose credentials and a single PostgreSQL port published on 127.0.0.1."
    }
    $settings = [System.Data.Common.DbConnectionStringBuilder]::new()
    $settings.set_Item("Host", [string]"127.0.0.1")
    $settings.set_Item("Port", [int]$portMatch.Groups['port'].Value)
    $settings.set_Item("Database", [string]"ecommerce_analytics_tests")
    $settings.set_Item("Username", [string]$environment.POSTGRES_USER)
    $settings.set_Item("Password", [string]$environment.POSTGRES_PASSWORD)
    $settings.set_Item("Timeout", [int]3)
    return [pscustomobject]@{
        ConnectionString = [string]$settings.get_ConnectionString()
        User = [string]$environment.POSTGRES_USER
    }
}

$testGuard = @'
SET statement_timeout = '30s';
DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_tests' THEN
        RAISE EXCEPTION 'This verification operation requires ecommerce_analytics_tests.';
    END IF;
END;
$$;
'@

function Invoke-TestSql([string]$Sql, [string]$Name) {
    $guarded = $testGuard + "`n" + $Sql
    Write-Utf8 "$Name-executed.sql" $guarded
    Invoke-RecordedCommand -Tool "docker" -Name $Name -InputText $guarded -Arguments @(
        "compose", "exec", "-T", "postgres", "psql", "-X", "-q", "-A", "-t",
        "-v", "ON_ERROR_STOP=1", "-P", "pager=off", "-U", $connection.User,
        "-d", "ecommerce_analytics_tests"
    )
}

function Read-Source([string]$Path) {
    return [IO.File]::ReadAllText((Join-Path $root $Path), [Text.Encoding]::UTF8)
}

function Invoke-TestSuite([string]$Project, [string]$Name) {
    $resultDirectory = Join-Path $directory $Name
    New-Item -ItemType Directory -Path $resultDirectory -Force | Out-Null
    Invoke-RecordedCommand -Tool "dotnet" -Name "$Name-test" -Arguments @(
        "test", $Project, "-c", "Release", "--no-build", "--no-restore",
        "--logger", "trx;LogFileName=$Name.trx", "--results-directory", $resultDirectory
    )
    $trxPath = Join-Path $resultDirectory "$Name.trx"
    if (-not (Test-Path -LiteralPath $trxPath -PathType Leaf)) { throw "Missing $Name TRX." }
    [xml]$trx = Get-Content -LiteralPath $trxPath -Raw -Encoding UTF8
    $manager = [Xml.XmlNamespaceManager]::new($trx.NameTable)
    $manager.AddNamespace("t", $trx.DocumentElement.NamespaceURI)
    $counter = $trx.SelectSingleNode("//t:ResultSummary/t:Counters", $manager)
    if ($null -eq $counter) { throw "Missing $Name TRX counters." }
    $counts = [ordered]@{
        Total = [int]$counter.total; Passed = [int]$counter.passed
        Failed = [int]$counter.failed; Skipped = [int]$counter.notExecuted
    }
    $testCounts[$Name] = $counts
    if ($counts.Total -le 0 -or $counts.Passed -ne $counts.Total -or
        $counts.Failed -ne 0 -or $counts.Skipped -ne 0) {
        throw "Expected non-empty, fully passing $Name suite. Inspect $trxPath."
    }
    Write-Host "PASS: $Name - $($counts.Passed) passed, zero failed/skipped."
}

Push-Location $root
try {
    [Console]::OutputEncoding = $encoding
    $OutputEncoding = $encoding
    foreach ($tool in @("dotnet", "docker", "git")) {
        if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "Required tool not found: $tool" }
    }
    foreach ($processName in @("ECommerceAnalytics.Api", "ECommerceAnalytics.Dashboard")) {
        if (@(Get-Process -Name $processName -ErrorAction SilentlyContinue).Count -gt 0) {
            throw "Stop $processName with Ctrl+C in its terminal before building."
        }
    }
    $sourceCommit = (& git rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw "Cannot read the source commit." }
    $connection = Get-ComposeConnection
    $testConnection = [string]$connection.ConnectionString
    # Both settings point only at the dedicated test DB while this command runs.
    $env:ConnectionStrings__AnalyticsDb = $testConnection
    $env:ConnectionStrings__AnalyticsTestDb = $testConnection

    Invoke-RecordedCommand -Tool "dotnet" -Arguments @("--info") -Name "dotnet-info"
    Invoke-RecordedCommand -Tool "docker" -Arguments @("compose", "version") -Name "compose-version"
    Invoke-RecordedCommand -Tool "dotnet" -Arguments @("restore", "ECommerceAnalytics.slnx") -Name "restore"
    Invoke-RecordedCommand -Tool "dotnet" -Arguments @(
        "build", "ECommerceAnalytics.slnx", "-c", "Release", "--no-restore",
        "--no-incremental", "--verbosity", "minimal"
    ) -Name "build"

    $provisionSql = Read-Source "database/setup/0001_create_test_database.sql"
    Write-Utf8 "provision-executed.sql" $provisionSql
    Invoke-RecordedCommand -Tool "docker" -Name "provision" -InputText $provisionSql -Arguments @(
        "compose", "exec", "-T", "postgres", "psql", "-X", "-q", "-A", "-t",
        "-v", "ON_ERROR_STOP=1", "-P", "pager=off", "-U", $connection.User, "-d", "postgres"
    )
    Invoke-RecordedCommand -Tool "dotnet" -Name "migrations-apply" -Arguments @(
        "run", "--project", "src/ECommerceAnalytics.Migrations", "-c", "Release", "--no-build", "--no-restore"
    )
    Invoke-RecordedCommand -Tool "dotnet" -Name "migrations-check" -Arguments @(
        "run", "--project", "src/ECommerceAnalytics.Migrations", "-c", "Release", "--no-build", "--no-restore", "--", "--check"
    )
    Invoke-TestSql (Read-Source "database/seeds/0001_reference_dataset.sql") "seed"
    Invoke-TestSql (Read-Source "database/setup/0002_verify_test_fixture.sql") "fixture-before"

    Invoke-TestSql (Read-Source "database/tests/0002_core_tables_checks.sql") "sql-core"
    Invoke-TestSql (Read-Source "database/tests/0003_reference_dataset_checks.sql") "sql-reference"
    $topN = (Read-Source "database/queries/top_products_per_category.sql") + "`n" +
        (Read-Source "database/tests/0004_top_products_per_category_checks.sql")
    Invoke-TestSql $topN "sql-topn"

    Invoke-RecordedCommand -Tool "dotnet" -Name "summary-refresh" -Arguments @(
        "run", "--project", "tools/ECommerceAnalytics.RevenueSummaryRefresh", "-c", "Release",
        "--no-build", "--no-restore", "--", "--database", "ecommerce_analytics_tests", "--timeout-seconds", "30"
    )
    Invoke-TestSql (Read-Source "database/setup/0003_verify_test_summary.sql") "summary-verify"

    if (-not $PrepareOnly) {
        Invoke-TestSuite "tests/ECommerceAnalytics.UnitTests/ECommerceAnalytics.UnitTests.csproj" "unit"
        Invoke-TestSuite "tests/ECommerceAnalytics.IntegrationTests/ECommerceAnalytics.IntegrationTests.csproj" "integration"
        Invoke-TestSql (Read-Source "database/setup/0002_verify_test_fixture.sql") "fixture-after"
    }
    $succeeded = $true
    if ($PrepareOnly) {
        Write-Host "PASS: Test database prepared; SQL checks passed; .NET test suites were not run."
    } else {
        Write-Host "PASS: Build, test DB preparation, SQL checks, unit and integration suites passed."
    }
}
finally {
    $env:ConnectionStrings__AnalyticsDb = $savedConnection
    if ($succeeded) { $env:ConnectionStrings__AnalyticsTestDb = $testConnection }
    else { $env:ConnectionStrings__AnalyticsTestDb = $savedTestConnection }
    [Console]::OutputEncoding = $savedConsole
    $OutputEncoding = $savedOutput
    Pop-Location
    $hashes = [ordered]@{}
    $sourcePaths = @(
        "global.json", "ECommerceAnalytics.slnx", ".github/workflows/ci.yml",
        "scripts/verify-project.ps1", "compose.yaml", "docker-compose.yml",
        "tests/ECommerceAnalytics.IntegrationTests/AssemblyInfo.cs"
    )
    foreach ($folder in @("database/migrations", "database/setup", "database/seeds", "database/tests", "database/queries")) {
        $folderPath = Join-Path $root $folder
        if (Test-Path -LiteralPath $folderPath) {
            $sourcePaths += @(Get-ChildItem -LiteralPath $folderPath -Filter "*.sql" -File |
                ForEach-Object { "$folder/$($_.Name)" })
        }
    }
    foreach ($file in ($sourcePaths | Sort-Object -Unique)) {
        $path = Join-Path $root $file
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            $hashes[$file] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
        }
    }
    $summary = [ordered]@{
        Issue = 48; SourceCommit = $sourceCommit
        RecordedAtUtc = [DateTime]::UtcNow.ToString("o")
        Mode = $(if ($PrepareOnly) { "prepare-only" } else { "full" })
        Database = "ecommerce_analytics_tests"
        ConnectionSource = "local Compose; connection strings omitted"
        RunSucceeded = $succeeded; Steps = @($steps.ToArray())
        TestCounts = $testCounts; SourceSha256 = $hashes
    } | ConvertTo-Json -Depth 10
    Write-Utf8 "summary.json" $summary
    Write-Host "Logs: $directory"
}
