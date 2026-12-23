<#
  Prints the Slay the Spire 2 install folder (Windows), for the build scripts:

    1. $env:STS2_GAME_DIR, when set
    2. the Steam library that holds the game (Steam's own libraryfolders.vdf)

  Throws when neither gives a folder. Reads only.
#>
$ErrorActionPreference = "Stop"
if ($env:STS2_GAME_DIR) { return $env:STS2_GAME_DIR }

$steam = (Get-ItemProperty "HKCU:\Software\Valve\Steam" -ErrorAction SilentlyContinue).SteamPath
if ($steam) {
    $list = Join-Path $steam "steamapps\libraryfolders.vdf"
    $libraries = @($steam)
    if (Test-Path -LiteralPath $list) {
        # Steam escapes backslashes in this file: "path"  "D:\\SteamLibrary"
        $libraries += @([regex]::Matches((Get-Content -Raw -LiteralPath $list), '"path"\s+"([^"]+)"') | ForEach-Object { $_.Groups[1].Value -replace '\\\\', '\' })
    }
    foreach ($library in $libraries) {
        $game = Join-Path $library "steamapps\common\Slay the Spire 2"
        if (Test-Path -LiteralPath (Join-Path $game "SlayTheSpire2.exe")) { return [System.IO.Path]::GetFullPath($game) }
    }
}
throw "Slay the Spire 2 not found. Set `$env:STS2_GAME_DIR to its folder, or pass -GameDir."
