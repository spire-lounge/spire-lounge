<#
  API shells of the game (#126) - Windows only.

    .\scripts\refs.ps1 status                          installs, shells, what build.ps1 compiles against
    .\scripts\refs.ps1 capture                         shell of the game in -GameDir (default: the Steam library one)
    .\scripts\refs.ps1 capture -GameDir <folder>       shell of another install (a SteamCMD folder with the branch the library does not have)
    .\scripts\refs.ps1 capture -Force                  make it again even if the same build is there
    .\scripts\refs.ps1 sync                            renew every shell whose install was updated (build.ps1 does this)

  A shell is the game's managed assemblies with every method body, string literal, resource and data blob zeroed
  (tools/refshell): names, signatures, fields and constants only. build.ps1 builds dist\ against the public shell,
  whatever branch is installed (#161; without one, against the game in -GameDir), and compiles once more against the
  latest shell of every OTHER Steam branch, so one Workshop DLL is checked against public and beta.

  Shells live in <main checkout>\.refs\<branch>\<game version>\ with meta.txt (branch, version, Steam buildid, date,
  source install). .refs\ is git-ignored and shared by every worktree. Never commit, upload or hand out a shell.

  An install is a game folder with a Steam manifest: a Steam library game (<library>\steamapps\common\<game>, manifest
  two folders up) or a SteamCMD one (+force_install_dir <dir>: manifest in <dir>\steamapps). Branch = the manifest's
  BetaKey (public when none), build = its buildid, version = release_info.json. Every install a shell came from is
  checked again on each sync, so an update in the SteamCMD folder renews its branch's shell by itself.

  Game folder: -GameDir, else $env:STS2_GAME_DIR, else the Steam library that holds the game (scripts\game-dir.ps1).
  Shell folder: -RefsDir, else $env:STS2_REFS_DIR, else <main checkout>\.refs.
  Used by build.ps1 as: & refs.ps1 sync -GameDir <dir>; & refs.ps1 plan -GameDir <dir> (returns an object, prints nothing).
  Reads game folders only; writes .refs\ and one line in .git\info\exclude.
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)][ValidateSet("status", "capture", "sync", "plan")][string]$Command = "status",
    [string]$GameDir,
    [string]$RefsDir,
    [switch]$Force
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$AppId = "2868840"

if (-not $GameDir) { $GameDir = & (Join-Path $PSScriptRoot "game-dir.ps1") }

function Get-FullPath([string]$path) {
    # Absolute: .NET calls resolve relative paths against the process folder, not PowerShell's.
    [System.IO.Path]::GetFullPath([System.IO.Path]::Combine((Get-Location).ProviderPath, $path)).TrimEnd('\')
}

# The shared .git folder of this repository. Nothing when git or a repository is missing (source from a ZIP), or when
# this folder only lies inside another repository.
function Get-GitDir {
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) { return }
    $ErrorActionPreference = "Continue" # in here only: Windows PowerShell throws on what git writes to stderr
    $r = @(& git -C $root rev-parse --path-format=absolute --git-common-dir --show-prefix 2>$null)
    if ($LASTEXITCODE -eq 0 -and $r[0] -and -not $r[1]) { return $r[0].Trim() }
}

function Get-RefsRoot {
    $given = if ($RefsDir) { $RefsDir } elseif ($env:STS2_REFS_DIR) { $env:STS2_REFS_DIR } else { "" }
    if ($given) { return Get-FullPath $given }
    # The main checkout (parent of the shared .git), so every worktree sees the same shells.
    $common = Get-GitDir
    if ($common) { return Join-Path (Split-Path $common -Parent) ".refs" }
    return Join-Path $root ".refs"
}

# .gitignore has .refs/, but a checkout of an older commit does not: keep shells out of git there too.
function Add-GitExclude {
    $common = Get-GitDir
    if (-not $common) { return }
    $exclude = Join-Path $common "info\exclude"
    if ((Test-Path $exclude) -and (Get-Content -LiteralPath $exclude | Where-Object { $_ -eq ".refs/" })) { return }
    New-Item -ItemType Directory -Force -Path (Split-Path $exclude -Parent) | Out-Null
    $raw = if (Test-Path $exclude) { [System.IO.File]::ReadAllText($exclude) } else { "" }
    $lead = if ($raw.Length -gt 0 -and -not $raw.EndsWith("`n")) { "`n" } else { "" }
    [System.IO.File]::AppendAllText($exclude, "$lead.refs/`n")
}

