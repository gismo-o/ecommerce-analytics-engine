# Issue #37. Read-only inspection of the three local Docker databases.
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path $PSScriptRoot -Parent
$sqlFile = Join-Path $repositoryRoot "database/verification/0003_completed_orders_date_index.sql"
$sql = Get-Content -LiteralPath $sqlFile -Raw -Encoding UTF8
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$reportRoot = Join-Path $repositoryRoot "docs/verification/revenue-date-index-migration"
$logDirectory = Join-Path $reportRoot "$stamp-catalog"
New-Item -ItemType Directory -Path $logDirectory | Out-Null
$databases = @("ecommerce_analytics", "ecommerce_analytics_tests", "ecommerce_analytics_benchmark")
$results = @()

Push-Location $repositoryRoot
try {
    foreach ($database in $databases) {
        Write-Host "Inspecting: $database"
        $savedPreference = $ErrorActionPreference
        try {
            $ErrorActionPreference = "Continue"
            $lines = @(
                $sql | docker compose exec -T postgres psql `
                    -X -q -A -t -v ON_ERROR_STOP=1 `
                    -U ecommerce_dev -d $database 2>&1 |
                    ForEach-Object { $_.ToString() }
            )
            $code = $LASTEXITCODE
        }
        finally {
            $ErrorActionPreference = $savedPreference
        }
        $lines | Set-Content -LiteralPath (Join-Path $logDirectory "$database.json") -Encoding UTF8
        if ($code -ne 0) { throw "Catalog query failed: $database. See $logDirectory" }
        $document = ($lines -join "`n") | ConvertFrom-Json
        $index = $document.index
        if ($document.database -ne $database -or $null -eq $index) {
            throw "Missing index or unexpected database: $database"
        }
        $predicate = ([string]$index.predicate) -replace '[\s()]', ''
        if ($index.tableSchema -ne "analytics" -or $index.tableName -ne "orders" `
            -or $index.method -ne "btree" -or $index.valid -ne $true `
            -or $index.ready -ne $true -or $index.unique -ne $false `
            -or $index.keyCount -ne 1 -or $index.columnCount -ne 2 `
            -or ($index.columns -join ",") -ne "completed_at,order_id" `
            -or $predicate -cne "status::text='completed'::text") {
            throw "Unexpected index definition: $database. See the saved JSON."
        }
        $journalCount = @($document.migrationRows).Count
        if ($journalCount -ne 1) { throw "Expected one migration journal row: $database" }
        $results += [pscustomobject]@{
            Database = $database
            IndexValid = $true
            DefinitionMatches = $true
            MigrationRows = $journalCount
            IndexBytes = $index.sizeBytes
        }
    }

    $results | ConvertTo-Json -Depth 5 | Set-Content -Encoding UTF8 `
        -LiteralPath (Join-Path $logDirectory "summary.json")
    $report = @(
        "# Gelir Tarih Indeksi: Katalog Dogrulamasi",
        "",
        "UTC kayit zamani: $([DateTime]::UtcNow.ToString('o'))",
        "",
        "SQL: database/verification/0003_completed_orders_date_index.sql",
        "",
        "| Veritabani | Gecerli indeks | Tanim eslesiyor | Migration kaydi | Indeks bayt |",
        "| --- | --- | --- | ---: | ---: |"
    )
    foreach ($result in $results) {
        $report += "| $($result.Database) | Evet | Evet | $($result.MigrationRows) | $($result.IndexBytes) |"
    }
    $report += @("", "Ham katalog ve journal belgeleri: $stamp-catalog/", "", "Islem yalnizca SELECT calistirir; performans olcumu yapmaz.")
    $report | Set-Content -Encoding UTF8 -LiteralPath (Join-Path $reportRoot "latest-verification.md")
}
finally {
    Pop-Location
}

$results | Format-Table -AutoSize | Out-Host
Write-Host "PASS: All three index definitions and journal entries match."
Write-Host "Logs: $logDirectory"
