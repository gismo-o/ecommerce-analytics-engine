[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path -Parent $PSScriptRoot
$locationPushed = $false
$exitCode = 1

$previousOutputEncoding = $OutputEncoding
$previousConsoleEncoding = [Console]::OutputEncoding

try {
    $OutputEncoding = [System.Text.UTF8Encoding]::new($false)
    [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

    Push-Location $projectRoot
    $locationPushed = $true

    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
        throw "Docker komutu bulunamadı."
    }

    $testFiles = @(
        "database/tests/0002_core_tables_checks.sql"
        "database/tests/0003_reference_dataset_checks.sql"
    )

    # Herhangi bir testi çalıştırmadan önce dosyaları doğrula.
    $testCases = foreach ($testFile in $testFiles) {
        $sql = Get-Content -Raw -Encoding UTF8 `
            -LiteralPath $testFile -ErrorAction Stop

        if ([string]::IsNullOrWhiteSpace($sql)) {
            throw "Test dosyası boş: $testFile"
        }

        [PSCustomObject]@{
            Path = $testFile
            Sql  = $sql
        }
    }

    foreach ($testCase in $testCases) {
        Write-Host ""
        Write-Host "Çalıştırılıyor: $($testCase.Path)"

        $testCase.Sql |
            docker compose exec -T postgres psql `
                -X `
                -v ON_ERROR_STOP=1 `
                -P pager=off `
                -U ecommerce_dev `
                -d ecommerce_analytics

        $sqlExitCode = $LASTEXITCODE

        if ($sqlExitCode -ne 0) {
            throw (
                "SQL testi başarısız: $($testCase.Path). " +
                "Çıkış kodu: $sqlExitCode"
            )
        }

        Write-Host "PASS: $($testCase.Path)" -ForegroundColor Green
    }

    Write-Host ""
    Write-Host "BAŞARILI: Bütün veritabanı testleri geçti." `
        -ForegroundColor Green

    $exitCode = 0
}
catch {
    [Console]::Error.WriteLine(
        "VERİTABANI TESTLERİ BAŞARISIZ: " + $_.Exception.Message
    )
}
finally {
    $OutputEncoding = $previousOutputEncoding
    [Console]::OutputEncoding = $previousConsoleEncoding

    if ($locationPushed) {
        Pop-Location
    }
}

exit $exitCode