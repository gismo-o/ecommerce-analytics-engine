param(
    [ValidateNotNullOrEmpty()]
    [string]$DatabaseUser = "ecommerce_dev"
)
$ErrorActionPreference = "Stop"
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$sqlPath = Join-Path $root "benchmarks/sql/0026_completed_orders_partitioning_experiment.sql"
$sql = Get-Content -LiteralPath $sqlPath -Raw -Encoding UTF8
$stamp = [DateTime]::UtcNow.ToString("yyyyMMddTHHmmssfffZ")
$directory = Join-Path $root "benchmarks/results/medium/completed-orders-partitioning/$stamp"
New-Item -ItemType Directory -Path $directory | Out-Null
$encoding = [Text.UTF8Encoding]::new($false)
$savedConsole = [Console]::OutputEncoding
$savedOutput = $OutputEncoding
$sourceCommit = $null
$exitCode = $null
$succeeded = $false
$pruningValidated = $false
$rows = @()
$statistics = @()
$context = $null
$validation = $null
$cleanup = $null

function Write-Json([string]$Name, $Value) {
    $json = ConvertTo-Json -InputObject $Value -Depth 100
    [IO.File]::WriteAllText((Join-Path $directory $Name), $json + "`n", $encoding)
}
function Read-TaggedJson([string]$Tag, [string]$Raw) {
    $matchesForTag = [regex]::Matches($Raw, ('(?m)^' + [regex]::Escape($Tag) + '\|(?<json>[^\r\n]+)'))
    if ($matchesForTag.Count -ne 1) { throw "Expected exactly one $Tag record. Inspect console.txt." }
    return ConvertFrom-Json -InputObject $matchesForTag[0].Groups['json'].Value -ErrorAction Stop
}
function Get-PlanNodes($Node) {
    if ($null -eq $Node) { return }
    $Node
    foreach ($child in @($Node.Plans)) { Get-PlanNodes -Node $child }
}

