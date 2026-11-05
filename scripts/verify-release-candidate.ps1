[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$logs = Join-Path $root "docs/verification/v1-release/$stamp"
$encoding = [Text.UTF8Encoding]::new($false)
$savedConsole = [Console]::OutputEncoding
$savedOutput = $OutputEncoding
$environmentNames = @(
    "COMPOSE_PROJECT_NAME", "COMPOSE_FILE", "COMPOSE_ENV_FILES",
    "POSTGRES_DB", "POSTGRES_USER", "POSTGRES_PASSWORD", "POSTGRES_PORT",
    "ConnectionStrings__AnalyticsDb", "ConnectionStrings__AnalyticsTestDb",
    "ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT", "AnalyticsApi__BaseUrl",
    "ASPNETCORE_HTTPS_PORT", "ASPNETCORE_HTTPS_PORTS", "DOTNET_HTTPS_PORT",
    "RevenueSummary__RefreshEnabled", "GIT_TERMINAL_PROMPT"
)
$savedEnvironment = @{}
foreach ($name in $environmentNames) {
    $savedEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, "Process")
}
$identifier = [Guid]::NewGuid().ToString("N")
$project = "ecommerce-release-" + $identifier
$fresh = Join-Path ([IO.Path]::GetTempPath()) ("eac-v1-" + $identifier.Substring(0, 8))
$postgresPort = 55433
$apiPort = 5356
$dashboardPort = 5380
$apiUrl = "http://127.0.0.1:$apiPort"
$dashboardUrl = "http://127.0.0.1:$dashboardPort"
$commands = [Collections.Generic.List[object]]::new()
$checks = [Collections.Generic.List[object]]::new()
$apiProcess = $null
$dashboardProcess = $null
$composeAttempted = $false
$cloneLocationPushed = $false
$succeeded = $false
$cleanupSucceeded = $true
$sourceCommit = $null
$failure = $null
$pipelineSummary = $null
New-Item -ItemType Directory -Path $logs -Force | Out-Null

function Write-Log([string]$Name, [string]$Content) {
    [IO.File]::WriteAllText((Join-Path $logs $Name), $Content.TrimEnd() + [Environment]::NewLine, $encoding)
}

function Invoke-Native {
    param([string]$Tool, [string[]]$Arguments, [string]$Name, [AllowNull()][string]$InputText = $null)
    $savedPreference = $ErrorActionPreference
    $code = $null
    try {
        $ErrorActionPreference = "Continue"
        if ($PSBoundParameters.ContainsKey("InputText")) {
            $lines = @($InputText | & $Tool @Arguments 2>&1 | ForEach-Object { $_.ToString() })
        } else {
            $lines = @(& $Tool @Arguments 2>&1 | ForEach-Object { $_.ToString() })
        }
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    Write-Log "$Name-console.txt" ($lines -join [Environment]::NewLine)
    $commands.Add([ordered]@{ Name = $Name; ExitCode = $code })
    $lines | Out-Host
    if ($null -eq $code -or $code -ne 0) { throw "Release step '$Name' failed; inspect its saved console." }
}

function Assert-FreePort([int]$Port) {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, $Port)
    try { $listener.Start() }
    catch { throw "Local port $Port is occupied. Stop the conflicting service before this check." }
    finally { $listener.Stop() }
}

function Wait-Healthy($Process, [string]$Url) {
    $deadline = [DateTime]::UtcNow.AddSeconds(45)
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($Process.HasExited) { throw "Application exited during startup; inspect application stdout/stderr logs." }
        try {
            $response = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 3
            if ($response.StatusCode -eq 200) { return }
        }
        catch { }
        Start-Sleep -Milliseconds 300
    }
    throw "Application startup timed out at $Url; inspect saved application logs."
}

function Get-CheckedResponse([string]$Name, [string]$Url) {
    $response = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 20
    if ($response.StatusCode -ne 200) { throw "Unexpected HTTP status for $Name." }
    $checks.Add([ordered]@{ Name = $Name; StatusCode = [int]$response.StatusCode })
    Write-Host "PASS: $Name returned HTTP 200."
    return $response
}

function Assert-Revenue($Body, [string]$Name) {
    if (@($Body.periods).Count -ne 3 -or
        [decimal]$Body.periods[0].revenue -ne 255 -or [long]$Body.periods[0].orderCount -ne 2 -or
        [decimal]$Body.periods[1].revenue -ne 265 -or [long]$Body.periods[1].orderCount -ne 2 -or
        [decimal]$Body.periods[2].revenue -ne 130 -or [long]$Body.periods[2].orderCount -ne 1) {
        throw "$Name differs from the reference months: 255/265/130 TRY and 2/2/1 orders."
    }
}

