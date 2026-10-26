# Reads saved plans only; does not connect to PostgreSQL.
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$resultDirectory = Join-Path $repositoryRoot `
    "benchmarks/results/medium/revenue-date-index"

$lines = @(
    "# Gelir Tarih Indeksi - Buffer Karsilastirmasi",
    "",
    "Kaynak: her run-01 planinin ilk (ust dugum) Buffers satiri.",
    "Sayaclar erisim sayisidir; benzersiz sayfa sayisi degildir.",
    "Alt dugumlerin sayaclari ust dugume tekrar eklenmez.",
    "",
    "| Aralik | Kosul | Ust dugum buffer kaydi |",
    "| --- | --- | --- |"
)

foreach ($period in @("month", "year")) {
    foreach ($phase in @("before", "after")) {
        $file = "$phase-$period-run-01.txt"
        $match = Get-Content -Encoding UTF8 -ErrorAction Stop `
            (Join-Path $resultDirectory $file) |
            Select-String -Pattern '^\s*Buffers:' |
            Select-Object -First 1

        if ($null -eq $match) {
            throw "No Buffers line found: $file"
        }

        $value = $match.Line.Trim()
        $lines += "| $period | $phase | $value |"
    }
}

$lines += @(
    "",
    "Ham planlar bu klasordeki before/after-month/year-run-01.txt dosyalaridir.",
    "shared hit veri sayfasinin shared buffer icinden karsilandigini;",
    "temp read/written gecici dosya I/O sayaclarini gosterir.",
    "Bu tablo sorgulari yeniden calistirmadan uretilmistir."
)

$outputFile = Join-Path $resultDirectory "buffer-comparison.md"
$lines | Set-Content -Encoding UTF8 -Path $outputFile
$lines | Out-Host
Write-Host "Saved: $outputFile"
