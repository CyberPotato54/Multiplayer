#requires -Version 7
<#
.SYNOPSIS
  Makes the harness game copy: an isolated copy of the Steam RimWorld install with Harmony and Prepatcher.
.DESCRIPTION
  Usage: pwsh -NoProfile -File tools\harness\prepare-game.ps1 [-Root <harness root>]
         [-Steam <Steam library>\steamapps\common\RimWorld] [-DryRun] [-Force]
  Touches: <Root>\game\<version> (robocopy of the Steam folder without Mods), <Root>\dl (the Prepatcher download, only
  when no other source exists) and <Root>\harness.toml (written only when missing). It prints one line per action and
  changes nothing under -DryRun. It never starts the game and never touches the Steam folder.
  Runtime: about 3 s for the copy (920 MB), a few more for a download.
  Exit codes: 0 done, 1 error, 4 a RimWorldWin64 process runs from under -Root.
#>
[CmdletBinding()]
param(
    [string]$Root = 'D:\rwmp-harness',
    [string]$Steam = 'T:\SteamLibrary\steamapps\common\RimWorld',
    [switch]$DryRun,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

# Kept equal to HarnessConfig.Template by Source/Tests/Harness/SetupScriptsTest.cs.
$harnessTomlTemplate = @'
# The folder of the Steam RimWorld install the game copy is made from.
steamGame = 'T:\SteamLibrary\steamapps\common\RimWorld'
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
# A run refuses to start while a process with one of these names runs.
busyProcesses = ["artemis"]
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
    $rootFull = [System.IO.Path]::GetFullPath($Root)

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
    $probePrepatcher = 'T:\rwmp-probe\RimWorld\Mods\Prepatcher'
    $sha256 = $null
    if (Test-Path $workshopPrepatcher) {
        $source = 'workshop'
        Say "mirror Prepatcher from $workshopPrepatcher into Mods\Prepatcher"
        Copy-ModFolder $workshopPrepatcher $prepatcherDest
    } elseif (Test-Path $probePrepatcher) {
        $source = 'probe'
        Say "mirror Prepatcher from $probePrepatcher into Mods\Prepatcher"
        Copy-ModFolder $probePrepatcher $prepatcherDest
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
        Say "write $toml"
        if (-not $DryRun) {
            New-Item -ItemType Directory -Force -Path $rootFull | Out-Null
            Set-Content -Path $toml -Value $harnessTomlTemplate
        }
    }

    # 7. Done.
    Write-Host "game copy ready: $dest ($steamVersionText)"
    exit 0
} catch {
    Write-Host "prepare-game: $($_.Exception.Message)"
    exit 1
}
