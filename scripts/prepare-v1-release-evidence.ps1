[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$candidate = "bff5d35427164aa0bdfd0b530538b3666cee2e5d"
$expectedRecordedAt = "2026-11-05T16:22:00.9055321Z"
$reviewRelative = "docs/verification/v1-release/release-review.json"
$expectedCommands = @("clone", "checkout", "postgres-start", "dev-migrations", "dev-migrations-check", "dev-seed", "dev-summary-refresh", "postgres-stop")
$expectedHttp = @("health-live", "health-ready", "live-revenue", "materialized-revenue", "dashboard-overview", "dashboard-products", "dashboard-customers", "dashboard-cohorts", "dashboard-scoped-css", "dashboard-blazor-script")
$protectedPaths = @("src", "tests", "tools", "database", "global.json", "ECommerceAnalytics.slnx", "compose.yaml", "scripts/verify-project.ps1", "scripts/set-local-dev-connection.ps1", "scripts/verify-release-candidate.ps1")
$encoding = [Text.UTF8Encoding]::new($false)

Push-Location $root
try {
    $branch = (& git branch --show-current).Trim()
    if ($LASTEXITCODE -ne 0 -or $branch -ne "release/v1.0.0") { throw "Use release/v1.0.0." }
    $head = (& git rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw "Cannot read HEAD." }
    git merge-base --is-ancestor $candidate HEAD
    if ($LASTEXITCODE -ne 0) { throw "The verified clean-check candidate is not an ancestor." }
    git diff --quiet $candidate HEAD -- $protectedPaths
    if ($LASTEXITCODE -ne 0) { throw "Installation/runtime inputs changed after the clean check. Review before reusing its evidence." }

    $run = Get-ChildItem -LiteralPath "docs/verification/v1-release" -Directory |
        Sort-Object Name -Descending | Select-Object -First 1
    if ($null -eq $run) { throw "No local release-check run found." }
    $summaryPath = Join-Path $run.FullName "summary.json"
    $summaryText = Get-Content -LiteralPath $summaryPath -Raw -Encoding UTF8
    $timestampMatch = [regex]::Match($summaryText, '"RecordedAtUtc"\s*:\s*"([^"]+)"')
    $summary = $summaryText | ConvertFrom-Json
    if ($summary.Issue -ne 50 -or $summary.CandidateCommit -ne $candidate -or
        $timestampMatch.Groups[1].Value -ne $expectedRecordedAt -or $summary.Succeeded -ne $true -or
        $summary.CleanupSucceeded -ne $true -or $null -ne $summary.Failure -or
        $summary.PreparationMode -ne "prepare-only" -or $summary.PreparationSucceeded -ne $true -or
        $summary.FullDotnetSuitesRerun -ne $false -or $summary.VolumeDeletionPerformed -ne $false -or
        $summary.TagOrReleaseCreated -ne $false) { throw "Expected the reviewed successful clean-check summary." }
    if ($summary.ComposeProject -ne "ecommerce-release-4bb8beb9f5d847cca9399b0c3714b582" -or
        $summary.Ports.PostgreSql -ne 55433 -or $summary.Ports.Api -ne 5356 -or
        $summary.Ports.Dashboard -ne 5380) { throw "Unexpected isolation settings." }
    if (@($summary.Commands).Count -ne $expectedCommands.Count -or @($summary.HttpChecks).Count -ne $expectedHttp.Count) {
        throw "Unexpected native-command or HTTP inventory."
    }
    foreach ($name in $expectedCommands) {
        $matchesForStep = @($summary.Commands | Where-Object { $_.Name -eq $name })
        if ($matchesForStep.Count -ne 1 -or $null -eq $matchesForStep[0].ExitCode -or $matchesForStep[0].ExitCode -ne 0) {
            throw "Missing/failed native step: $name"
        }
    }
    foreach ($name in $expectedHttp) {
        $matchesForStep = @($summary.HttpChecks | Where-Object { $_.Name -eq $name })
        if ($matchesForStep.Count -ne 1 -or $matchesForStep[0].StatusCode -ne 200) { throw "Missing/failed HTTP check: $name" }
    }
    $pipelineFiles = @(Get-ChildItem -LiteralPath (Join-Path $run.FullName "pipeline") -Recurse -File -Filter "summary.json")
    if ($pipelineFiles.Count -ne 1) { throw "Expected one original preparation summary." }
    $pipeline = Get-Content -LiteralPath $pipelineFiles[0].FullName -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($pipeline.SourceCommit -ne $candidate -or $pipeline.Mode -ne "prepare-only" -or
        $pipeline.RunSucceeded -ne $true -or @($pipeline.Steps).Count -ne 14) { throw "Unexpected preparation summary." }
    foreach ($step in $pipeline.Steps) {
        if ($null -eq $step.ExitCode -or $step.ExitCode -ne 0) { throw "Nonzero/missing preparation exit code." }
    }

    $zipRelative = "docs/verification/v1-release/" + $run.Name + "-evidence.zip"
    $archivePath = Join-Path $root $zipRelative
    $allowedIndex = @($zipRelative, $reviewRelative)
    $staged = @(& git diff --cached --name-only)
    if ($LASTEXITCODE -ne 0) { throw "Cannot inspect the index." }
    $modified = @(& git diff --name-only)
    if ($LASTEXITCODE -ne 0) { throw "Cannot inspect tracked changes." }
    foreach ($file in ($staged + $modified)) {
        if ($file -notin $allowedIndex) { throw "Unrelated tracked/staged change: $file" }
    }

    $originalHashes = @{}
    $prefix = $run.FullName.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    $files = @(Get-ChildItem -LiteralPath $run.FullName -Recurse -File -Force | Sort-Object FullName)
    if ($files.Count -lt 10) { throw "Incomplete local evidence directory." }
    foreach ($file in $files) {
        if ($file.Extension -notin @(".txt", ".json", ".sql")) { throw "Unexpected evidence file type: $($file.Name)" }
        $relative = $file.FullName.Substring($prefix.Length).Replace([IO.Path]::DirectorySeparatorChar, [char]47)
        $originalHashes[$relative] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (-not (Test-Path -LiteralPath $archivePath)) {
        [IO.Compression.ZipFile]::CreateFromDirectory($run.FullName, $archivePath, [IO.Compression.CompressionLevel]::Optimal, $false)
    }
    $archive = [IO.Compression.ZipFile]::OpenRead($archivePath)
    $hasher = [Security.Cryptography.SHA256]::Create()
    try {
        $entryCount = 0
        $seenEntries = @{}
        foreach ($entry in $archive.Entries) {
            # Windows PowerShell/.NET Framework may store backslashes in ZIP names.
            $entryPath = $entry.FullName.Replace([char]92, [char]47)
            if ($entryPath.EndsWith("/")) { continue }
            if (-not $originalHashes.ContainsKey($entryPath) -or $seenEntries.ContainsKey($entryPath)) { throw "Unexpected/duplicate ZIP entry: $($entry.FullName)" }
            $seenEntries[$entryPath] = $true
            $stream = $entry.Open()
            try { $digest = [BitConverter]::ToString($hasher.ComputeHash($stream)).Replace("-", "") }
            finally { $stream.Dispose() }
            if ($digest -ne $originalHashes[$entryPath]) { throw "ZIP bytes differ from original evidence: $($entry.FullName)" }
            $entryCount++
        }
        if ($entryCount -ne $originalHashes.Count) { throw "ZIP evidence file count mismatch." }
    }
    finally { $hasher.Dispose(); $archive.Dispose() }

    $record = [ordered]@{
        Issue = 50; CleanCheckCandidate = $candidate; DocumentationCommitBeforeEvidence = $head
        OriginalRecordedAtUtc = $timestampMatch.Groups[1].Value; VerifiedAtUtc = [DateTime]::UtcNow.ToString("o")
        Succeeded = $true; CleanupSucceeded = $true
        NativeCommandsPassed = 8; HttpChecksPassed = 10; PreparationStepsPassed = 14
        FullDotnetSuitesRerun = $false; ApplicationInputsUnchangedSinceCleanCheck = $true
        CandidateCiUrl = "https://github.com/gismo-o/ecommerce-analytics-engine/actions/runs/42057666817"
        CandidateCiCounts = @{ UnitPassed = 55; IntegrationPassed = 221; Failed = 0; Skipped = 0 }
        OriginalRunDirectory = "docs/verification/v1-release/" + $run.Name
        EvidenceZip = $zipRelative; EvidenceZipSha256 = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash
        OriginalEvidenceSha256 = $originalHashes
        ZipContentsVerifiedAgainstOriginalBytes = $true
        TagOrReleaseCreatedByThisHelper = $false
        FinalMainCiAndTagTarget = "Verified separately before publication; tracked in issue #50."
    } | ConvertTo-Json -Depth 10
    [IO.File]::WriteAllText((Join-Path $root $reviewRelative), $record.TrimEnd() + [Environment]::NewLine, $encoding)
    git add -- $reviewRelative
    if ($LASTEXITCODE -ne 0) { throw "Could not stage the release review." }
    git add -f -- $zipRelative
    if ($LASTEXITCODE -ne 0) { throw "Could not stage the exact evidence ZIP." }
    git ls-files --error-unmatch -- $reviewRelative $zipRelative | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Evidence is missing from the index." }
    git diff --cached --check -- $reviewRelative
    if ($LASTEXITCODE -ne 0) { throw "Review JSON whitespace errors." }
    git --no-pager diff --cached --stat
    if ($LASTEXITCODE -ne 0) { throw "Cannot display staged summary." }
    Write-Host "PASS: Original summary, 8 native steps, 10 HTTP checks and 14 preparation steps verified."
    Write-Host "PASS: Raw evidence preserved in a hash-checked ZIP; only release evidence files staged."
    Write-Host "No clean check, .NET suite, database operation, tag or publication was repeated."
}
finally { Pop-Location }
