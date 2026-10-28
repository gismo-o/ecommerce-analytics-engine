# Issue #41. Validate saved results, update reports, and stage only this issue's files.
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path $PSScriptRoot -Parent
$verificationRelative = "docs/verification/revenue-summary-api"
$verificationRoot = Join-Path $repositoryRoot $verificationRelative
$paths = @(
    "database/queries/revenue_summary.sql"
    "docs/api/revenue-summary.md"
    "docs/verification/revenue-summary-api/README.md"
    "docs/verification/revenue-summary-api/manual-summary-response.json"
    "scripts/test-revenue-summary-api.ps1"
    "scripts/prepare-revenue-summary-api-commit.ps1"
    "src/ECommerceAnalytics.Api/Analytics/Revenue/Summary/RevenueSummaryEndpoints.cs"
    "src/ECommerceAnalytics.Api/Analytics/Revenue/Summary/RevenueSummary.http"
    "src/ECommerceAnalytics.Api/Program.cs"
    "src/ECommerceAnalytics.Api/appsettings.json"
    "src/ECommerceAnalytics.Application/Analytics/Revenue/Summary/IRevenueSummaryRepository.cs"
    "src/ECommerceAnalytics.Application/Analytics/Revenue/Summary/RevenueSummaryData.cs"
    "src/ECommerceAnalytics.Application/Analytics/Revenue/Summary/RevenueSummaryOptions.cs"
    "src/ECommerceAnalytics.Application/Analytics/Revenue/Summary/RevenueSummaryResponse.cs"
    "src/ECommerceAnalytics.Application/Analytics/Revenue/Summary/RevenueSummaryService.cs"
    "src/ECommerceAnalytics.Infrastructure/Analytics/Revenue/Summary/RevenueSummaryRepository.cs"
    "src/ECommerceAnalytics.Infrastructure/ECommerceAnalytics.Infrastructure.csproj"
    "tests/ECommerceAnalytics.IntegrationTests/Analytics/Revenue/Summary/RevenueSummaryEndpointTests.cs"
    "tests/ECommerceAnalytics.UnitTests/Analytics/Revenue/Summary/RevenueSummaryServiceTests.cs"
)