# The Steam manifest of a game folder: SteamCMD (<dir>\steamapps) first, then a Steam library (<library>\steamapps).
function Find-Manifest([string]$dir) {
    $name = "appmanifest_$AppId.acf"
    foreach ($c in @((Join-Path (Join-Path $dir "steamapps") $name), (Join-Path (Split-Path (Split-Path $dir -Parent) -Parent) $name))) {
        if (Test-Path -LiteralPath $c) { return $c }
    }
    return $null
}

# One install: branch, buildid, version. Throws with the reason when the folder is not a usable install.
function Get-Install([string]$dir) {
    $dir = Get-FullPath $dir
    $dataDir = Join-Path $dir "data_sts2_windows_x86_64"
    if (-not (Test-Path (Join-Path $dataDir "sts2.dll"))) { throw "sts2.dll not found under '$dataDir' (set -GameDir or `$env:STS2_GAME_DIR)" }
    $acf = Find-Manifest $dir
    if (-not $acf) { throw "no Steam manifest (appmanifest_$AppId.acf) for $dir - neither $dir\steamapps (SteamCMD) nor two folders up (Steam library)" }
    $text = Get-Content -Raw -LiteralPath $acf
    $buildId = if ($text -match '"buildid"\s+"(\d+)"') { $Matches[1] } else { throw "no buildid in $acf" }
    $mounted = if ($text -match '(?s)"MountedConfig"\s*\{[^}]*?"BetaKey"\s+"([^"]*)"') { $Matches[1] } else { "" }
    $wanted = if ($text -match '(?s)"UserConfig"\s*\{[^}]*?"BetaKey"\s+"([^"]*)"') { $Matches[1] } else { "" }
    $state = if ($text -match '"StateFlags"\s+"(\d+)"') { [int]$Matches[1] } else { 0 }
    if (-not $mounted) { $mounted = if ($wanted) { $wanted } else { "public" } }
    if (-not $wanted) { $wanted = $mounted }
    $version = "unknown"; $commit = ""
    $info = Join-Path $dir "release_info.json"
    if (Test-Path $info) {
        $j = Get-Content -Raw -LiteralPath $info | ConvertFrom-Json
        if ($j.version) { $version = [string]$j.version }
        if ($j.commit) { $commit = [string]$j.commit }
    }
    [pscustomobject]@{
        Dir = $dir; DataDir = $dataDir; Manifest = $acf
        Branch = ($mounted -replace '[^A-Za-z0-9._-]', '_'); WantedBranch = $wanted; BuildId = [long]$buildId
        Version = ($version -replace '[^A-Za-z0-9._-]', '_'); Commit = $commit
        # StateFlags: 4 fully installed; 2 update required, 256/512/1024 update running/paused/started.
        Ready = (($state -band 4) -ne 0) -and (($state -band (2 + 256 + 512 + 1024)) -eq 0)
    }
}

function Read-Meta([string]$dir) {
    $file = Join-Path $dir "meta.txt"
    if (-not (Test-Path $file)) { return $null }
    $m = @{}
    foreach ($line in Get-Content -LiteralPath $file) {
        if ($line -match '^([a-z]+)=(.*)$') { $m[$Matches[1]] = $Matches[2] }
    }
    if (-not $m.branch -or -not $m.buildid -or -not (Test-Path (Join-Path $dir "sts2.dll"))) { return $null }
    $sourceGame = if ($m.source) { Split-Path $m.source -Parent } else { "" }
    [pscustomobject]@{ Branch = $m.branch; Version = $m.version; BuildId = [long]$m.buildid; Captured = $m.captured; Dir = $dir; SourceGame = $sourceGame }
}

# Latest shell (highest buildid) per branch.
function Get-Shells([string]$refs) {
    if (-not (Test-Path $refs)) { return @() }
    $all = foreach ($b in Get-ChildItem -LiteralPath $refs -Directory) {
        if ($b.Name.StartsWith(".")) { continue }
        foreach ($v in Get-ChildItem -LiteralPath $b.FullName -Directory) { Read-Meta $v.FullName }
    }
    @($all | Where-Object { $_ } | Group-Object Branch | ForEach-Object { $_.Group | Sort-Object BuildId -Descending | Select-Object -First 1 })
}

