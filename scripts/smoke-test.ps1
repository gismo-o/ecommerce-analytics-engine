[CmdletBinding()]
param(
    [ValidateRange(1024, 65535)]
    [int]$Port = 5187
)

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path -Parent $PSScriptRoot
$apiProcess = $null
$exitCode = 1
$locationPushed = $false
$logDirectory = $null

try {
    Push-Location $projectRoot
    $locationPushed = $true

    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw ".NET SDK bulunamadı."
    }

    if ([string]::IsNullOrWhiteSpace(
        $env:ConnectionStrings__AnalyticsDb
    )) {
        throw (
            "ConnectionStrings__AnalyticsDb tanımlı değil. " +
            "Aynı terminalde bağlantı ayarını tanımlayın."
        )
    }

    # Kullanımdaki bir port üzerinden başka bir API'yi test etmeyi önler.
    $portProbe = [System.Net.Sockets.TcpListener]::new(
        [System.Net.IPAddress]::Loopback,
        $Port
    )

    try {
        $portProbe.Start()
    }
    catch {
        throw "$Port portu kullanılamıyor. -Port ile başka bir port seçin."
    }
    finally {
        $portProbe.Stop()
    }

    Write-Host "[1/3] Projeler derleniyor..."

    dotnet build src/ECommerceAnalytics.Migrations --configuration Debug
    if ($LASTEXITCODE -ne 0) {
        throw "Migration projesi derlenemedi."
    }

    dotnet build src/ECommerceAnalytics.Api --configuration Debug
    if ($LASTEXITCODE -ne 0) {
        throw "API projesi derlenemedi."
    }

    Write-Host "[2/3] Migration durumu kontrol ediliyor..."

    dotnet run --project src/ECommerceAnalytics.Migrations `
        --configuration Debug --no-build -- --check

    $migrationExitCode = $LASTEXITCODE

    if ($migrationExitCode -eq 2) {
        throw (
            "Bekleyen migration var. Önce migration'ları uygulayın, " +
            "ardından smoke testini yeniden çalıştırın."
        )
    }

    if ($migrationExitCode -ne 0) {
        throw "Migration kontrolü başarısız. Yukarıdaki hata çıktısını inceleyin."
    }

    Write-Host "[3/3] API ve PostgreSQL bağlantısı kontrol ediliyor..."

    $apiDirectory = Join-Path $projectRoot "src/ECommerceAnalytics.Api"
    $apiDll = Join-Path $apiDirectory (
        "bin/Debug/net10.0/ECommerceAnalytics.Api.dll"
    )

    $logDirectory = Join-Path ([System.IO.Path]::GetTempPath()) (
        "ecommerce-smoke-" + [guid]::NewGuid().ToString("N")
    )

    New-Item -ItemType Directory -Path $logDirectory | Out-Null

    $stdoutLog = Join-Path $logDirectory "api.stdout.log"
    $stderrLog = Join-Path $logDirectory "api.stderr.log"
    $baseUrl = "http://127.0.0.1:$Port"

    # DLL doğrudan çalıştırılır; takip edilen süreç API'nin kendisidir.
    $apiProcess = Start-Process `
        -FilePath (Get-Command dotnet).Source `
        -ArgumentList (
            "`"$apiDll`" --environment Development --urls $baseUrl"
        ) `
        -WorkingDirectory $apiDirectory `
        -RedirectStandardOutput $stdoutLog `
        -RedirectStandardError $stderrLog `
        -NoNewWindow `
        -PassThru

    $deadline = [DateTime]::UtcNow.AddSeconds(45)
    $verified = $false
    $lastFailure = "API henüz yanıt vermedi."

    while ([DateTime]::UtcNow -lt $deadline) {
        if ($apiProcess.HasExited) {
            throw "API erken kapandı. Çıkış kodu: $($apiProcess.ExitCode)"
        }

        try {
            $response = Invoke-RestMethod `
                -Uri "$baseUrl/dev/database-check" `
                -Method Get `
                -TimeoutSec 3

            if ($response.databaseConnected -eq $true) {
                $verified = $true
                break
            }

            $lastFailure = "API, databaseConnected=true döndürmedi."
        }
        catch {
            $lastFailure = $_.Exception.Message
        }

        Start-Sleep -Milliseconds 500
    }

    if (-not $verified) {
        throw "API/veritabanı kontrolü zaman aşımına uğradı. $lastFailure"
    }

    if ($apiProcess.HasExited) {
        throw "API doğrulama sırasında kapandı."
    }

    Write-Host ""
    Write-Host "BAŞARILI: Migration'lar güncel, API ve PostgreSQL çalışıyor." `
        -ForegroundColor Green

    $exitCode = 0
}
catch {
    [Console]::Error.WriteLine(
        "SMOKE TEST BAŞARISIZ: " + $_.Exception.Message
    )

    if ($logDirectory) {
        [Console]::Error.WriteLine(
            "API log klasörü: " + $logDirectory
        )
    }
}
finally {
    if ($apiProcess) {
        if (-not $apiProcess.HasExited) {
            Stop-Process -Id $apiProcess.Id -Force -ErrorAction SilentlyContinue
            $apiProcess.WaitForExit()
        }

        $apiProcess.Dispose()
    }

    if ($exitCode -eq 0 -and $logDirectory) {
        Remove-Item $logDirectory -Recurse -Force -ErrorAction SilentlyContinue
    }

    if ($locationPushed) {
        Pop-Location
    }
}

exit $exitCode