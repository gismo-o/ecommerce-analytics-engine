$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$path = Join-Path $root "src/ECommerceAnalytics.Api/Program.cs"
$encoding = [Text.UTF8Encoding]::new($false)
$value = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8).TrimStart([char]0xFEFF).Replace("`r`n", "`n")
function Get-TextHash([string]$Text) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Text))).Replace("-", "") }
    finally { $sha.Dispose() }
}
$before = "3B7DFC9287060541BCD333B4926301D4ED161D41284354470D772C2D5427A2C7"
$after = "051CDA6314195E141ADF0895BBCE67BC08AFC553E67D6E58A0359A82DDB67BEE"
$current = Get-TextHash $value
if ($current -eq $after) {
    Write-Host "PASS: Health endpoint registration is already applied."
    return
}
if ($current -ne $before) { throw "Program.cs has other changes. Review them before applying this patch." }
$value = $value.Replace("using ECommerceAnalytics.Api.Background;", "using ECommerceAnalytics.Api.Background;`nusing ECommerceAnalytics.Api.Health;")
$value = $value.Replace("builder.Services.AddOpenApi();", "builder.Services.AddOperationalHealthChecks();`n`nbuilder.Services.AddOpenApi();")
$value = $value.Replace("app.UseHttpsRedirection();", "app.UseHttpsRedirection();`n`napp.MapOperationalHealthEndpoints();")
if ((Get-TextHash $value) -ne $after) { throw "Unexpected patch result. Program.cs was not written." }
[IO.File]::WriteAllText($path, $value, $encoding)
Write-Host "PASS: Health services/endpoints registered in Program.cs."
