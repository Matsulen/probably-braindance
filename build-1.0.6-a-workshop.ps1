param(
    [string]$GameManagedDir = "D:\Program Files (x86)\Steam\steamapps\common\Probably Stolen\Probably Stolen_Data\Managed",
    [string]$StageRoot = (Join-Path "$PSScriptRoot" "stage\braindance_expansion_v1.0.6-a-workshop"),
    [string]$SampleSaveDirectory = ""
)
$ErrorActionPreference = "Stop"
$env:DOTNET_CLI_HOME = Join-Path "$PSScriptRoot" ".dotnet-home"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"
$managed = (Resolve-Path -LiteralPath "$GameManagedDir").Path
$release = Join-Path "$StageRoot" "braindance_expansion"
if (Test-Path -LiteralPath "$release") {
    $release = Join-Path "$StageRoot" ((Get-Date -Format "yyyyMMdd-HHmmss-fff") + "\braindance_expansion")
}
$bin = Join-Path "$PSScriptRoot" "mod\bin\1.0.6-a-workshop"
function Invoke-ReviewTest([string]$project, [string[]]$parameters) {
    $projectPath = Join-Path "$PSScriptRoot" "$project"
    Write-Output "[$project]"
    & "dotnet" run --project "$projectPath" -c Release -p:UseSharedCompilation=false -- @parameters
    if ($LASTEXITCODE) { throw "Test failed in $project" }
}
Invoke-ReviewTest "state-tests" @()
Invoke-ReviewTest "qa\handbook-checks" @()
Invoke-ReviewTest "qa\rough-cutter-checks" @()
Invoke-ReviewTest "qa\wave-checks" @()
Invoke-ReviewTest "tape-art-tests" @()
& "dotnet" build "$PSScriptRoot\mod\BraindanceExpansion.csproj" -c Release -p:UseSharedCompilation=false -p:EnableSourceControlManagerQueries=false -p:EnableSourceLink=false -p:IncludeSourceRevisionInInformationalVersion=false -p:BraindanceActors=true -p:BraindanceQa=false -p:BraindanceBlackBuyerQa=false -p:BraindanceRepPortraitQa=false -p:BraindanceBetterFeelBatchQa=false "-p:GameManagedDir=$managed" "-p:PathMap=$PSScriptRoot=/_/BraindanceExpansion" -o "$bin"
if ($LASTEXITCODE) { throw "Release build failed" }
New-Item -ItemType Directory -Path "$release" | Out-Null
foreach ($asset in "Books","Config","Data","Localization","Textures","manifest.xml") {
    Copy-Item -LiteralPath (Join-Path "$PSScriptRoot" "mod\$asset") -Destination "$release" -Recurse
}
$dll = Join-Path "$release" "BraindanceExpansion.dll"
Copy-Item -LiteralPath (Join-Path "$bin" "BraindanceExpansion.dll") -Destination "$dll"
foreach ($suite in "release-audit","machine-checks","rental-checks","trade-checks","review-regression") {
    Invoke-ReviewTest "qa\$suite" @("$managed", "$dll")
}
& "dotnet" run --project "$PSScriptRoot\qa\turbo-checks" -c Release -p:UseSharedCompilation=false "-p:GameManagedDir=$managed" -- "$managed" "$dll"
if ($LASTEXITCODE) { throw "Disposable turbo regression failed" }
Invoke-ReviewTest "qa\career-checks" @("$managed", "$dll")
Invoke-ReviewTest "qa\career-checks" @("$managed", "$dll", "purchased")
if ($SampleSaveDirectory) {
    Invoke-ReviewTest "qa\legacy-checks" @("$managed", "$dll", (Resolve-Path -LiteralPath "$SampleSaveDirectory").Path)
}
Write-Output "Verified package $release"
Write-Output (Get-FileHash -LiteralPath "$dll" -Algorithm SHA256).Hash
