[CmdletBinding()]
param(
    [ValidateSet("ecommerce_analytics", "ecommerce_analytics_tests", "ecommerce_analytics_benchmark")]
    [string]$Database = "ecommerce_analytics",
    [switch]$UpdateBundledSnapshot
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$connection = [Environment]::GetEnvironmentVariable("ConnectionStrings__AnalyticsDb", "Process")
if ([string]::IsNullOrWhiteSpace($connection)) { throw "Run scripts/set-local-dev-connection.ps1 first in this terminal." }
$settings = New-Object System.Data.Common.DbConnectionStringBuilder
$settings.set_ConnectionString([string]$connection)
if ([string]$settings.get_Item("Database") -cne $Database) { throw "Connection database must match -Database. No database change performed." }

Push-Location $root
try {
    $cache = Join-Path $root "data/online-retail"
    New-Item -ItemType Directory -Path $cache -Force | Out-Null
    $xlsx = Join-Path $cache "Online Retail.xlsx"
    if (-not (Test-Path -LiteralPath $xlsx)) {
        $archive = Join-Path $cache "source.zip"
        Invoke-WebRequest -UseBasicParsing -Uri "https://archive.ics.uci.edu/static/public/352/online%2Bretail.zip" -OutFile $archive
        Expand-Archive -LiteralPath $archive -DestinationPath $cache -Force
    }
    $expected = "43465a06f2ccf7c8b5bd2892bc7defb52f97487934fe93b16ae4c3936424676d"
    if ((Get-FileHash -LiteralPath $xlsx -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected) { throw "UCI workbook hash mismatch. No migration/import performed." }

    dotnet run --project src/ECommerceAnalytics.Migrations --configuration Release
    if ($LASTEXITCODE -ne 0) { throw "Migration failed." }

    $arguments = @("run", "--project", "tools/ECommerceAnalytics.RetailImport", "--configuration", "Release", "--", "--file", $xlsx, "--database", $Database)
    if ($UpdateBundledSnapshot) { $arguments += @("--export", "mobile/ECommerceAnalytics.Mobile/src/data/snapshots.json") }
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "Retail import failed. Review the console output." }
    Write-Host "PASS: UCI historical data is ready. Existing TRY/reference tables were not reset."
}
finally { Pop-Location }
