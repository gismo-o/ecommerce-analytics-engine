# Issue #42. Validate the latest saved run, update the report, and stage scoped files.
$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path $PSScriptRoot -Parent
$verificationRelative = "docs/verification/revenue-summary-worker"
$verificationRoot = Join-Path $repositoryRoot $verificationRelative
$paths = @(
    "src/ECommerceAnalytics.Api/Background/RevenueSummaryRefreshWorker.cs"
    "src/ECommerceAnalytics.Api/Background/RevenueSummaryOptionsValidator.cs"
    "src/ECommerceAnalytics.Api/Program.cs"
    "src/ECommerceAnalytics.Api/appsettings.json"
    "src/ECommerceAnalytics.Application/Analytics/Revenue/Summary/RevenueSummaryOptions.cs"
    "tests/ECommerceAnalytics.IntegrationTests/Background/RevenueSummaryRefreshWorkerTests.cs"
    "scripts/test-revenue-summary-worker.ps1"
    "scripts/prepare-revenue-summary-worker-commit.ps1"
    "docs/operations/revenue-summary-refresh.md"
    "docs/verification/revenue-summary-worker/README.md"
    "docs/verification/revenue-summary-worker/manual-observation.json"
    "docs/roadmap/v1-completion-plan.md"
)
$hashPaths = @(
    "tests/ECommerceAnalytics.IntegrationTests/Background/RevenueSummaryRefreshWorkerTests.cs"
    "src/ECommerceAnalytics.Api/Background/RevenueSummaryRefreshWorker.cs"
    "src/ECommerceAnalytics.Api/Background/RevenueSummaryOptionsValidator.cs"
    "src/ECommerceAnalytics.Application/Analytics/Revenue/Summary/RevenueSummaryOptions.cs"
    "src/ECommerceAnalytics.Api/Program.cs"
)

Push-Location $repositoryRoot
try {
    $branch = git branch --show-current
    if ($LASTEXITCODE -ne 0 -or $branch -ne "feat/revenue-summary-worker") {
        throw "Expected branch: feat/revenue-summary-worker."
    }
    foreach ($path in $paths) {
        if (-not (Test-Path -LiteralPath (Join-Path $repositoryRoot $path) -PathType Leaf)) {
            throw "Missing issue file: $path"
        }
    }
    $run = Get-ChildItem -LiteralPath $verificationRoot -Directory |
        Where-Object { $_.Name -match '^\d{8}T\d{9}Z-tests$' } |
        Sort-Object Name -Descending | Select-Object -First 1
    if ($null -eq $run) {
        throw "No saved worker test run. Run scripts/test-revenue-summary-worker.ps1 first."
    }
    $summary = Get-Content -LiteralPath (Join-Path $run.FullName "summary.json") -Raw -Encoding UTF8 |
        ConvertFrom-Json
    if ($summary.AllChecksPassed -ne $true -or $summary.TestExitCode -ne 0 -or
        $summary.Database -ne "ecommerce_analytics_tests" -or $summary.Expected -ne 13 -or
        $summary.Counters.Total -ne 13 -or $summary.Counters.Passed -ne 13 -or
        $summary.Counters.Failed -ne 0) {
        throw "The latest worker test run does not show 13 passed cases. Inspect its console.txt."
    }
    if (-not (Test-Path -LiteralPath (Join-Path $run.FullName "console.txt") -PathType Leaf)) {
        throw "Missing saved worker console."
    }
    foreach ($path in $hashPaths) {
        $record = @($summary.SourceHashes | Where-Object { $_.Path -eq $path })
        $actual = (Get-FileHash -LiteralPath (Join-Path $repositoryRoot $path) -Algorithm SHA256).Hash
        if ($record.Count -ne 1 -or $record[0].Sha256 -ne $actual) {
            throw "Source does not match the successful run: $path"
        }
    }

    $runRelative = "$verificationRelative/$($run.Name)"
    $staged = @(git -c core.quotepath=false diff --cached --name-only)
    if ($LASTEXITCODE -ne 0) { throw "Cannot inspect staged files." }
    foreach ($path in $staged) {
        if ($path -notin $paths -and -not $path.StartsWith("$runRelative/", [StringComparison]::Ordinal)) {
            throw "Unrelated file already staged: $path"
        }
    }

    $readmePath = Join-Path $verificationRoot "README.md"
    $readme = (Get-Content -LiteralPath $readmePath -Raw -Encoding UTF8).Replace("`r`n", "`n")
    $readme = $readme.Replace(
        "Bu yeni 13 kontrol henüz çalıştırılmadı; paketin hazırlanmış olması başarı değildir.",
        "Hedefli kontrol seti başarıyla tamamlandı; kayıt bilgileri aşağıdadır.")
    $readme = [regex]::Replace($readme, '(?s)\n## Sonuç Kaydı.*$', '')
    $block = @'
## Sonuç Kaydı

Kayıt dizini: `{0}`.
Kaydedilen UTC zamanı: `{1}`.
Hedef: `ecommerce_analytics_tests`.

| Kontrol | Toplam | Başarılı | Başarısız |
| --- | ---: | ---: | ---: |
| Worker/ayar senaryoları | 12 | 12 | 0 |
| Mevcut summary HTTP regresyonu | 1 | 1 | 0 |
| Toplam | 13 | 13 | 0 |

Çıkış kodu 0; AllChecksPassed=true. Console ve summary bu dizindedir; TRX yerel
çalıştırmada üretilir. Test ve worker/validator/options/Program kaynaklarının
SHA256 değerleri commit hazırlığında test kaydıyla karşılaştırıldı.

Gerçek geliştirme DB gözlemi ayrı manual-observation.json dosyasındadır:
sürüm 2 → 3, IsStale=false, 650 TRY ve 5 sipariş.
Bu kayıtlar yeni bir performans veya çok instance yük testi iddiası değildir.
'@
    $block = $block -f $runRelative, [string]$summary.RecordedAtUtc
    $readme = $readme.TrimEnd() + "`n`n" + $block.TrimEnd() + "`n"
    [IO.File]::WriteAllText($readmePath, $readme, [Text.UTF8Encoding]::new($false))

    git add -- $paths $runRelative
    if ($LASTEXITCODE -ne 0) { throw "Staging failed." }
    git --no-pager diff --cached --check -- . ":(glob,exclude)docs/verification/revenue-summary-worker/**/*.txt"
    if ($LASTEXITCODE -ne 0) { throw "Review the staged whitespace errors." }
    git --no-pager diff --cached --stat
    if ($LASTEXITCODE -ne 0) { throw "Cannot show the staged summary." }

    Write-Host "PASS: 13 checks verified; worker report updated; issue #42 files staged."
    Write-Host "Selected logs: $runRelative"
    Write-Host "No commit or push was performed."
}
finally {
    Pop-Location
}