# The main install (-GameDir), the installs the shells came from, what to capture, what build.ps1 builds (Dist) and compiles against (Others).
function Get-Plan {
    $refs = Get-RefsRoot
    $main = Get-Install $GameDir
    $shells = Get-Shells $refs
    $notes = @()
    $installs = @($main)
    foreach ($s in $shells) {
        if (-not $s.SourceGame -or -not (Test-Path -LiteralPath $s.SourceGame)) { continue }
        if ($installs | Where-Object { $_.Dir -eq (Get-FullPath $s.SourceGame) }) { continue }
        try { $installs += Get-Install $s.SourceGame }
        catch { $notes += "shell $($s.Branch): its install cannot be read now ($($_.Exception.Message))" }
    }
    $captures = @()
    $branchesDone = @{}
    foreach ($i in $installs) {
        if ($branchesDone.ContainsKey($i.Branch)) { continue } # the main install comes first
        $branchesDone[$i.Branch] = $true
        $shell = $shells | Where-Object { $_.Branch -eq $i.Branch } | Select-Object -First 1
        if ($i.WantedBranch -ne $i.Branch) { $notes += "$($i.Dir): Steam is switching it from '$($i.Branch)' to '$($i.WantedBranch)' (not downloaded yet)." }
        if (-not $i.Ready) { $notes += "$($i.Dir): Steam is updating or installing it - no $($i.Branch) shell is made now."; continue }
        if (-not $shell) { $captures += $i; continue }
        if ($shell.BuildId -ne $i.BuildId) {
            $notes += "$($i.Branch) update: shell $($shell.Version) (build $($shell.BuildId)) -> $($i.Version) (build $($i.BuildId)) in $($i.Dir). New shell."
            $captures += $i
        }
    }
    # What dist\ is built against (#161): the public shell - a Steam library on the beta must not change what is uploaded.
    $dist = $shells | Where-Object { $_.Branch -eq "public" } | Select-Object -First 1
    if ($dist) { $dist = [pscustomobject]@{ Branch = $dist.Branch; Version = $dist.Version; BuildId = $dist.BuildId; Dir = $dist.Dir; IsShell = $true } }
    else { $dist = [pscustomobject]@{ Branch = $main.Branch; Version = $main.Version; BuildId = $main.BuildId; Dir = $main.DataDir; IsShell = $false } }
    if ($dist.IsShell -and -not ($installs | Where-Object { $_.Branch -eq "public" })) {
        $notes += "No public install here: the public shell stays at $($dist.Version) (build $($dist.BuildId)). When Steam updates the public game, capture it again from a public install (refs.ps1 capture -GameDir <folder>)."
    }
    $others = @($shells | Where-Object { $_.Branch -ne $dist.Branch })
    if ($others.Count -eq 0 -and -not ($captures | Where-Object { $_.Branch -ne $dist.Branch })) {
        $notes += "No shell of another branch in $refs - only $($dist.Branch) is compiled. To add one: .\scripts\refs.ps1 capture -GameDir <that branch's install>."
    }
    [pscustomobject]@{ Refs = $refs; Main = $main; Dist = $dist; Installs = $installs; Shells = $shells; Captures = $captures; Others = $others; Notes = $notes }
}

