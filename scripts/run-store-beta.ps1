[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
$previousEnabled = [Environment]::GetEnvironmentVariable("StoreAccounts__Enabled", "Process")
$previousEnvironment = [Environment]::GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Process")
try {
    if ([string]::IsNullOrWhiteSpace($env:ConnectionStrings__AnalyticsDb)) {
        throw "Set the local development connection first: . .\scripts\set-local-dev-connection.ps1"
    }
    $settings = [System.Data.Common.DbConnectionStringBuilder]::new()
    $settings.set_ConnectionString([string]$env:ConnectionStrings__AnalyticsDb)
    if (-not $settings.ContainsKey("Database") -or [string]$settings.get_Item("Database") -ne "ecommerce_analytics") {
        throw "This helper only accepts the ecommerce_analytics development database."
    }
    if (-not $settings.ContainsKey("Host") -or [string]$settings.get_Item("Host") -notin @("localhost", "127.0.0.1", "::1")) {
        throw "This helper requires a local PostgreSQL host."
    }
    dotnet build src/ECommerceAnalytics.Api -c Release
    if ($LASTEXITCODE -ne 0) { throw "API build failed. Stop any running API build output process and inspect the error." }
    dotnet run --project src/ECommerceAnalytics.Migrations -c Release
    if ($LASTEXITCODE -ne 0) { throw "Migration failed. No API was started." }
    dotnet run --project src/ECommerceAnalytics.Migrations -c Release --no-build -- --check
    if ($LASTEXITCODE -ne 0) { throw "Migration verification failed." }
    $env:StoreAccounts__Enabled = "true"
    $env:ASPNETCORE_ENVIRONMENT = "Development"
    Write-Host "Starting private store beta on loopback only: http://localhost:5156"
    Write-Host "Open a second terminal and start the mobile web preview. See docs/operations/store-onboarding.md."
    dotnet run --project src/ECommerceAnalytics.Api -c Release --no-build --no-launch-profile --urls http://localhost:5156
    if ($LASTEXITCODE -ne 0) { throw "API stopped with an error." }
}
finally {
    [Environment]::SetEnvironmentVariable("StoreAccounts__Enabled", $previousEnabled, "Process")
    [Environment]::SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", $previousEnvironment, "Process")
    Pop-Location
}
