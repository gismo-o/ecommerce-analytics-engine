$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$directory = Join-Path $root "docs/verification/api-health/$stamp"
New-Item -ItemType Directory -Path $directory | Out-Null
$encoding = [Text.UTF8Encoding]::new($false)
$savedConsole = [Console]::OutputEncoding
$savedOutput = $OutputEncoding
$savedTestConnection = $env:ConnectionStrings__AnalyticsTestDb
$connectionSource = "existing environment"
$buildExit = $null
$testExit = $null
$counts = $null
$succeeded = $false
$sourceCommit = $null
$sourceFiles = @(
    "src/ECommerceAnalytics.Api/Program.cs",
    "src/ECommerceAnalytics.Api/Health/HealthEndpoints.cs",
    "src/ECommerceAnalytics.Api/Health/PostgreSqlReadinessCheck.cs",
    "tests/ECommerceAnalytics.IntegrationTests/Health/HealthEndpointTests.cs",
    "scripts/apply-api-health.ps1",
    "scripts/test-api-health.ps1"
)

function Invoke-Dotnet([string[]]$Arguments, [string]$LogName) {
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $lines = @(& dotnet @Arguments 2>&1 | ForEach-Object { $_.ToString() })
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    [IO.File]::WriteAllText((Join-Path $directory $LogName), ($lines -join "`n") + "`n", $encoding)
    $lines | Out-Host
    return $code
}

function Get-ComposeTestConnection {
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $configLines = @(& docker compose config --format json 2>$null)
        $configExit = $LASTEXITCODE
        $portLines = @(& docker compose port postgres 5432 2>$null)
        $portExit = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    if ($configExit -ne 0 -or $portExit -ne 0) {
        throw "Cannot resolve the local Compose connection. Start Docker/PostgreSQL or define ConnectionStrings__AnalyticsTestDb."
    }
    try { $config = ConvertFrom-Json -InputObject ($configLines -join "`n") -ErrorAction Stop }
    catch { throw "Cannot parse Compose configuration. Review it privately; no configuration was logged." }
    $environment = $config.services.postgres.environment
    $portMatch = [regex]::Match(($portLines -join "`n").Trim(), ':(?<port>\d+)$')
    if ($null -eq $environment -or -not $portMatch.Success -or
        [string]::IsNullOrEmpty([string]$environment.POSTGRES_USER) -or
        [string]::IsNullOrEmpty([string]$environment.POSTGRES_PASSWORD)) {
        throw "Expected local PostgreSQL credentials and one published Compose port."
    }
    $settings = [System.Data.Common.DbConnectionStringBuilder]::new()
    $settings.set_Item("Host", [string]"127.0.0.1")
    $settings.set_Item("Port", [int]$portMatch.Groups['port'].Value)
    $settings.set_Item("Database", [string]"ecommerce_analytics_tests")
    $settings.set_Item("Username", [string]$environment.POSTGRES_USER)
    $settings.set_Item("Password", [string]$environment.POSTGRES_PASSWORD)
    $settings.set_Item("Timeout", [int]3)
    return [string]$settings.get_ConnectionString()
}

Push-Location $root
try {
    [Console]::OutputEncoding = $encoding
    $OutputEncoding = $encoding
    if (@(Get-Process -Name "ECommerceAnalytics.Api" -ErrorAction SilentlyContinue).Count -gt 0) {
        throw "Stop the running API in its terminal with Ctrl+C before building."
    }
    foreach ($file in $sourceFiles) {
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing health source: $file" }
    }
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read source commit." }
    $buildExit = Invoke-Dotnet -Arguments @(
        "build", "tests/ECommerceAnalytics.IntegrationTests/ECommerceAnalytics.IntegrationTests.csproj",
        "-c", "Release", "--no-incremental", "--verbosity", "minimal"
    ) -LogName "build-console.txt"
    if ($buildExit -ne 0) { throw "Health test build failed. Inspect build-console.txt." }
    if ([string]::IsNullOrWhiteSpace($savedTestConnection)) {
        $env:ConnectionStrings__AnalyticsTestDb = Get-ComposeTestConnection
        $connectionSource = "local Compose, temporary process environment"
    }
    $testExit = Invoke-Dotnet -Arguments @(
        "test", "tests/ECommerceAnalytics.IntegrationTests/ECommerceAnalytics.IntegrationTests.csproj",
        "-c", "Release", "--no-build", "--no-restore",
        "--filter", "FullyQualifiedName~ECommerceAnalytics.IntegrationTests.Health.HealthEndpointTests",
        "--logger", "trx;LogFileName=health.trx", "--results-directory", $directory
    ) -LogName "test-console.txt"
    $trxPath = Join-Path $directory "health.trx"
    if (Test-Path -LiteralPath $trxPath) {
        [xml]$trx = Get-Content -LiteralPath $trxPath -Raw -Encoding UTF8
        $manager = [System.Xml.XmlNamespaceManager]::new($trx.NameTable)
        $manager.AddNamespace("t", $trx.DocumentElement.NamespaceURI)
        $counter = $trx.SelectSingleNode("//t:ResultSummary/t:Counters", $manager)
        if ($null -ne $counter) {
            $counts = [ordered]@{
                Total = [int]$counter.total
                Passed = [int]$counter.passed
                Failed = [int]$counter.failed
                Skipped = [int]$counter.notExecuted
            }
        }
    }
    if ($testExit -ne 0 -or $null -eq $counts -or $counts.Total -ne 7 -or
        $counts.Passed -ne 7 -or $counts.Failed -ne 0 -or $counts.Skipped -ne 0) {
        throw "Expected exactly seven passing health cases. Inspect the saved TRX/test console."
    }
    $succeeded = $true
    Write-Host "PASS: 7 health cases passed; build/TRX/console/source evidence saved."
}
finally {
    $env:ConnectionStrings__AnalyticsTestDb = $savedTestConnection
    [Console]::OutputEncoding = $savedConsole
    $OutputEncoding = $savedOutput
    Pop-Location
    $hashes = [ordered]@{}
    foreach ($file in $sourceFiles) {
        $path = Join-Path $root $file
        $hashes[$file] = $(if (Test-Path -LiteralPath $path -PathType Leaf) {
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
        } else { $null })
    }
    $summary = [ordered]@{
        Issue = 47
        SourceCommit = $sourceCommit
        RecordedAtUtc = [DateTime]::UtcNow.ToString("o")
        BuildExitCode = $buildExit
        TestExitCode = $testExit
        TestCounts = $counts
        ConnectionSource = $connectionSource
        RunSucceeded = $succeeded
        SourceSha256 = $hashes
    } | ConvertTo-Json -Depth 8
    [IO.File]::WriteAllText((Join-Path $directory "summary.json"), $summary + "`n", $encoding)
    Write-Host "Logs: $directory"
}
