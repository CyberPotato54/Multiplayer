#requires -Version 7
<#
.SYNOPSIS
  Derives the R-RI2 seed dlc-two-colony-ri2 from the seed dlc-two-colony.
.DESCRIPTION
  Usage: pwsh -NoProfile -File tools\harness\derive-ri2-seed.ps1 [-Root <harness root>] [-From <seed>] [-Name <seed>]
         [-Ritual <name>] [-Day <day of year>] [-WorldShift <ticks>] [-Force]
  Reads <Root>\seeds\<From>\{seed.zip, seed.txt, facts.txt} and writes <Root>\seeds\<Name>\ with the same three files.
  The zip keeps every entry, its order and its time stamp. Only world/000_save changes, in two places:
    1. game/tickManager/ticksGame grows by -WorldShift. gameStartAbsTick and the map saves stay as they are, so the
       world's date moves forward by the shift and the maps' dates stay. The maps keep their saved clocks and tick on
       from them in the run. A real async game has its maps ahead of the world, so the seed is built for this row.
    2. The Precept_Ritual named -Ritual gets isAnytime False and triggerDaysSinceStartOfYear -Day.
  Why: a festival's opportunity letter needs the world's game tick at or above 60,000 times the PreceptDef's
  skipOpportunityLettersBeforeDay (10 for Festival, the PreceptDef default), so 600,000; dlc-two-colony's world stands
  at 267,233. The shift of 360,000 (6 days) puts it at 627,233, day 20.7 of the year, and day 21 comes 17,767 world
  ticks later. A date trigger fires only while isAnytime is False (RitualObligationTrigger_Date.Tick).
  facts.txt is copied as it is. seed.txt is the source's with name=, from= and a derived= line, without run=.
  The output is the same for the same input. The script refuses to replace an existing seed without -Force.
  Settings: -Root, then MP_HARNESS_ROOT, then root= of tools\harness\local.conf (MP_HARNESS_LOCAL names another file),
  then rwmp-harness in the user's profile folder, as prepare-game.ps1 reads them.
  Exit codes: 0 done, 1 error.
#>
[CmdletBinding()]
param(
    [string]$Root,
    [string]$From = 'dlc-two-colony',
    [string]$Name = 'dlc-two-colony-ri2',
    [string]$Ritual = 'Dutiful Immolation',
    [ValidateRange(0, 59)][int]$Day = 21,
    [ValidateRange(0, 3600000)][int]$WorldShift = 360000,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression

# The tick the opportunity letter of a Festival precept needs (60,000 x skipOpportunityLettersBeforeDay 10).
$letterTick = 600000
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
    [Console]::Error.WriteLine("derive-ri2-seed: $message")
    exit 1
}

# Replaces the one match of $pattern in $text by $replace (a script block on the match); fails unless it matches once.
function Edit-Once([string]$text, [string]$pattern, [scriptblock]$replace, [string]$what) {
    $found = [regex]::Matches($text, $pattern)
    if ($found.Count -ne 1) { Fail "$what`: expected one match of $pattern, found $($found.Count)" }
    $m = $found[0]
    return $text.Substring(0, $m.Index) + (& $replace $m) + $text.Substring($m.Index + $m.Length)
}