Push-Location $root
try {
    [Console]::OutputEncoding = $encoding
    $OutputEncoding = $encoding
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot read source commit." }
    [IO.File]::WriteAllText((Join-Path $directory "executed.sql"), $sql, $encoding)
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        $lines = @(
            $sql | docker compose exec -T postgres psql -X -q -A -t `
                -v ON_ERROR_STOP=1 -P pager=off -U $DatabaseUser `
                -d ecommerce_analytics_benchmark 2>&1 |
                ForEach-Object { $_.ToString() }
        )
        $exitCode = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $savedPreference }
    $raw = ($lines -join "`n") + "`n"
    [IO.File]::WriteAllText((Join-Path $directory "console.txt"), $raw, $encoding)
    if ($exitCode -ne 0) {
        $lines | Select-Object -Last 15 | Out-Host
        throw "Partition experiment failed. The psql session ended; inspect console.txt."
    }
    $context = Read-TaggedJson -Tag "CONTEXT" -Raw $raw
    $validation = Read-TaggedJson -Tag "VALIDATION" -Raw $raw
    $cleanup = Read-TaggedJson -Tag "CLEANUP" -Raw $raw
    Write-Json -Name "context.json" -Value $context
    Write-Json -Name "validation.json" -Value $validation
    Write-Json -Name "cleanup.json" -Value $cleanup
    if ($context.database -ne "ecommerce_analytics_benchmark" -or $context.copiedCompletedOrders -ne 80114 -or
        $context.partitionedStorage.leafCount -ne 13 -or $validation.copiesMatch -ne $true -or
        $validation.copiedRows -ne 80114 -or $validation.rangeChecksPassed -ne 4) {
        throw "Dataset/copy/range validation did not pass."
    }
    if ($cleanup.experimentSchemaRemoved -ne $true -or
        $cleanup.sourceOrders -ne 100000 -or $cleanup.sourceOrderItems -ne 300070) {
        throw "Rollback/source-count verification failed. Inspect cleanup.json."
    }
    $blocks = [regex]::Matches($raw, '(?ms)^PLAN_BEGIN\|(?<name>[a-z0-9-]+)\n(?<json>.*?)^PLAN_END\|\k<name>\r?$')
    if ($blocks.Count -ne 12) { throw "Expected 12 JSON plan blocks; inspect console.txt." }
    $seen = @{}
    foreach ($block in $blocks) {
        $name = $block.Groups['name'].Value
        if ($seen.ContainsKey($name) -or $name -notmatch '^(month|year)-(heap|partitioned)-(warmup|run-0[12])$') {
            throw "Unexpected or duplicated plan name: $name"
        }
        $seen[$name] = $true
        $parts = $name.Split('-')
        $parsed = ConvertFrom-Json -InputObject $block.Groups['json'].Value -ErrorAction Stop
        $documents = @($parsed)
        if ($documents.Count -ne 1) { throw "Expected one EXPLAIN document for $name." }
        $document = $documents[0]
        Write-Json -Name "$name-plan.json" -Value $documents
        $nodes = @(Get-PlanNodes -Node $document.Plan)
        $leaves = @($nodes | Where-Object {
            $_.'Relation Name' -like 'orders_monthly_*' -and $_.'Actual Loops' -gt 0
        } | ForEach-Object { $_.'Relation Name' } | Sort-Object -Unique)
        if ($parts[1] -eq "partitioned") {
            $expectedLeaves = @("orders_monthly_202501")
            if ($parts[0] -eq "year") {
                $expectedLeaves = @(1..12 | ForEach-Object { "orders_monthly_2025{0:D2}" -f $_ })
            }
            if ($leaves.Count -ne $expectedLeaves.Count) { throw "Unexpected scanned partition count for $name." }
            if (@(Compare-Object -ReferenceObject $expectedLeaves -DifferenceObject $leaves).Count -ne 0) {
                throw "Unexpected scanned partition names for $name."
            }
        }
        else {
            $heapScans = @($nodes | Where-Object { $_.'Relation Name' -eq 'orders_heap' -and $_.'Actual Loops' -gt 0 })
            if ($heapScans.Count -lt 1 -or $leaves.Count -ne 0) { throw "Expected the heap copy scan for $name." }
        }
        $rows += [pscustomobject]@{
            Name = $name
            Scenario = $parts[0]
            Variant = $parts[1]
            Warmup = ($parts[2] -eq "warmup")
            PlanningMs = $document.'Planning Time'
            ExecutionMs = $document.'Execution Time'
            ScannedPartitions = @($leaves)
            SharedHits = [long]$document.Plan.'Shared Hit Blocks'
            SharedReads = [long]$document.Plan.'Shared Read Blocks'
            TempReads = [long]$document.Plan.'Temp Read Blocks'
            TempWrites = [long]$document.Plan.'Temp Written Blocks'
        }
        Write-Host ("{0}: {1} ms; scanned partition leaves: {2}" -f $name, $document.'Execution Time', $leaves.Count)
    }
    $pruningValidated = $true
    foreach ($scenario in @("month", "year")) {
        foreach ($variant in @("heap", "partitioned")) {
            $measured = @($rows | Where-Object { $_.Scenario -eq $scenario -and $_.Variant -eq $variant -and -not $_.Warmup })
            $warmup = @($rows | Where-Object { $_.Scenario -eq $scenario -and $_.Variant -eq $variant -and $_.Warmup })
            if ($measured.Count -ne 2 -or $warmup.Count -ne 1) { throw "Expected one warmup and two measurements for $scenario/$variant." }
            $times = $measured | Measure-Object -Property ExecutionMs -Average -Minimum -Maximum
            $statistics += [pscustomobject]@{
                Scenario = $scenario
                Variant = $variant
                Count = $measured.Count
                MeanMs = [math]::Round($times.Average, 3)
                MinMs = $times.Minimum
                MaxMs = $times.Maximum
            }
        }
    }
    Write-Json -Name "plan-metrics.json" -Value $rows
    Write-Json -Name "measured-summary.json" -Value $statistics
    $statistics | Format-Table -AutoSize | Out-Host
    $succeeded = $true
    Write-Host "PASS: Copies/results match; month scans 1 leaf, year scans 12; experiment rolled back and source counts unchanged."
}
finally {
    [Console]::OutputEncoding = $savedConsole
    $OutputEncoding = $savedOutput
    Pop-Location
    $summary = [ordered]@{
        Issue = 45
        SourceCommit = $sourceCommit
        RecordedAtUtc = [DateTime]::UtcNow.ToString("o")
        Database = "ecommerce_analytics_benchmark"
        ExitCode = $exitCode
        RunSucceeded = $succeeded
        PruningValidated = $pruningValidated
        Context = $context
        Validation = $validation
        Cleanup = $cleanup
        MeasuredSummary = @($statistics)
        Plans = @($rows)
        SqlSha256 = (Get-FileHash -LiteralPath $sqlPath -Algorithm SHA256).Hash
        RunnerSha256 = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash
    }
    Write-Json -Name "summary.json" -Value $summary
    Write-Host "Logs: $directory"
}
