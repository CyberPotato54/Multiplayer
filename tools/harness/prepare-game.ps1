#requires -Version 7
<#
.SYNOPSIS
  Makes the harness game copy: an isolated copy of the Steam RimWorld install with Harmony and Prepatcher.
.DESCRIPTION
  Usage: pwsh -NoProfile -File tools\harness\prepare-game.ps1 [-Root <harness root>]
         [-Steam <Steam library>\steamapps\common\RimWorld] [-Prepatcher <folder>] [-DryRun] [-Force] [-ShowSettings]
  Touches: <Root>\game\<version> (robocopy of the Steam folder without Mods), <Root>\dl (the Prepatcher download, only
  when no other source exists) and <Root>\harness.toml (written only when missing, with -Steam as its steamGame). It
  prints one line per action and changes nothing under -DryRun. It never starts the game and never touches the Steam
  folder. -ShowSettings prints the root, the Steam folder and the Prepatcher folder it would use, and stops.
  Settings: the local file tools\harness\local.conf beside this script (git ignores it; MP_HARNESS_LOCAL names another
  file) holds key=value lines, and # starts a comment line. A value may be bare or in one pair of double or single
  quotes. This script reads two keys:
    root        the harness root. Order: -Root, MP_HARNESS_ROOT, root=, then rwmp-harness in the user's profile folder.
    prepatcher  a Prepatcher folder to copy when the Workshop has none. Order: -Prepatcher, prepatcher=, then none.
  -Steam defaults to steamGame of <Root>\harness.toml, then to Steam's own folder
  (C:\Program Files (x86)\Steam\steamapps\common\RimWorld).
  Runtime: about 3 s for the copy (920 MB), a few more for a download.
  Exit codes: 0 done, 1 error, 4 a RimWorldWin64 process runs from under -Root.
#>
[CmdletBinding()]
param(
    [string]$Root,
    [string]$Steam,
    [string]$Prepatcher,
    [switch]$DryRun,
    [switch]$Force,
    [switch]$ShowSettings
)

$ErrorActionPreference = 'Stop'

$defaultSteam = 'C:\Program Files (x86)\Steam\steamapps\common\RimWorld'
$localKeys = 'root', 'clone', 'dotnet', 'throttle', 'prepatcher'

# key=value lines of the local settings file; build.sh reads the same file.
function Read-LocalSettings([string]$path) {
    $settings = @{}
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $settings }
    foreach ($line in Get-Content -LiteralPath $path) {
        if ($line -match '^\s*(#|$)') { continue }
        if ($line -notmatch '=') { throw "${path}: '$line' is not key=value" }
        $key, $value = $line -split '=', 2
        $key = $key.Trim()
        if ($localKeys -notcontains $key) { Write-Host "prepare-game: ${path}: unknown key '$key', ignored"; continue }
        # A value may be bare or in one pair of double or single quotes.
        $value = $value.Trim()
        if ($value.Length -ge 2 -and ($value[0] -eq $value[-1]) -and ($value[0] -eq '"' -or $value[0] -eq "'")) {
            $value = $value.Substring(1, $value.Length - 2)
        }
        $settings[$key] = $value
    }
    return $settings
}

# steamGame of a harness.toml, as a literal ('...') or a basic ("...") string; $null when the file or key is missing.
function Read-SteamGame([string]$toml) {
    if (-not (Test-Path -LiteralPath $toml -PathType Leaf)) { return $null }
    foreach ($line in Get-Content -LiteralPath $toml) {
        if ($line -match "^\s*steamGame\s*=\s*'([^']*)'\s*(#.*)?$") { return $Matches[1] }
        if ($line -match '^\s*steamGame\s*=\s*"((?:[^"\\]|\\.)*)"\s*(#.*)?$') { return [regex]::Unescape($Matches[1]) }
    }
    return $null
}

# Kept equal to HarnessConfig.Template by Source/Tests/Harness/SetupScriptsTest.cs.
$harnessTomlTemplate = @'
# The folder of the Steam RimWorld install the game copy is made from.
steamGame = 'C:\Program Files (x86)\Steam\steamapps\common\RimWorld'
# Most game instances one run may start at the same time.
maxInstances = 2
# Process priority of game and server: Idle, BelowNormal or Normal.
priority = "BelowNormal"
# CPU affinity mask of the instances; 0 sets no mask.
affinity = 0
# A batch run planned at most this many minutes long may start any time the guard allows.
maxMinutes = 15
# Local time window HH:mm-HH:mm (may cross midnight) in which windowed, mixed and longer runs may start; empty means never.
ownerWindow = ""
# A run refuses to start while a process with one of these names runs, for example ["blender"]; empty means none.
busyProcesses = []
# Runs that may run at the same time: 1 (one at a time) or 2 (two batch-only runs); older harness builds refuse the key.
# Multiplies the phase limits of a run (reaching playing, a window that stands) on a slower machine: 1 to 5, default 1; older harness builds refuse the key.
'@

