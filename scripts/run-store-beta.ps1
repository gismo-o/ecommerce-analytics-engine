[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
$previousEnabled = [Environment]::GetEnvironmentVariable("StoreAccounts__Enabled", "Process")
$previousEnvironment = [Environment]::GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Process")
$hasApiKey = -not [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable("AccountMail__ApiKey", "Process"))
$localMail = @{
    "AccountMail__Provider" = "Resend"
    "AccountMail__ApiBaseUrl" = "https://api.resend.com"
    "AccountMail__LinkBaseUrl" = "http://localhost:8081"
    "AccountMail__WorkerEnabled" = if ($hasApiKey) { "true" } else { "false" }
    "StoreImportJobs__WorkerEnabled" = "true"
}
$previousMail = @{}
foreach ($name in $localMail.Keys) { $previousMail[$name] = [Environment]::GetEnvironmentVariable($name, "Process") }
try {
    if ([string]::IsNullOrWhiteSpace($env:ConnectionStrings__AnalyticsDb)) {
        throw "Önce yerel bağlantıyı ayarla: . .\scripts\set-local-dev-connection.ps1"
    }
    $settings = [System.Data.Common.DbConnectionStringBuilder]::new()
    $settings.set_ConnectionString([string]$env:ConnectionStrings__AnalyticsDb)
    if (-not $settings.ContainsKey("Database") -or [string]$settings.get_Item("Database") -ne "ecommerce_analytics") {
        throw "Bu script yalnızca ecommerce_analytics geliştirme veritabanını kabul eder."
    }
    if (-not $settings.ContainsKey("Host") -or [string]$settings.get_Item("Host") -notin @("localhost", "127.0.0.1", "::1")) {
        throw "Bu script için PostgreSQL yerel bilgisayarda olmalı."
    }
    $apiOutputRoot = [System.IO.Path]::GetFullPath((Join-Path $root "src/ECommerceAnalytics.Api/bin/Release")) + [System.IO.Path]::DirectorySeparatorChar
    $runningApiIds = @(Get-Process -Name "ECommerceAnalytics.Api" -ErrorAction SilentlyContinue | Where-Object {
        $processPath = $null
        try { $processPath = $_.Path } catch { return $false }
        $processPath -and $processPath.StartsWith($apiOutputRoot, [System.StringComparison]::OrdinalIgnoreCase)
    } | Select-Object -ExpandProperty Id)
    if ($runningApiIds.Count -gt 0) {
        $runningIds = $runningApiIds -join ", "
        throw "Bu projenin Release API süreci çalışıyor (PID: $runningIds). API terminalinde Ctrl+C ile durdur; ardından bu scripti tekrar çalıştır."
    }
    foreach ($name in $localMail.Keys) { [Environment]::SetEnvironmentVariable($name, [string]$localMail[$name], "Process") }
    dotnet build src/ECommerceAnalytics.Api -c Release
    if ($LASTEXITCODE -ne 0) { throw "API derlenemedi. Yukarıdaki hata çıktısını kontrol et; dosya kilitliyse ilgili API sürecini durdur." }
    dotnet run --project src/ECommerceAnalytics.Migrations -c Release
    if ($LASTEXITCODE -ne 0) { throw "Migration uygulanamadı. API başlatılmadı." }
    dotnet run --project src/ECommerceAnalytics.Migrations -c Release --no-build -- --check
    if ($LASTEXITCODE -ne 0) { throw "Migration kontrolü başarısız oldu." }
    $env:StoreAccounts__Enabled = "true"
    $env:ASPNETCORE_ENVIRONMENT = "Development"
    Write-Host "Mağaza API'si bu bilgisayarda başlatılıyor: http://localhost:5156"
    if ($hasApiKey) { Write-Host "E-posta gönderimi: Resend API aktif." }
    else { Write-Host "E-posta gönderimi kapalı. Aktifleştirmek için AccountMail__ApiKey ve AccountMail__From ortam değişkenlerini ayarla: docs/operations/account-email.md" }
    Write-Host "İkinci terminalde mobil web önizlemesini başlat. Adımlar: docs/operations/account-email.md"
    dotnet run --project src/ECommerceAnalytics.Api -c Release --no-build --no-launch-profile --urls http://localhost:5156
    if ($LASTEXITCODE -ne 0) { throw "API hata vererek durdu." }
}
finally {
    [Environment]::SetEnvironmentVariable("StoreAccounts__Enabled", $previousEnabled, "Process")
    [Environment]::SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", $previousEnvironment, "Process")
    foreach ($name in $localMail.Keys) {
        if ($null -eq $previousMail[$name]) { [Environment]::SetEnvironmentVariable($name, $null, "Process") }
        else { [Environment]::SetEnvironmentVariable($name, [string]$previousMail[$name], "Process") }
    }
    Pop-Location
}