function Invoke-Capture($install, [string]$refs) {
    $env:DOTNET_CLI_HOME = Join-Path $root ".tools\dotnethome"
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = "false"
    $env:NUGET_PACKAGES = Join-Path $root ".tools\nuget"
    $env:NUGET_HTTP_CACHE_PATH = Join-Path $root ".tools\nuget-http"
    $env:NUGET_PLUGINS_CACHE_PATH = Join-Path $root ".tools\nuget-plugins"
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"; $env:DOTNET_NOLOGO = "1"; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"
    dotnet build (Join-Path $root "tools\refshell\refshell.csproj") -c Release -nodeReuse:false -v:q -nologo | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "refshell build failed - run .\build.ps1 to see why" }

    Add-GitExclude
    $target = Join-Path (Join-Path $refs $install.Branch) $install.Version
    # Build in a private folder, then move it in: two worktrees building at once never see half a shell.
    $partial = Join-Path $refs (".partial-" + $PID + "-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
    try {
        & (Join-Path $root "tools\refshell\bin\Release\refshell.exe") $install.DataDir $partial
        if ($LASTEXITCODE -ne 0) { throw "refshell failed" }
        $meta = @(
            "# Spire Lounge API shell (#126): method bodies, strings, resources removed. Never commit or distribute.",
            "branch=$($install.Branch)", "version=$($install.Version)", "buildid=$($install.BuildId)",
            "commit=$($install.Commit)", "captured=$((Get-Date).ToString('yyyy-MM-ddTHH:mm:sszzz'))", "source=$($install.DataDir)"
        )
        [System.IO.File]::WriteAllLines((Join-Path $partial "meta.txt"), $meta)
        if (Test-Path $target) { Remove-Item -Recurse -Force -LiteralPath $target }
        New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
        # Directory.Move fails if the folder appeared meanwhile (Move-Item would nest into it).
        try { [System.IO.Directory]::Move($partial, $target) }
        catch {
            $other = Read-Meta $target
            if (-not $other -or $other.BuildId -ne $install.BuildId) { throw }
            Write-Host "shell: another build made it at the same time - keeping that one"
        }
    }
    finally {
        if (Test-Path $partial) { Remove-Item -Recurse -Force -LiteralPath $partial }
    }
    # Older shells of the same branch are never compiled against again.
    foreach ($old in Get-ChildItem -LiteralPath (Split-Path $target -Parent) -Directory) {
        if ($old.FullName -ne (Get-Item -LiteralPath $target).FullName) { Remove-Item -Recurse -Force -LiteralPath $old.FullName }
    }
    Write-Host "shell: $($install.Branch) $($install.Version) (build $($install.BuildId)) from $($install.Dir) -> $target"
}

switch ($Command) {
    "plan" { Get-Plan }
    "sync" {
        $p = Get-Plan
        foreach ($n in $p.Notes) { Write-Warning $n }
        foreach ($i in $p.Captures) { Invoke-Capture $i $p.Refs }
    }
    "capture" {
        $p = Get-Plan
        $i = $p.Main
        if (-not $i.Ready) { throw "Steam is updating or installing $($i.Dir): wait until it is done." }
        $shell = $p.Shells | Where-Object { $_.Branch -eq $i.Branch } | Select-Object -First 1
        if ($shell -and $shell.BuildId -eq $i.BuildId -and -not $Force) { Write-Host "already there: $($shell.Dir) (build $($shell.BuildId)). -Force to make it again."; break }
        Invoke-Capture $i $p.Refs
    }
    "status" {
        $p = Get-Plan
        Write-Host "build.ps1 builds against: $($p.Dist.Branch) $($p.Dist.Version) build $($p.Dist.BuildId)  ($($p.Dist.Dir))"
        Write-Host "main install:             $($p.Main.Branch) $($p.Main.Version) build $($p.Main.BuildId)  ($($p.Main.Dir))"
        foreach ($i in $p.Installs | Select-Object -Skip 1) { Write-Host "other install:            $($i.Branch) $($i.Version) build $($i.BuildId)  ($($i.Dir))" }
        Write-Host "shells: $($p.Refs)"
        foreach ($s in $p.Shells) {
            $src = $p.Installs | Where-Object { $_.Branch -eq $s.Branch } | Select-Object -First 1
            $state = if (-not $src) { "install not here" } elseif ($src.BuildId -eq $s.BuildId) { "current" } else { "OUT OF DATE (install build $($src.BuildId))" }
            $use = if ($s.Branch -eq $p.Dist.Branch) { "dist is built against it" } else { "compiled against by build.ps1" }
            Write-Host ("  {0,-12} {1,-9} build {2,-9} captured {3}  - {4}, {5}" -f $s.Branch, $s.Version, $s.BuildId, $s.Captured, $state, $use)
        }
        foreach ($i in $p.Captures) { Write-Host "next: .\build.ps1 (or .\scripts\refs.ps1 sync) makes the $($i.Branch) shell from $($i.Dir)." }
        foreach ($n in $p.Notes) { Write-Host "note: $n" }
    }
}