$prepatcherCommit = '9fd1738'
$prepatcherUrl = "https://github.com/Zetrith/Prepatcher/archive/$prepatcherCommit.zip"

function Say([string]$text) {
    if ($DryRun) { Write-Host "[dry run] $text" } else { Write-Host $text }
}

function Copy-ModFolder([string]$from, [string]$to) {
    if ($DryRun) { return }
    New-Item -ItemType Directory -Force -Path $to | Out-Null
    robocopy $from $to /E /XJ /R:1 /W:1 /NFL /NDL /NP /NJH /NJS | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy $from to $to failed with exit code $LASTEXITCODE" }
}

try {
    # 0. The settings.
    $localFile = if ($env:MP_HARNESS_LOCAL) { $env:MP_HARNESS_LOCAL } else { Join-Path $PSScriptRoot 'local.conf' }
    $local = Read-LocalSettings $localFile
    if (-not $Root) {
        $Root = if ($env:MP_HARNESS_ROOT) { $env:MP_HARNESS_ROOT }
                elseif ($local['root']) { $local['root'] }
                else { Join-Path ([Environment]::GetFolderPath('UserProfile')) 'rwmp-harness' }
    }
    $rootFull = [System.IO.Path]::GetFullPath($Root)
    if (-not $Steam) {
        $Steam = Read-SteamGame (Join-Path $rootFull 'harness.toml')
        if (-not $Steam) { $Steam = $defaultSteam }
    }
    $Steam = [System.IO.Path]::GetFullPath($Steam)
    # Only a new harness.toml stores $Steam, as a literal string; the check runs before the copy, not after it.
    if (-not (Test-Path -LiteralPath (Join-Path $rootFull 'harness.toml')) -and $Steam.Contains("'")) {
        throw "harness.toml cannot hold a steamGame with a ' in it: $Steam"
    }
    if (-not $Prepatcher -and $local['prepatcher']) { $Prepatcher = $local['prepatcher'] }
    if ($ShowSettings) {
        Write-Host "local=$(if (Test-Path -LiteralPath $localFile -PathType Leaf) { $localFile } else { "none ($localFile)" })"
        Write-Host "root=$rootFull"
        Write-Host "steam=$Steam"
        Write-Host "prepatcher=$(if ($Prepatcher) { $Prepatcher } else { 'none' })"
        exit 0
    }

    # 1. Refuse while a game of the harness runs.
    $running = Get-Process -Name RimWorldWin64 -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path.StartsWith($rootFull, [System.StringComparison]::OrdinalIgnoreCase) }
    if ($running) {
        Write-Host "refused: a RimWorldWin64 process runs from under $rootFull"
        exit 4
    }

    # 2. The Steam version.
    $steamVersionFile = Join-Path $Steam 'Version.txt'
    if (-not (Test-Path $steamVersionFile)) { throw "$steamVersionFile does not exist" }
    $steamVersionText = (Get-Content -Raw $steamVersionFile).Trim()
    $v = ($steamVersionText -split '\s+')[0]
    Say "steam version: $v"

    # 3. The copy.
    $dest = Join-Path $rootFull "game\$v"
    $destVersionFile = Join-Path $dest 'Version.txt'
    $keep = (-not $Force) -and (Test-Path $destVersionFile) -and ((Get-Content -Raw $destVersionFile).Trim() -eq $steamVersionText)
    if ($keep) {
        Say "keep the game copy $dest"
    } else {
        $steamMods = Join-Path $Steam 'Mods'
        Say "robocopy $Steam $dest /E /XJ /XD $steamMods /R:1 /W:1 /NFL /NDL /NP /MT:8"
        if (-not $DryRun) {
            New-Item -ItemType Directory -Force -Path $dest | Out-Null
            robocopy $Steam $dest /E /XJ /XD $steamMods /R:1 /W:1 /NFL /NDL /NP /MT:8 | Out-Null
            if ($LASTEXITCODE -ge 8) { throw "robocopy failed with exit code $LASTEXITCODE" }
        }
        Say "create $(Join-Path $dest 'Mods')"
        if (-not $DryRun) { New-Item -ItemType Directory -Force -Path (Join-Path $dest 'Mods') | Out-Null }
    }

    # 4. No Steam app id (G14).
    $appId = Join-Path $dest 'steam_appid.txt'
    if ((Test-Path $appId) -or $DryRun) {
        Say "rename steam_appid.txt to steam_appid.txt.off"
        if (-not $DryRun) { Move-Item -Force $appId "$appId.off" }
    }

    # 5. Harmony and Prepatcher.
    $workshop = Join-Path (Split-Path -Parent (Split-Path -Parent $Steam)) 'workshop\content\294100'
    $harmonySource = Join-Path $workshop '2009463077'
    if (-not (Test-Path $harmonySource)) { throw "Harmony is not in the Workshop folder: $harmonySource" }
    Say "mirror Harmony from $harmonySource into Mods\Harmony"
    Copy-ModFolder $harmonySource (Join-Path $dest 'Mods\Harmony')

    $prepatcherDest = Join-Path $dest 'Mods\Prepatcher'
    $workshopPrepatcher = Join-Path $workshop '2934420800'
    $sha256 = $null
    if (Test-Path $workshopPrepatcher) {
        $source = 'workshop'
        Say "mirror Prepatcher from $workshopPrepatcher into Mods\Prepatcher"
        Copy-ModFolder $workshopPrepatcher $prepatcherDest
    } elseif ($Prepatcher -and (Test-Path $Prepatcher)) {
        $source = 'local'
        Say "mirror Prepatcher from $Prepatcher into Mods\Prepatcher"
        Copy-ModFolder $Prepatcher $prepatcherDest
    } else {
        $source = 'download'
        Say "download Prepatcher from $prepatcherUrl into a new folder under $(Join-Path $rootFull 'dl')"
        if (-not $DryRun) {
            $dl = Join-Path $rootFull ('dl\prepatcher-' + (Get-Date -Format 'yyyyMMddHHmmss'))
            New-Item -ItemType Directory -Path $dl | Out-Null
            $archive = Join-Path $dl 'prepatcher.zip'
            Invoke-WebRequest -Uri $prepatcherUrl -OutFile $archive
            $sha256 = (Get-FileHash -Algorithm SHA256 $archive).Hash.ToLowerInvariant()
            $extract = Join-Path $dl 'x'
            Expand-Archive -Path $archive -DestinationPath $extract
            $top = @(Get-ChildItem -Directory $extract)
            if ($top.Count -ne 1) { throw "the Prepatcher archive holds $($top.Count) top folders, expected one" }
            New-Item -ItemType Directory -Force -Path $prepatcherDest | Out-Null
            foreach ($name in 'About', 'Assemblies', '1.4', '1.5', 'LoadFolders.xml', 'LICENSE') {
                $item = Join-Path $top[0].FullName $name
                if (Test-Path $item) { Copy-Item -Recurse -Force $item (Join-Path $prepatcherDest $name) }
            }
        }
    }
    $sourceLines = @("source=$source")
    if ($source -ne 'workshop') { $sourceLines += "commit=$prepatcherCommit" }
    if ($sha256) { $sourceLines += "sha256=$sha256" }
    Say "write Mods\Prepatcher\harness-source.txt ($($sourceLines -join ' '))"
    if (-not $DryRun) { Set-Content -Path (Join-Path $prepatcherDest 'harness-source.txt') -Value $sourceLines }

    # 6. harness.toml, never overwritten.
    $toml = Join-Path $rootFull 'harness.toml'
    if (Test-Path $toml) {
        Say "keep $toml"
    } else {
        # The template with steamGame set to the folder this copy came from.
        $tomlText = ($harnessTomlTemplate -split '\r?\n' | ForEach-Object {
            if ($_.StartsWith('steamGame = ')) { "steamGame = '$Steam'" } else { $_ }
        }) -join "`n"
        Say "write $toml (steamGame = '$Steam')"
        if (-not $DryRun) {
            New-Item -ItemType Directory -Force -Path $rootFull | Out-Null
            Set-Content -Path $toml -Value $tomlText
        }
    }

    # 7. Done.
    Write-Host "game copy ready: $dest ($steamVersionText)"
    exit 0
} catch {
    Write-Host "prepare-game: $($_.Exception.Message)"
    exit 1
}
