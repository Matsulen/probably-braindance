#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$ExpansionDll,
    [Parameter(Mandatory)][string]$BillboardDll,
    [string]$Python = "python.exe",
    [string]$OutputDirectory = "",
    [switch]$Baseline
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
$manifest = foreach ($path in "$bd","$bb","$managed\Assembly-CSharp.dll","$managed\0Harmony.dll","$PSScriptRoot\Coexist.cs","$PSScriptRoot\mono_host.py") {
    (Get-FileHash -LiteralPath "$path").Hash + "  " + [IO.Path]::GetFileName("$path")
}
$manifest | Set-Content -LiteralPath "$dest\inputs.sha256" -Encoding utf8NoBOM
$modes = @("solo","bdfirst","adfirst","late")
if (!$Baseline) { $modes += "publiconly" }
$failed = @()
Push-Location -LiteralPath "$dest"
try {
    foreach ($mode in $modes) {
        & "$Python" -I -B "$PSScriptRoot\mono_host.py" "$game" "$dest\Coexist.exe" "$managed" "$bd" "$bb" "$mode" *> "$dest\$mode.log"
        $code = $LASTEXITCODE
        $result = Get-Content -LiteralPath "$dest\$mode.log" | Where-Object { $_ -match "^RESULT " }
        Write-Output "$mode $result"
        if ($code -or $result -notmatch " failures=0$" -or !$result) { $failed += $mode }
    }
} finally {
    Pop-Location
}
if ($failed.Count) { throw "Showcase regressions in $($failed -join ', ') - see $dest" }
