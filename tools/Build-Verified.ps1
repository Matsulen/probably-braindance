#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$GameManagedDir,
    [string]$SampleSaveDirectory = ""
)
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
$root = Split-Path -Parent "$PSScriptRoot"
$manifest = ([xml](Get-Content -LiteralPath "$root\mod\manifest.xml" -Raw)).Manifest
$version = $manifest.ModVersion
if ($manifest.ID -ne "braindance_expansion" -or $version -notmatch '^\d+\.\d+\.\d+(?:\.\d+)?(?:-[A-Za-z0-9]+(?:[.-][A-Za-z0-9]+)*)?$') {
    throw "Unexpected manifest ID or version"
}
$builders = @(Get-ChildItem -LiteralPath "$root" -File -Filter "build-$version-*.ps1")
if ($builders.Count -ne 1) { throw "Expected one build-$version-*.ps1 in this worktree" }
$managed = (Resolve-Path -LiteralPath "$GameManagedDir").Path
$run = Join-Path "$root" ("stage\" + $version + "-" + (Get-Date -Format "yyyyMMdd-HHmmss-fff"))
$raw = Join-Path "$run" "raw\braindance_expansion"
$package = Join-Path "$run" "package\braindance_expansion"
$builder = $builders[0].FullName
if (Test-Path -LiteralPath "$run") { throw "Stage already exists" }
if ($SampleSaveDirectory) {
    $SampleSaveDirectory = (Resolve-Path -LiteralPath "$SampleSaveDirectory").Path
    if (!(Get-ChildItem -LiteralPath "$SampleSaveDirectory" -File -Filter "save_*.es3" | Select-Object -First 1)) {
        throw "No save_*.es3 in the supplied read-only sample directory"
    }
}
& "$builder" -GameManagedDir "$managed" -StageRoot "$run\raw" -SampleSaveDirectory "$SampleSaveDirectory"
if ($LASTEXITCODE -ne 0) { throw "Build or regression failure" }

# Only runtime resources belong in the upload. Reject new file types for explicit review.
$notes = @("Config/文案编辑说明.md", "Textures/Effects/black-lamp-neon-b.md")
$files = Get-ChildItem -LiteralPath "$raw" -File -Recurse -Force
foreach ($file in $files) {
    $rel = [IO.Path]::GetRelativePath("$raw", $file.FullName).Replace("\","/")
    if ($rel -in $notes) { continue }
    if ($rel -notmatch '^(BraindanceExpansion\.dll|manifest\.xml|Config/Balance\.cfg|Localization/(zh|en|ja|ru|es|pl)\.csv|(Books|Data)/.+\.json|Textures/.+\.png)$') {
        throw "Review unexpected resource before packaging: $rel"
    }
    $target = Join-Path "$package" "$rel"
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName("$target")) | Out-Null
    Copy-Item -LiteralPath "$($file.FullName)" -Destination "$target"
}
Copy-Item -LiteralPath "$root\release\preview.png" -Destination "$package\preview.png"
foreach ($file in @("Config\Balance.cfg","Localization\zh.csv","Localization\en.csv","Localization\ja.csv","Localization\ru.csv","Localization\es.csv","Localization\pl.csv","manifest.xml")) {
    if ((Get-FileHash -LiteralPath "$root\mod\$file").Hash -ne (Get-FileHash -LiteralPath "$package\$file").Hash) {
        throw "Source changed during build: $file"
    }
}
$dll = Join-Path "$package" "BraindanceExpansion.dll"
foreach ($test in @("release-audit","harmony-checks","mod-probe")) {
    $arg = if ($test -eq "mod-probe") { $package } else { $dll }
    & "dotnet" run --project "$root\qa\$test" -c Release -p:UseSharedCompilation=false -- "$managed" "$arg"
    if ($LASTEXITCODE -ne 0) { throw "Failed package test: $test" }
}
$zip = Join-Path "$run" "Braindance-Expansion-$version-Workshop.zip"
[IO.Compression.ZipFile]::CreateFromDirectory("$package","$zip",[IO.Compression.CompressionLevel]::Optimal,$true)
$hashes = foreach ($f in Get-ChildItem -LiteralPath "$package" -File -Recurse | Sort-Object FullName) {
    (Get-FileHash -LiteralPath "$($f.FullName)").Hash + "  " + [IO.Path]::GetRelativePath("$package",$f.FullName).Replace("\","/")
}
$hashes | Set-Content -LiteralPath "$run\SHA256SUMS.txt" -Encoding utf8NoBOM
Write-Output "Verified local package ($($hashes.Count) files) $package"
Write-Output "Local archive $zip"