# The edited world save. Returns @{ Text; Ticks; StartAbs }.
function Edit-WorldSave([string]$text) {
    $text = Edit-Once $text '<tickManager><ticksGame>(\d+)</ticksGame>' {
        param($m)
        $script:oldTicks = [int]$m.Groups[1].Value
        "<tickManager><ticksGame>$($script:oldTicks + $WorldShift)</ticksGame>"
    } 'the world clock'
    $ticks = $script:oldTicks + $WorldShift
    if ($ticks -lt $letterTick) { Fail "the world clock $ticks stays below $letterTick, where the opportunity letter starts" }
    $startAbs = [int]([regex]::Match($text, '<gameStartAbsTick>(\d+)</gameStartAbsTick>').Groups[1].Value)

    $head = '<li Class="Precept_Ritual"><name>' + [System.Security.SecurityElement]::Escape($Ritual) + '</name>'
    $at = $text.IndexOf($head, [StringComparison]::Ordinal)
    if ($at -lt 0 -or $text.IndexOf($head, $at + 1, [StringComparison]::Ordinal) -ge 0) {
        Fail "the ritual '$Ritual': expected one Precept_Ritual of that name"
    }
    $end = $text.IndexOf('</triggers>', $at, [StringComparison]::Ordinal)
    if ($end -lt 0) { Fail "the ritual '$Ritual' has no triggers" }
    $end += '</triggers>'.Length
    $part = $text.Substring($at, $end - $at)
    $part = Edit-Once $part '<isAnytime>True</isAnytime>' { param($m) '<isAnytime>False</isAnytime>' } "the ritual's isAnytime"
    $part = Edit-Once $part '<li Class="RitualObligationTrigger_Date">(.*?)<triggerDaysSinceStartOfYear>\d+</triggerDaysSinceStartOfYear>' {
        param($m) '<li Class="RitualObligationTrigger_Date">' + $m.Groups[1].Value + "<triggerDaysSinceStartOfYear>$Day</triggerDaysSinceStartOfYear>"
    } "the ritual's date trigger"
    return @{ Text = $text.Substring(0, $at) + $part + $text.Substring($end); Ticks = $ticks; StartAbs = $startAbs }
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

# Every entry is read and the world save edited before anything is written, so a refused edit leaves no files.
$utf8 = [Text.UTF8Encoding]::new($false)
$edited = $null
$entries = [Collections.Generic.List[object]]::new()
$src = [IO.Compression.ZipFile]::OpenRead((Join-Path $srcDir 'seed.zip'))
try {
    foreach ($entry in $src.Entries) {
        $ms = [IO.MemoryStream]::new()
        $s = $entry.Open()
        try { $s.CopyTo($ms) } finally { $s.Dispose() }
        $bytes = $ms.ToArray()
        if ($entry.FullName -eq $worldSave) {
            $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
            $offset = if ($bom) { 3 } else { 0 }
            $edited = Edit-WorldSave ($utf8.GetString($bytes, $offset, $bytes.Length - $offset))
            $joined = [IO.MemoryStream]::new()
            if ($bom) { $joined.Write([byte[]](0xEF, 0xBB, 0xBF), 0, 3) }
            $body = $utf8.GetBytes($edited.Text)
            $joined.Write($body, 0, $body.Length)
            $bytes = $joined.ToArray()
        }
        $entries.Add(@{ Name = $entry.FullName; Stamp = $entry.LastWriteTime; Bytes = $bytes })
    }
} finally {
    $src.Dispose()
}
if (-not $edited) { Fail "the seed zip has no $worldSave" }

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
$lines += "derived=derive-ri2-seed.ps1 worldShift=$WorldShift ritual=$Ritual day=$Day"
[IO.File]::WriteAllText((Join-Path $tmpDir 'seed.txt'), (($lines -join "`n") + "`n"), $utf8)

if (Test-Path -LiteralPath $dstDir) { Remove-Item -LiteralPath $dstDir -Recurse -Force }
Move-Item -LiteralPath $tmpDir -Destination $dstDir

$year = 3600000
$abs = $edited.Ticks + $edited.StartAbs
$fire = $Day * 60000 - ($abs % $year)
if ($fire -lt 0) { $fire += $year }
Write-Output "seed $Name written at $dstDir"
Write-Output ("world clock {0}, day {1:0.00} of the year; the ritual's trigger fires at world tick {2}, {3} world ticks after the start" -f
    $edited.Ticks, (($abs % $year) / 60000.0), ($edited.Ticks + $fire), $fire)
exit 0
