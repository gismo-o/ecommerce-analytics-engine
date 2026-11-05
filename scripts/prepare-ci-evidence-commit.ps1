$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$snapshot = "docs/verification/ci/github-42042289925"
$readme = "docs/verification/ci/README.md"
$helper = "scripts/prepare-ci-evidence-commit.ps1"
$testedCommit = "8b371022baa57fd89e2aec3dc0d43077d2506681"

Push-Location $root
try {
    $branch = (& git branch --show-current).Trim()
    if ($LASTEXITCODE -ne 0 -or $branch -ne "ci/reproducible-tests") { throw "Use ci/reproducible-tests." }
    $head = (& git rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or $head -ne $testedCommit) { throw "Expected the reviewed successful CI commit at HEAD." }
    foreach ($file in @(& git diff --cached --name-only)) {
        if ($file -ne $readme -and $file -ne $helper -and -not $file.StartsWith("$snapshot/")) {
            throw "Unrelated staged file: $file"
        }
    }
    foreach ($file in @(& git diff --name-only)) {
        if ($file -ne $readme -and $file -ne $helper -and -not $file.StartsWith("$snapshot/")) {
            throw "Unrelated modified file: $file"
        }
    }
    $manifest = Get-Content -LiteralPath "$snapshot/evidence-sha256.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    $properties = @($manifest.PSObject.Properties)
    if ($properties.Count -ne 30) { throw "Expected 30 hashed snapshot files." }
    foreach ($property in $properties) {
        $path = Join-Path $snapshot $property.Name
        if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne [string]$property.Value) {
            throw "Evidence hash mismatch: $($property.Name)"
        }
    }
    $run = Get-Content -LiteralPath "$snapshot/github-run.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($run.RunId -ne 42042289925 -or $run.HeadSha -ne $testedCommit -or
        $run.Status -ne "completed" -or $run.Conclusion -ne "success") { throw "Unexpected CI run metadata." }
    $pipeline = "$snapshot/verification/20261105T141000478Z"
    $summary = Get-Content -LiteralPath "$pipeline/summary.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($summary.SourceCommit -ne $testedCommit -or $summary.RunSucceeded -ne $true -or
        $summary.Mode -ne "full" -or @($summary.Steps).Count -ne 17) { throw "Unexpected pipeline summary." }
    foreach ($step in $summary.Steps) {
        if ($null -eq $step.ExitCode -or $step.ExitCode -ne 0) { throw "Nonzero/missing step exit code." }
    }
    foreach ($suite in @("unit", "integration")) {
        [xml]$trx = Get-Content -LiteralPath "$pipeline/$suite/$suite.trx" -Raw -Encoding UTF8
        $manager = [Xml.XmlNamespaceManager]::new($trx.NameTable)
        $manager.AddNamespace("t", $trx.DocumentElement.NamespaceURI)
        $counter = $trx.SelectSingleNode("//t:ResultSummary/t:Counters", $manager)
        $results = @($trx.SelectNodes("//t:UnitTestResult", $manager))
        $expected = $(if ($suite -eq "unit") { 55 } else { 221 })
        if ($null -eq $counter -or [int]$counter.total -ne $expected -or
            [int]$counter.passed -ne $expected -or [int]$counter.failed -ne 0 -or
            [int]$counter.notExecuted -ne 0 -or $results.Count -ne $expected -or
            @($results | Where-Object { $_.outcome -ne "Passed" }).Count -ne 0) {
            throw "Unexpected $suite TRX results."
        }
    }

    git add -- $readme $snapshot $helper
    if ($LASTEXITCODE -ne 0) { throw "Could not stage evidence." }
    foreach ($suite in @("unit", "integration")) {
        $trxPath = "$pipeline/$suite/$suite.trx"
        git add -f -- $trxPath
        if ($LASTEXITCODE -ne 0) { throw "Could not retain ignored TRX: $suite" }
        git ls-files --error-unmatch -- $trxPath | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "TRX is missing from the index: $suite" }
    }
    # Raw artifact files retain their original SQL/console/TRX whitespace and bytes.
    git diff --cached --check -- $readme $helper "$snapshot/github-run.json" "$snapshot/evidence-sha256.json"
    if ($LASTEXITCODE -ne 0) { throw "Review documentation/metadata whitespace errors." }
    git diff --cached --quiet -- src tests tools database global.json ECommerceAnalytics.slnx compose.yaml .github scripts/verify-project.ps1
    if ($LASTEXITCODE -ne 0) { throw "Runtime/test/workflow sources must remain unchanged." }
    git --no-pager diff --cached --stat
    if ($LASTEXITCODE -ne 0) { throw "Cannot show staged files." }
    Write-Host "PASS: Hosted evidence hashes, 17 zero-exit steps and 276 TRX results verified; original TRX files staged."
}
finally { Pop-Location }
