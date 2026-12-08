#requires -Version 7
<#
.SYNOPSIS
  Derives the clock-gap seed dlc-two-colony-gap (the seed of ritual-funeral and dlc-scanner) from dlc-two-colony.
.DESCRIPTION
  Usage: pwsh -NoProfile -File tools\harness\derive-clock-gap-seed.ps1 [-Root <harness root>] [-From <seed>] [-Name <seed>]
         [-WorldShift <ticks>] [-MapShift <map=ticks[,map=ticks]>] [-Force]
  Reads <Root>\seeds\<From>\{seed.zip, seed.txt, facts.txt} and writes <Root>\seeds\<Name>\ with the same three files.
  The zip keeps every entry, its order and its time stamp. Three kinds of edit, each of one number:
    1. world/000_save: game/tickManager/ticksGame grows by -WorldShift (the world clock, which the comp's worldTicks takes at load).
    2. maps/000_<id>_save: the map's mapTicks grows by the shift named for the map in -MapShift (its own clock).
    gameStartAbsTick and every other value stay as they are, so the dates move with the clocks.
  Why: the rows ritual-funeral and dlc-scanner need a map clock far from the world clock (more than the nine days, 540,000 ticks,
  that a funeral obligation lasts), on both sides: a map far AHEAD of the world and one far BEHIND it. The game's own "Increment
  time" debug action cannot make it under async time: it only writes the TickManager's scratch value (a map's tick overwrites it
  with `ticksGameInt = mapTicks` and the world's tick counts worldTicks on its own), so `incrementtime` left `clock-gap` at the
  seed's own 52,000 in rig round 6, as it left the world clock where it was in R-RI2. The defaults make A's map (map 0)
  1,300,000 ticks older and the world 700,000: on dlc-two-colony (world 267,233, maps 313,546 and 314,863) the world stands at
  967,233, A's map at 1,613,546 (646,313 ahead of the world) and B's map 652,370 behind it. The scanner row's A map is behind
  by the same 652,370 on B's side and ahead on A's, the funeral row reads both.
  facts.txt is copied as it is. seed.txt is the source's with name=, from= and a derived= line, without run=. The output is the
  same for the same input. The script refuses to replace an existing seed without -Force and writes nothing when an edit does
  not fit the save (each number must be found exactly once).
  Settings: -Root, then MP_HARNESS_ROOT, then root= of tools\harness\local.conf (MP_HARNESS_LOCAL names another file), then
  rwmp-harness in the user's profile folder, as derive-ri2-seed.ps1 reads them.
  Exit codes: 0 done, 1 error.
#>
[CmdletBinding()]
param(
    [string]$Root,
    [string]$From = 'dlc-two-colony',
    [string]$Name = 'dlc-two-colony-gap',
    [ValidateRange(0, 100000000)][int]$WorldShift = 700000,
    [string]$MapShift = '0=1300000',
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression

$worldSave = 'world/000_save'

function Read-LocalRoot {
    $path = if ($env:MP_HARNESS_LOCAL) { $env:MP_HARNESS_LOCAL } else { Join-Path $PSScriptRoot 'local.conf' }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $null }
    foreach ($line in Get-Content -LiteralPath $path) {
        $t = $line.Trim()
        if ($t.Length -eq 0 -or $t.StartsWith('#')) { continue }
        $eq = $t.IndexOf('=')
        if ($eq -lt 1 -or $t.Substring(0, $eq).Trim() -ne 'root') { continue }
        $v = $t.Substring($eq + 1).Trim()
        if ($v.Length -ge 2 -and ($v[0] -eq '"' -or $v[0] -eq "'") -and $v[-1] -eq $v[0]) { $v = $v.Substring(1, $v.Length - 2) }
        return $v
    }
    return $null
}

function Fail([string]$message) {
    [Console]::Error.WriteLine("derive-clock-gap-seed: $message")
    exit 1
}

# Replaces the one match of $pattern in $text by $replace (a script block on the match); fails unless it matches once.
function Edit-Once([string]$text, [string]$pattern, [scriptblock]$replace, [string]$what) {
    $found = [regex]::Matches($text, $pattern)
    if ($found.Count -ne 1) { Fail "$what`: expected one match of $pattern, found $($found.Count)" }
    $m = $found[0]
    return $text.Substring(0, $m.Index) + (& $replace $m) + $text.Substring($m.Index + $m.Length)
}

# The map shifts as a map id -> ticks table; every id is a whole number and appears once.
$shifts = [ordered]@{}
foreach ($part in $MapShift.Split(',', [StringSplitOptions]::RemoveEmptyEntries)) {
    $kv = $part.Split('=')
    if ($kv.Count -ne 2 -or $kv[0] -notmatch '^\d+$' -or $kv[1] -notmatch '^\d{1,9}$') { Fail "-MapShift wants map=ticks pairs, got '$part'" }
    if ($shifts.Contains($kv[0])) { Fail "-MapShift names map $($kv[0]) twice" }
    $shifts[$kv[0]] = [int]$kv[1]
}

if (-not $Root) { $Root = $env:MP_HARNESS_ROOT }
if (-not $Root) { $Root = Read-LocalRoot }
if (-not $Root) { $Root = Join-Path ([Environment]::GetFolderPath('UserProfile')) 'rwmp-harness' }

$srcDir = Join-Path $Root 'seeds' $From
$dstDir = Join-Path $Root 'seeds' $Name
foreach ($f in 'seed.zip', 'seed.txt', 'facts.txt') {
    if (-not (Test-Path -LiteralPath (Join-Path $srcDir $f) -PathType Leaf)) { Fail "no $f in $srcDir" }
}
if ((Test-Path -LiteralPath $dstDir) -and -not $Force) { Fail "seed $Name exists at ${dstDir}: pass -Force to replace it" }

# Every entry is read and edited before anything is written, so a refused edit leaves no files.
$utf8 = [Text.UTF8Encoding]::new($false)
$report = [Collections.Generic.List[string]]::new()
$edited = [Collections.Generic.HashSet[string]]::new()
$entries = [Collections.Generic.List[object]]::new()

function Edit-Entry([string]$entryName, [byte[]]$bytes, [scriptblock]$edit) {
    $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $offset = if ($bom) { 3 } else { 0 }
    $text = & $edit ($utf8.GetString($bytes, $offset, $bytes.Length - $offset))
    $joined = [IO.MemoryStream]::new()
    if ($bom) { $joined.Write([byte[]](0xEF, 0xBB, 0xBF), 0, 3) }
    $body = $utf8.GetBytes($text)
    $joined.Write($body, 0, $body.Length)
    return , $joined.ToArray()
}

$src = [IO.Compression.ZipFile]::OpenRead((Join-Path $srcDir 'seed.zip'))
try {
    foreach ($entry in $src.Entries) {
        $ms = [IO.MemoryStream]::new()
        $s = $entry.Open()
        try { $s.CopyTo($ms) } finally { $s.Dispose() }
        $bytes = $ms.ToArray()
        if ($entry.FullName -eq $worldSave) {
            $bytes = Edit-Entry $entry.FullName $bytes {
                param($text)
                Edit-Once $text '<tickManager><ticksGame>(\d+)</ticksGame>' {
                    param($m)
                    $old = [int]$m.Groups[1].Value
                    $script:report.Add("world clock $old -> $($old + $WorldShift)")
                    "<tickManager><ticksGame>$($old + $WorldShift)</ticksGame>"
                } 'the world clock'
            }
            [void]$edited.Add($entry.FullName)
        } elseif ($entry.FullName -match '^maps/000_(\d+)_save$' -and $shifts.Contains($Matches[1])) {
            $id = $Matches[1]
            $bytes = Edit-Entry $entry.FullName $bytes {
                param($text)
                Edit-Once $text '<mapTicks>(\d+)</mapTicks>' {
                    param($m)
                    $old = [int]$m.Groups[1].Value
                    $script:report.Add("map $id clock $old -> $($old + $shifts[$id])")
                    "<mapTicks>$($old + $shifts[$id])</mapTicks>"
                } "the clock of map $id"
            }
            [void]$edited.Add($entry.FullName)
        }
        $entries.Add(@{ Name = $entry.FullName; Stamp = $entry.LastWriteTime; Bytes = $bytes })
    }
} finally {
    $src.Dispose()
}
if (-not $edited.Contains($worldSave)) { Fail "the seed zip has no $worldSave" }
foreach ($id in $shifts.Keys) {
    if (-not $edited.Contains("maps/000_${id}_save")) { Fail "the seed zip has no map $id (maps/000_${id}_save)" }
}

$tmpDir = Join-Path $Root 'seeds' ($Name + '.tmp')
if (Test-Path -LiteralPath $tmpDir) { Remove-Item -LiteralPath $tmpDir -Recurse -Force }
New-Item -ItemType Directory -Path $tmpDir | Out-Null
$out = [IO.File]::Create((Join-Path $tmpDir 'seed.zip'))
$zip = [IO.Compression.ZipArchive]::new($out, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($e in $entries) {
        $newEntry = $zip.CreateEntry($e.Name, [IO.Compression.CompressionLevel]::Optimal)
        $newEntry.LastWriteTime = $e.Stamp
        $w = $newEntry.Open()
        try { $w.Write($e.Bytes, 0, $e.Bytes.Length) } finally { $w.Dispose() }
    }
} finally {
    $zip.Dispose()
    $out.Dispose()
}

Copy-Item -LiteralPath (Join-Path $srcDir 'facts.txt') -Destination (Join-Path $tmpDir 'facts.txt')
$lines = foreach ($line in Get-Content -LiteralPath (Join-Path $srcDir 'seed.txt')) {
    if ($line.StartsWith('name=')) { "name=$Name" }
    elseif ($line.StartsWith('from=')) { "from=$From" }
    elseif ($line.StartsWith('run=')) { }
    else { $line }
}
$lines += "derived=derive-clock-gap-seed.ps1 worldShift=$WorldShift mapShift=$MapShift"
[IO.File]::WriteAllText((Join-Path $tmpDir 'seed.txt'), (($lines -join "`n") + "`n"), $utf8)

if (Test-Path -LiteralPath $dstDir) { Remove-Item -LiteralPath $dstDir -Recurse -Force }
Move-Item -LiteralPath $tmpDir -Destination $dstDir

Write-Output "seed $Name written at $dstDir"
foreach ($line in $report) { Write-Output $line }
exit 0