Push-Location $root
try {
    [Console]::OutputEncoding = $encoding
    $OutputEncoding = $encoding
    foreach ($tool in @("git", "docker", "dotnet")) {
        if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "Required tool not found: $tool" }
    }
    foreach ($processName in @("ECommerceAnalytics.Api", "ECommerceAnalytics.Dashboard")) {
        if (@(Get-Process -Name $processName -ErrorAction SilentlyContinue).Count -gt 0) {
            throw "Stop the running $processName with Ctrl+C before the release check."
        }
    }
    git diff --quiet HEAD --
    if ($LASTEXITCODE -ne 0) { throw "Tracked source changes exist; use a clean candidate checkout." }
    $sourceCommit = (& git rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw "Cannot read the candidate commit." }
    foreach ($port in @($postgresPort, $apiPort, $dashboardPort)) { Assert-FreePort $port }
    if (Test-Path -LiteralPath $fresh) { throw "Fresh clone destination already exists." }

    $env:GIT_TERMINAL_PROMPT = "0"
    Invoke-Native -Tool "git" -Name "clone" -Arguments @(
        "clone", "--quiet", "--no-checkout", "https://github.com/gismo-o/ecommerce-analytics-engine.git", $fresh
    )
    Push-Location $fresh
    $cloneLocationPushed = $true
    Invoke-Native -Tool "git" -Name "checkout" -Arguments @("checkout", "--detach", $sourceCommit)
    $checkedOut = (& git rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or $checkedOut -ne $sourceCommit) { throw "Fresh clone commit mismatch." }

    $env:COMPOSE_PROJECT_NAME = $project
    $env:COMPOSE_FILE = Join-Path $fresh "compose.yaml"
    [Environment]::SetEnvironmentVariable("COMPOSE_ENV_FILES", $null, "Process")
    $env:POSTGRES_DB = "ecommerce_analytics"
    $env:POSTGRES_USER = "ecommerce_dev"
    $env:POSTGRES_PASSWORD = [Guid]::NewGuid().ToString("N")
    $env:POSTGRES_PORT = [string]$postgresPort
    $env:ASPNETCORE_ENVIRONMENT = "Development"
    $env:DOTNET_ENVIRONMENT = "Development"
    $env:RevenueSummary__RefreshEnabled = "false"
    foreach ($name in @("ASPNETCORE_HTTPS_PORT", "ASPNETCORE_HTTPS_PORTS", "DOTNET_HTTPS_PORT")) {
        [Environment]::SetEnvironmentVariable($name, $null, "Process")
    }
    $envText = @(
        "POSTGRES_DB=ecommerce_analytics", "POSTGRES_USER=ecommerce_dev",
        ("POSTGRES_PASSWORD=" + $env:POSTGRES_PASSWORD), ("POSTGRES_PORT=" + $postgresPort)
    ) -join [Environment]::NewLine
    [IO.File]::WriteAllText((Join-Path $fresh ".env"), $envText + [Environment]::NewLine, $encoding)

    Write-Host "Fresh candidate: $sourceCommit"
    Write-Host "Isolated project: $project; PostgreSQL $postgresPort; API $apiPort; Dashboard $dashboardPort."
    $composeAttempted = $true
    Invoke-Native -Tool "docker" -Name "postgres-start" -Arguments @("compose", "-p", $project, "up", "-d", "--wait", "postgres")

    # Reuse the verified build/SQL/test-DB preparation; full .NET suites run in normal CI.
    & (Join-Path $fresh "scripts/verify-project.ps1") -PrepareOnly
    $pipelineDirectory = Get-ChildItem -LiteralPath (Join-Path $fresh "artifacts/verification") -Directory |
        Sort-Object Name -Descending | Select-Object -First 1
    if ($null -eq $pipelineDirectory) { throw "Missing prepare-only evidence." }
    $pipelineSummary = Get-Content -LiteralPath (Join-Path $pipelineDirectory.FullName "summary.json") -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($pipelineSummary.SourceCommit -ne $sourceCommit -or $pipelineSummary.RunSucceeded -ne $true -or
        $pipelineSummary.Mode -ne "prepare-only" -or @($pipelineSummary.Steps).Count -ne 14) {
        throw "Unexpected prepare-only result."
    }
    foreach ($step in $pipelineSummary.Steps) {
        if ($null -eq $step.ExitCode -or $step.ExitCode -ne 0) { throw "A prepare-only step failed." }
    }

    $postgresUser = [string](& (Join-Path $fresh "scripts/set-local-dev-connection.ps1"))
    Invoke-Native -Tool "dotnet" -Name "dev-migrations" -Arguments @(
        "run", "--project", "src/ECommerceAnalytics.Migrations", "-c", "Release", "--no-build", "--no-restore"
    )
    Invoke-Native -Tool "dotnet" -Name "dev-migrations-check" -Arguments @(
        "run", "--project", "src/ECommerceAnalytics.Migrations", "-c", "Release", "--no-build", "--no-restore", "--", "--check"
    )
    $seed = Get-Content -LiteralPath "database/seeds/0001_reference_dataset.sql" -Raw -Encoding UTF8
    if ([string]::IsNullOrWhiteSpace($seed)) { throw "Empty reference seed." }
    $guard = @'
DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics' THEN
        RAISE EXCEPTION 'Release demo seed requires ecommerce_analytics in the isolated release project.';
    END IF;
END;
$$;
'@
    Invoke-Native -Tool "docker" -Name "dev-seed" -InputText ($guard + [Environment]::NewLine + $seed) -Arguments @(
        "compose", "-p", $project, "exec", "-T", "postgres", "psql", "-X",
        "-v", "ON_ERROR_STOP=1", "-P", "pager=off", "-U", $postgresUser, "-d", "ecommerce_analytics"
    )
    Invoke-Native -Tool "dotnet" -Name "dev-summary-refresh" -Arguments @(
        "run", "--project", "tools/ECommerceAnalytics.RevenueSummaryRefresh", "-c", "Release",
        "--no-build", "--no-restore", "--", "--database", "ecommerce_analytics", "--timeout-seconds", "30"
    )

    $dotnetPath = (Get-Command dotnet).Source
    $apiProcess = Start-Process -FilePath $dotnetPath -WorkingDirectory (Join-Path $fresh "src/ECommerceAnalytics.Api") -ArgumentList @(
        "bin/Release/net10.0/ECommerceAnalytics.Api.dll", "--urls", $apiUrl
    ) -RedirectStandardOutput (Join-Path $logs "api-stdout.txt") -RedirectStandardError (Join-Path $logs "api-stderr.txt") -PassThru
    Wait-Healthy $apiProcess "$apiUrl/health/ready"
    foreach ($route in @("live", "ready")) {
        $response = Get-CheckedResponse "health-$route" "$apiUrl/health/$route"
        $health = $response.Content | ConvertFrom-Json
        if ($health.status -ne "healthy") { throw "Unhealthy health-$route response." }
    }
    $query = "startDate=2026-01-01&endDate=2026-04-01&interval=monthly"
    $live = (Get-CheckedResponse "live-revenue" "$apiUrl/api/analytics/revenue?$query").Content | ConvertFrom-Json
    Assert-Revenue $live "Live revenue"
    $summary = (Get-CheckedResponse "materialized-revenue" "$apiUrl/api/analytics/revenue/summary?$query").Content | ConvertFrom-Json
    Assert-Revenue $summary "Materialized revenue"
    if ($summary.dataSource -ne "materialized" -or $summary.snapshot.version -lt 1) { throw "Missing snapshot metadata." }

    $env:AnalyticsApi__BaseUrl = $apiUrl + "/"
    $dashboardProcess = Start-Process -FilePath $dotnetPath -WorkingDirectory (Join-Path $fresh "src/ECommerceAnalytics.Dashboard") -ArgumentList @(
        "bin/Release/net10.0/ECommerceAnalytics.Dashboard.dll", "--urls", $dashboardUrl
    ) -RedirectStandardOutput (Join-Path $logs "dashboard-stdout.txt") -RedirectStandardError (Join-Path $logs "dashboard-stderr.txt") -PassThru
    Wait-Healthy $dashboardProcess "$dashboardUrl/"
    $routes = @(
        @{ Path = "/"; Name = "overview"; Markers = @("650,00", "130,00") },
        @{ Path = "/products"; Name = "products"; Markers = @("REF-P001", "280,00", "430,00") },
        @{ Path = "/customers"; Name = "customers"; Markers = @("REF-C001", "375,00", "REF-C003") },
        @{ Path = "/cohorts"; Name = "cohorts"; Markers = @("Ocak 2026", "heat-high") }
    )
    $overviewHtml = $null
    foreach ($route in $routes) {
        $response = Get-CheckedResponse ("dashboard-" + $route.Name) ($dashboardUrl + $route.Path)
        $html = [string]$response.Content
        foreach ($marker in $route.Markers) {
            if (-not $html.Contains($marker)) { throw "Missing expected demo marker '$marker' on $($route.Name)." }
        }
        if ($route.Name -eq "overview") { $overviewHtml = $html }
    }
    foreach ($asset in @(
        @{ Name = "dashboard-scoped-css"; Pattern = 'href="([^"]*ECommerceAnalytics[.]Dashboard[^"]*[.]css[^"]*)"' },
        @{ Name = "dashboard-blazor-script"; Pattern = 'src="([^"]*blazor[.]web[^"]*[.]js[^"]*)"' }
    )) {
        $match = [regex]::Match($overviewHtml, $asset.Pattern)
        if (-not $match.Success) { throw "Missing $($asset.Name) reference." }
        $assetPath = [Net.WebUtility]::HtmlDecode($match.Groups[1].Value)
        $assetUrl = [Uri]::new([Uri]($dashboardUrl + "/"), $assetPath).AbsoluteUri
        $assetResponse = Get-CheckedResponse $asset.Name $assetUrl
        if ($asset.Name -eq "dashboard-scoped-css" -and
            -not ([string]$assetResponse.Content).Contains(".mobile-cohorts")) { throw "Cohort scoped CSS is missing." }
    }
    $succeeded = $true
}
catch {
    $failure = $_.Exception.Message
    throw
}
finally {
    foreach ($applicationProcess in @($dashboardProcess, $apiProcess)) {
        if ($null -ne $applicationProcess) {
            try {
                if (-not $applicationProcess.HasExited) {
                    Stop-Process -InputObject $applicationProcess -ErrorAction Stop
                    if (-not $applicationProcess.WaitForExit(5000)) { throw "Application cleanup timed out." }
                }
            }
            catch { $cleanupSucceeded = $false }
        }
    }
    if ($composeAttempted -and $cloneLocationPushed) {
        try {
            if (-not $project.StartsWith("ecommerce-release-")) { throw "Unexpected cleanup project." }
            Invoke-Native -Tool "docker" -Name "postgres-stop" -Arguments @("compose", "-p", $project, "down")
        }
        catch { $cleanupSucceeded = $false }
    }
    if ($cloneLocationPushed) {
        $pipelineEvidence = Join-Path $fresh "artifacts/verification"
        if (Test-Path -LiteralPath $pipelineEvidence) {
            try { Copy-Item -LiteralPath $pipelineEvidence -Destination (Join-Path $logs "pipeline") -Recurse -Force }
            catch { $cleanupSucceeded = $false }
        }
        Pop-Location
    }
    if (-not $cleanupSucceeded) { $succeeded = $false }
    foreach ($name in $environmentNames) {
        [Environment]::SetEnvironmentVariable($name, $savedEnvironment[$name], "Process")
    }
    [Console]::OutputEncoding = $savedConsole
    $OutputEncoding = $savedOutput
    Pop-Location
    $record = [ordered]@{
        Issue = 50; CandidateCommit = $sourceCommit
        RecordedAtUtc = [DateTime]::UtcNow.ToString("o")
        Succeeded = $succeeded; CleanupSucceeded = $cleanupSucceeded; Failure = $failure
        FreshClone = $fresh; ComposeProject = $project
        Ports = @{ PostgreSql = $postgresPort; Api = $apiPort; Dashboard = $dashboardPort }
        Commands = @($commands.ToArray()); HttpChecks = @($checks.ToArray())
        PreparationMode = "prepare-only"; FullDotnetSuitesRerun = $false
        PreparationSucceeded = $(if ($null -ne $pipelineSummary) { $pipelineSummary.RunSucceeded } else { $false })
        HostedCiMustBeVerifiedSeparately = $true
        BrowserInteractionAutomationPerformed = $false
        VolumeDeletionPerformed = $false; TagOrReleaseCreated = $false
    } | ConvertTo-Json -Depth 10
    Write-Log "summary.json" $record
    Write-Host "Logs: $logs"
    Write-Host "Retained fresh clone and isolated volume for inspection. No original project volume was removed."
}
if (-not $succeeded) { throw "Release verification or cleanup did not complete successfully." }
Write-Host "PASS: Clean clone, isolated PostgreSQL, preparation, API, summary and four Dashboard routes verified."