Push-Location $repositoryRoot
try {
    $branch = git branch --show-current
    if ($LASTEXITCODE -ne 0 -or $branch -ne "feat/revenue-summary-api") {
        throw "Expected branch: feat/revenue-summary-api. No files were staged."
    }
    foreach ($path in $paths) {
        if (-not (Test-Path -LiteralPath (Join-Path $repositoryRoot $path) -PathType Leaf)) {
            throw "Missing issue source or report: $path"
        }
    }

    # Inspect the newest attempt, never fall back silently to an older success.
    $run = Get-ChildItem -LiteralPath $verificationRoot -Directory |
        Where-Object { $_.Name -match '^\d{8}T\d{9}Z-tests$' } |
        Sort-Object Name -Descending | Select-Object -First 1
    if ($null -eq $run) { throw "No saved summary API test run was found." }
    $summaryPath = Join-Path $run.FullName "summary.json"
    $summary = Get-Content -LiteralPath $summaryPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($summary.AllChecksPassed -ne $true -or $summary.Database -ne "ecommerce_analytics_tests") {
        throw "The newest attempt is not a complete successful test run: $summaryPath"
    }
    $groups = @($summary.Results)
    if ($groups.Count -ne 2) { throw "Expected exactly two saved test groups." }
    $expectations = @{ "freshness" = 6; "http-and-postgresql" = 10 }
    foreach ($name in $expectations.Keys) {
        $group = @($groups | Where-Object { $_.Group -eq $name })
        $expected = $expectations[$name]
        if ($group.Count -ne 1 -or $group[0].ExitCode -ne 0 -or
            $group[0].Expected -ne $expected -or
            $group[0].Counters.Total -ne $expected -or
            $group[0].Counters.Passed -ne $expected -or
            $group[0].Counters.Failed -ne 0) {
            throw "Unexpected saved counters for group: $name"
        }
        if (-not (Test-Path -LiteralPath (Join-Path $run.FullName "$name/console.txt") -PathType Leaf)) {
            throw "Missing saved console for group: $name"
        }
    }

    $sourceHashes = @(
        @{ Path = "tests/ECommerceAnalytics.UnitTests/Analytics/Revenue/Summary/RevenueSummaryServiceTests.cs"; Hash = $summary.UnitTestSha256 }
        @{ Path = "tests/ECommerceAnalytics.IntegrationTests/Analytics/Revenue/Summary/RevenueSummaryEndpointTests.cs"; Hash = $summary.IntegrationTestSha256 }
        @{ Path = "database/queries/revenue_summary.sql"; Hash = $summary.QuerySqlSha256 }
    )
    $formatPath = Join-Path $run.FullName "eof-normalization.json"
    $testSummaryHash = (Get-FileHash -LiteralPath $summaryPath -Algorithm SHA256).Hash
    $formatRecord = $null
    if (Test-Path -LiteralPath $formatPath -PathType Leaf) {
        $formatRecord = Get-Content -LiteralPath $formatPath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($formatRecord.Operation -ne "NormalizeFinalNewlineOnly" -or
            $formatRecord.TestSummarySha256 -ne $testSummaryHash) {
            throw "Formatting record does not match this test run."
        }
    }
    foreach ($source in $sourceHashes) {
        $current = (Get-FileHash -LiteralPath (Join-Path $repositoryRoot $source.Path) -Algorithm SHA256).Hash
        if ([string]::IsNullOrWhiteSpace([string]$source.Hash)) {
            throw "Missing tested source hash: $($source.Path)"
        }
        if ($current -ne [string]$source.Hash) {
            $matches = @($formatRecord.Files | Where-Object {
                $_.Path -eq $source.Path -and
                $_.BeforeSha256 -eq [string]$source.Hash -and
                $_.AfterSha256 -eq $current
            })
            if ($matches.Count -ne 1) {
                throw "Source changed after the successful run: $($source.Path)"
            }
        }
    }

    $runRelative = "$verificationRelative/$($run.Name)"
    $staged = @(git -c core.quotepath=false diff --cached --name-only)
    if ($LASTEXITCODE -ne 0) { throw "Cannot inspect existing staged files." }
    foreach ($path in $staged) {
        if ($path -notin $paths -and -not $path.StartsWith("$runRelative/", [StringComparison]::Ordinal)) {
            throw "Unrelated file already staged: $path. Review it before preparing this commit."
        }
    }

    $readmePath = Join-Path $verificationRoot "README.md"
    $readme = (Get-Content -LiteralPath $readmePath -Raw -Encoding UTF8).Replace("`r`n", "`n")
    $cleanupHeading = "## PostgreSQL Kontrollerinin Temizliği"
    if (-not $readme.Contains($cleanupHeading)) {
        throw "The verification README has an unexpected layout; it was not rewritten."
    }
    $readme = [regex]::Replace(
        $readme,
        '(?s)Hazırlık başarısı, test başarısı anlamına gelmez\..*?Henüz bu yeni test paketi çalıştırılmış sayılmıyor\.',
        "Hedefli kontroller başarıyla tamamlandı. Sayımlar ve kayıt yolu aşağıdadır.")
    $readme = [regex]::Replace(
        $readme, '(?s)## Son Doğrulama Sonucu.*?(?=## PostgreSQL Kontrollerinin Temizliği)', '')
    $resultBlock = @'
## Son Doğrulama Sonucu

Kayıt dizini: `{0}`.
Kaydedilen UTC zamanı: `{1}`.
Test veritabanı: `ecommerce_analytics_tests`.

| Grup | Toplam | Başarılı | Başarısız | Çıkış |
| --- | ---: | ---: | ---: | ---: |
| Güncellik hesabı | 6 | 6 | 0 | 0 |
| Summary HTTP/PostgreSQL ve iki canlı gelir kontrolü | 10 | 10 | 0 | 0 |
| Toplam | 16 | 16 | 0 | 0 |

`summary.json` içinde AllChecksPassed=true. Grup console.txt kayıtları aynı
dizinde saklanır; TRX dosyaları yerel çalıştırmada üretilir. Test kaydı ile mevcut
test/SQL dosyalarının SHA256 değerleri commit hazırlığında karşılaştırıldı.
Son boş satır düzenlemesi varsa önceki/sonraki hash'ler eof-normalization.json
ile kaydedilir; asıl test sonucu ve test anındaki hash'ler değiştirilmez.
Bu sayımlar performans veya worker doğrulaması anlamına gelmez.

'@
    $resultBlock = $resultBlock -f $runRelative, [string]$summary.RecordedAtUtc
    $readme = $readme.Replace($cleanupHeading, $resultBlock + "`n" + $cleanupHeading)
    $contractPath = Join-Path $repositoryRoot "docs/api/revenue-summary.md"
    $contract = (Get-Content -LiteralPath $contractPath -Raw -Encoding UTF8).Replace("`r`n", "`n")
    if ($contract -notmatch '(?m)^Durum:') { throw "API contract status line is missing." }
    $contract = [regex]::Replace($contract, '(?m)^Durum:.*$',
        'Durum: Uygulandı; yerel HTTP ve 16 hedefli kontrol doğrulaması tamamlandı.')

    $encoding = [Text.UTF8Encoding]::new($false)
    [IO.File]::WriteAllText($readmePath, $readme.TrimEnd() + "`n", $encoding)
    [IO.File]::WriteAllText($contractPath, $contract.TrimEnd() + "`n", $encoding)

    # Packaging added extra empty lines at EOF. Change only the final newline
    # sequence, preserve the file body and UTF-8 BOM, and keep the original test log.
    $formatFiles = [System.Collections.Generic.List[object]]::new()
    if ($null -ne $formatRecord) {
        foreach ($entry in @($formatRecord.Files)) { $formatFiles.Add($entry) }
    }
    foreach ($relative in $paths) {
        $fullPath = Join-Path $repositoryRoot $relative
        $bytes = [IO.File]::ReadAllBytes($fullPath)
        $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 239 -and
            $bytes[1] -eq 187 -and $bytes[2] -eq 191
        $text = [IO.File]::ReadAllText($fullPath)
        $ending = [regex]::Match($text, '(?:\r\n|\n|\r)\z').Value
        if ([string]::IsNullOrEmpty($ending)) { $ending = "`n" }
        $normalized = [regex]::Replace($text, '(?:\r\n|\n|\r)+\z', '') + $ending
        if ($normalized -cne $text) {
            $beforeHash = (Get-FileHash -LiteralPath $fullPath -Algorithm SHA256).Hash
            [IO.File]::WriteAllText($fullPath, $normalized, [Text.UTF8Encoding]::new($hasBom))
            $afterHash = (Get-FileHash -LiteralPath $fullPath -Algorithm SHA256).Hash
            $prior = @($formatFiles | Where-Object { $_.Path -eq $relative })
            if ($prior.Count -eq 1) {
                if ($prior[0].AfterSha256 -ne $beforeHash) {
                    throw "Unexpected formatting history for $relative"
                }
                $prior[0].AfterSha256 = $afterHash
            }
            elseif ($prior.Count -eq 0) {
                $formatFiles.Add([pscustomobject]@{
                    Path = $relative
                    BeforeSha256 = $beforeHash
                    AfterSha256 = $afterHash
                })
            }
            else { throw "Duplicate formatting history for $relative" }
        }
    }
    if ($formatFiles.Count -gt 0) {
        [ordered]@{
            Operation = "NormalizeFinalNewlineOnly"
            TestSummarySha256 = $testSummaryHash
            Files = @($formatFiles.ToArray())
        } | ConvertTo-Json -Depth 6 |
            Set-Content -LiteralPath $formatPath -Encoding UTF8
    }

    git add -- $paths $runRelative
    if ($LASTEXITCODE -ne 0) { throw "Staging failed." }
    # Preserve raw console formatting; check source and Markdown whitespace.
    git --no-pager diff --cached --check -- . ":(glob,exclude)docs/verification/revenue-summary-api/**/*.txt"
    if ($LASTEXITCODE -ne 0) { throw "Review the staged whitespace errors." }
    git --no-pager diff --cached --stat
    if ($LASTEXITCODE -ne 0) { throw "Cannot show staged changes." }

    Write-Host ""
    Write-Host "PASS: 16 checks verified; reports updated; issue #41 files staged."
    Write-Host "Selected logs: $runRelative"
    Write-Host "No commit or push was performed."
}
finally {
    Pop-Location
}
