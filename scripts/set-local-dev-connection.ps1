$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$encoding = [Text.UTF8Encoding]::new($false)
$savedConsole = [Console]::OutputEncoding
$savedOutput = $OutputEncoding
Push-Location $root
try {
    [Console]::OutputEncoding = $encoding
    $OutputEncoding = $encoding
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { throw "Docker is required." }
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        # Compose output contains credentials. Capture it privately, never print/save it.
        $configLines = @(& docker compose config --format json 2>$null)
        $configExit = $LASTEXITCODE
        $portLines = @(& docker compose port postgres 5432 2>$null)
        $portExit = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    if ($configExit -ne 0 -or $portExit -ne 0) { throw "Start the local Compose postgres service first." }
    try { $config = ConvertFrom-Json -InputObject ($configLines -join "`n") -ErrorAction Stop }
    catch { throw "Cannot parse Compose configuration; no configuration was logged." }
    $environment = $config.services.postgres.environment
    $portMatch = [regex]::Match(($portLines -join "`n").Trim(), '^127\.0\.0\.1:(?<port>\d+)$')
    if ($null -eq $environment -or [string]$environment.POSTGRES_DB -ne "ecommerce_analytics" -or
        -not $portMatch.Success -or [string]::IsNullOrEmpty([string]$environment.POSTGRES_USER) -or
        [string]::IsNullOrEmpty([string]$environment.POSTGRES_PASSWORD)) {
        throw "Expected the local ecommerce_analytics Compose database with credentials and one loopback port."
    }
    $settings = [System.Data.Common.DbConnectionStringBuilder]::new()
    $settings.set_Item("Host", [string]"127.0.0.1")
    $settings.set_Item("Port", [int]$portMatch.Groups['port'].Value)
    $settings.set_Item("Database", [string]"ecommerce_analytics")
    $settings.set_Item("Username", [string]$environment.POSTGRES_USER)
    $settings.set_Item("Password", [string]$environment.POSTGRES_PASSWORD)
    $settings.set_Item("Timeout", [int]3)
    $env:ConnectionStrings__AnalyticsDb = [string]$settings.get_ConnectionString()
    Write-Host "Configured AnalyticsDb for local ecommerce_analytics in this terminal. No database write was performed."
    # Non-secret username for callers that subsequently invoke local psql.
    return [string]$environment.POSTGRES_USER
}
finally {
    [Console]::OutputEncoding = $savedConsole
    $OutputEncoding = $savedOutput
    Pop-Location
}
