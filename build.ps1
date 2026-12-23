<#
  Builds Spire Lounge and runs its unit tests (Windows).

    .\build.ps1
    .\build.ps1 -NoTest
    .\build.ps1 -GameDir "<folder of SlayTheSpire2.exe>"     when the game is not in a Steam library of this PC

  Result: dist\SpireLounge\ (SpireLounge.dll, SpireLounge.json).

  The mod is compiled against an API shell of your game, made here in .refs\ (scripts\refs.ps1): the game's assemblies
  with all code, text and data removed. Don't commit or share it. With shells of both the public and the beta branch
  there, the mod is built against the public one, compiled against the other too, and every game member the DLL uses is
  looked up in both.

  Tool and package caches go to .tools\, not into your user folder.
#>
[CmdletBinding()]
param([switch]$NoTest, [string]$GameDir)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
if (-not $GameDir) { $GameDir = & (Join-Path $root "scripts\game-dir.ps1") }

New-Item -ItemType Directory -Force -Path (Join-Path $root ".tools\dotnethome"), (Join-Path $root ".tools\nuget") | Out-Null
$env:DOTNET_CLI_HOME = Join-Path $root ".tools\dotnethome"
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = "false"
$env:NUGET_PACKAGES = Join-Path $root ".tools\nuget"
$env:NUGET_HTTP_CACHE_PATH = Join-Path $root ".tools\nuget-http"
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $root ".tools\nuget-plugins"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = "true" # no workload download into the temp folder on each build

function Invoke-Dotnet([string]$what) {
    & dotnet @args -c Release -nodeReuse:false | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$what failed" }
}

$dataDir = Join-Path $GameDir "data_sts2_windows_x86_64"
if (-not (Test-Path -LiteralPath (Join-Path $dataDir "sts2.dll"))) {
    throw "sts2.dll not found under '$dataDir'. Pass -GameDir with your Slay the Spire 2 folder."
}

# 1. API shells: made on the first build, renewed when Steam updated the game.
Invoke-Dotnet "refshell build" build (Join-Path $root "tools\refshell\refshell.csproj")
$refs = Join-Path $root "scripts\refs.ps1"
$plan = $null
try { & $refs sync -GameDir $GameDir; $plan = & $refs plan -GameDir $GameDir }
catch { Write-Warning "no API shell ($($_.Exception.Message)) - building against the game itself" }
$against = if ($plan) { $plan.Dist.Dir } else { $dataDir }
$name = if ($plan) { "$($plan.Dist.Branch) $($plan.Dist.Version)" } else { $GameDir }

# 2. The mod.
$mod = Join-Path $root "src\SpireLounge\SpireLounge.csproj"
Invoke-Dotnet "build" build $mod "-p:Sts2DataDir=$against"
if ($plan) {
    foreach ($other in $plan.Others) {
        Invoke-Dotnet "compiling against $($other.Branch) $($other.Version)" build $mod "-p:Sts2DataDir=$($other.Dir)" "-p:Sts2RefCheck=$($other.Branch)"
    }
    Invoke-Dotnet "apicheck build" build (Join-Path $root "tools\apicheck\apicheck.csproj")
    foreach ($game in @($plan.Dist) + @($plan.Others)) {
        & (Join-Path $root "tools\apicheck\bin\Release\net9.0\apicheck.exe") $game.Dir (Join-Path $root "dist\SpireLounge\SpireLounge.dll")
        if ($LASTEXITCODE -ne 0) { throw "the mod uses game members missing in $($game.Branch) $($game.Version) (MISSING lines above)" }
    }
}

# 3. Unit tests: nothing from the game in them.
if (-not $NoTest) {
    foreach ($tests in "SpireLounge.Core.Tests", "RefShell.Tests") {
        Invoke-Dotnet $tests test (Join-Path $root "tests\$tests\$tests.csproj")
    }
}

Write-Host ""
Write-Host "Built against $($name): $(Join-Path $root 'dist\SpireLounge')"
