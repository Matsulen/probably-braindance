#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$ExpansionDll,
    [Parameter(Mandatory)][string]$BillboardDll,
    [string]$Python = "python.exe",
    [string]$OutputDirectory = "",
    [switch]$Baseline,
    [string]$DonationDll = ""
)
$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $false
$game = (Resolve-Path -LiteralPath "$GameRoot").Path
$bd = (Resolve-Path -LiteralPath "$ExpansionDll").Path
$bb = (Resolve-Path -LiteralPath "$BillboardDll").Path
$managed = "$game\Probably Stolen_Data\Managed"
if (!$OutputDirectory) {
    $OutputDirectory = Join-Path "$PSScriptRoot" ("..\..\stage\showcase-" + (Get-Date -Format "yyyyMMdd-HHmmss-fff"))
}
$dest = [IO.Directory]::CreateDirectory("$OutputDirectory").FullName
if ($dest -match '[^\x00-\x7f]') { throw "Choose an ASCII output path for the standalone Mono host." }
$compiler = & "dotnet" --list-sdks | ForEach-Object {
    if ($_ -match '^(10\.\d+\.\d+) \[(.+)\]') { Join-Path "$($Matches[2])" "$($Matches[1])\Roslyn\bincore\csc.dll" }
} | Select-Object -Last 1
if (!$compiler) { throw "Requires .NET 10 SDK" }
$refs = foreach ($name in "mscorlib","System","System.Core","netstandard","0Harmony","Unity.Burst.Cecil") {
    "/reference:$managed\$name.dll"
}
& "dotnet" "$compiler" /nologo /noconfig /nostdlib+ /langversion:latest /optimize+ /target:exe "/out:$dest\Coexist.exe" @refs "$PSScriptRoot\Coexist.cs"
if ($LASTEXITCODE) { throw "Showcase test compile failed" }
$inputs = @("$bd","$bb","$managed\Assembly-CSharp.dll","$managed\0Harmony.dll",
    "$PSScriptRoot\Coexist.cs","$PSScriptRoot\mono_host.py","$PSCommandPath","$dest\Coexist.exe")
$inputs += "$game\MonoBleedingEdge\EmbedRuntime\mono-2.0-bdwgc.dll"
if ($DonationDll) {
    $donated = (Resolve-Path -LiteralPath "$DonationDll").Path
    $inputs += "$donated"
}
$manifest = foreach ($path in $inputs) {
    (Get-FileHash -LiteralPath "$path").Hash + "  " + [IO.Path]::GetFileName("$path")
}
$manifest | Set-Content -LiteralPath "$dest\inputs.sha256" -Encoding utf8NoBOM
$modes = @("solo","bdfirst","adfirst","late")
if (!$Baseline) { $modes += "publiconly" }
$failed = @()
function Invoke-ShowcaseCheck([string]$Name, [string]$Mode, [int]$Trial = 0) {
    $extra = @()
    if ($Trial) { $extra = @("$donated", "$Trial") }
    & "$Python" -I -B "$PSScriptRoot\mono_host.py" "$game" "$dest\Coexist.exe" "$managed" "$bd" "$bb" "$Mode" @extra *> "$dest\$Name.log"
    $code = $LASTEXITCODE
    $log = Get-Content -LiteralPath "$dest\$Name.log" -Encoding utf8
    $result = @($log | Where-Object { $_ -match "^RESULT " })
    Write-Host "$Name $result"
    if ($code -or $result.Count -ne 1 -or $result[0] -notmatch " failures=0$" -or
        ($log -match "^FAIL |^FATAL|^Unhandled Exception|^\[ERROR\]")) { return $Name }
    if ($Trial) {
        $cases = @($log -match "^CASE .* \| OK$")
        if ($result[0] -notmatch "^RESULT order=$Mode trial=$Trial checks=\d+ cases=(\d+) failures=0$" -or
            [int]$Matches[1] -ne $cases.Count -or $cases.Count -lt 27) { return $Name }
    }
}
Push-Location -LiteralPath "$dest"
try {
    foreach ($mode in $modes) { $failed += @(Invoke-ShowcaseCheck "$mode" "$mode") }
    if ($DonationDll) {
        # B = Braindance, D = Probably Donated, A = PawnshopBillboards.
        # Use a new Mono process per run, with ten distinct fixed random inputs.
        $trial = 0
        foreach ($order in "BD","DB","BDA","DAB","ABD","ADB","BAD","DBA","BD","DB") {
            $trial++
            $name = "donated-{0:D2}-{1}" -f $trial, $order
            $failed += @(Invoke-ShowcaseCheck "$name" "$order" $trial)
        }
    }
} finally {
    Pop-Location
}
if ($failed.Count) { throw "Showcase regressions in $($failed -join ', ') - see $dest" }
