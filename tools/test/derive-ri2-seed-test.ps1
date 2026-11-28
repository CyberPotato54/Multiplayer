#requires -Version 7
# Tests for tools/harness/derive-ri2-seed.ps1 against a small fake seed in a temp harness root: the two edits of the
# world save, the untouched entries and their order, seed.txt and facts.txt, the same bytes on a second run, the refusal
# without -Force and the refusal of a save the edits do not fit.
# Run: pwsh -NoProfile -File tools/test/derive-ri2-seed-test.ps1

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
$script = Join-Path $PSScriptRoot '..' 'harness' 'derive-ri2-seed.ps1'
$temp = Join-Path ([IO.Path]::GetTempPath()) ('derive-ri2-seed-test-' + [guid]::NewGuid().ToString('N'))
$pass = 0
$fail = 0

function Check([bool]$ok, [string]$what) {
    if ($ok) { $script:pass++ } else { $script:fail++; Write-Output "FAIL: $what" }
}

$ritual = '<li Class="Precept_Ritual"><name>Dutiful Immolation</name><def>Festival</def><isAnytime>True</isAnytime>' +
    '<triggers><li Class="RitualObligationTrigger_Date"><mustBePlayerIdeo>True</mustBePlayerIdeo>' +
    '<triggerDaysSinceStartOfYear>51</triggerDaysSinceStartOfYear></li></triggers></li>'
$other = '<li Class="Precept_Ritual"><name>Other</name><def>Festival</def><isAnytime>True</isAnytime>' +
    '<triggers><li Class="RitualObligationTrigger_Date"><triggerDaysSinceStartOfYear>15</triggerDaysSinceStartOfYear>' +
    '</li></triggers></li>'
$world = '<savegame><game><tickManager><ticksGame>267233</ticksGame><gameStartAbsTick>615000</gameStartAbsTick>' +
    '</tickManager><x><ticksGame>5</ticksGame></x><precepts>' + $other + $ritual + '</precepts></game></savegame>'
$stamp = [DateTimeOffset]::new(2026, 11, 23, 23, 5, 52, [TimeSpan]::Zero)

function New-Seed([string]$root, [string]$worldText) {
    $dir = Join-Path $root 'seeds' 'dlc-two-colony'
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    $zipPath = Join-Path $dir 'seed.zip'
    if (Test-Path $zipPath) { Remove-Item $zipPath }
    $zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $entries = [ordered]@{
            'info' = [byte[]](1, 2, 3)
            'world/000_save' = [byte[]](0xEF, 0xBB, 0xBF) + [Text.Encoding]::UTF8.GetBytes($worldText)
            'maps/000_0_save' = [Text.Encoding]::UTF8.GetBytes('<map><ticksGame>1</ticksGame></map>')
            'harness/colonies.txt' = [Text.Encoding]::UTF8.GetBytes("faction=16 map=0`n")
        }
        foreach ($name in $entries.Keys) {
            $e = $zip.CreateEntry($name)
            $e.LastWriteTime = $stamp
            $s = $e.Open()
            $bytes = [byte[]]$entries[$name]
            try { $s.Write($bytes, 0, $bytes.Length) } finally { $s.Dispose() }
        }
    } finally { $zip.Dispose() }
    [IO.File]::WriteAllText((Join-Path $dir 'seed.txt'), "name=dlc-two-colony`nbuild=abc`nfrom=two-colony-trade`nrun=r1`n")
    [IO.File]::WriteAllText((Join-Path $dir 'facts.txt'), "aFaction=16`n")
}

function Read-Entries([string]$zipPath) {
    $zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $all = [ordered]@{}
        foreach ($e in $zip.Entries) {
            $ms = [IO.MemoryStream]::new()
            $s = $e.Open()
            try { $s.CopyTo($ms) } finally { $s.Dispose() }
            $all[$e.FullName] = @{ Bytes = $ms.ToArray(); Stamp = $e.LastWriteTime }
        }
        return $all
    } finally { $zip.Dispose() }
}

function Invoke-Derive([string]$root, [string[]]$more) {
    $out = & pwsh -NoProfile -File $script -Root $root @more 2>&1 | ForEach-Object { "$_" }
    return @{ Lines = @($out); Code = $LASTEXITCODE }
}

try {
    $root = Join-Path $temp 'ok'
    New-Seed $root $world
    $r = Invoke-Derive $root @()
    Check ($r.Code -eq 0) "a fresh run exits 0 (got $($r.Code): $($r.Lines -join ' | '))"
    Check (($r.Lines -join "`n") -match 'trigger fires at world tick 645000, 17767 world ticks after the start') `
        "the run prints the trigger's world tick (got $($r.Lines -join ' | '))"

    $dst = Join-Path $root 'seeds' 'dlc-two-colony-ri2'
    $src = Read-Entries (Join-Path $root 'seeds' 'dlc-two-colony' 'seed.zip')
    $got = Read-Entries (Join-Path $dst 'seed.zip')
    Check ((@($got.Keys) -join ',') -eq (@($src.Keys) -join ',')) "the entries keep their names and order"
    foreach ($name in $src.Keys) {
        Check ($got[$name].Stamp -eq $src[$name].Stamp) "$name keeps its time stamp"
        if ($name -ne 'world/000_save') {
            Check ([Convert]::ToBase64String($got[$name].Bytes) -eq [Convert]::ToBase64String($src[$name].Bytes)) "$name is unchanged"
        }
    }
    $saved = $got['world/000_save'].Bytes
    Check ($saved[0] -eq 0xEF -and $saved[1] -eq 0xBB -and $saved[2] -eq 0xBF) "the world save keeps its byte order mark"
    $text = [Text.Encoding]::UTF8.GetString($saved, 3, $saved.Length - 3)
    $want = $world.Replace('<ticksGame>267233<', '<ticksGame>627233<').Replace($ritual,
        $ritual.Replace('<isAnytime>True<', '<isAnytime>False<').Replace('Year>51<', 'Year>21<'))
    Check ($text -eq $want) "the world save changes only in the world clock and the named ritual (got $text)"

    $seedText = Get-Content -LiteralPath (Join-Path $dst 'seed.txt')
    Check (($seedText -join '|') -eq ('name=dlc-two-colony-ri2|build=abc|from=dlc-two-colony|' +
        'derived=derive-ri2-seed.ps1 worldShift=360000 ritual=Dutiful Immolation day=21')) "seed.txt (got $($seedText -join '|'))"
    Check ((Get-Content -Raw (Join-Path $dst 'facts.txt')) -eq "aFaction=16`n") "facts.txt is copied"

    $first = (Get-FileHash (Join-Path $dst 'seed.zip')).Hash
    $r = Invoke-Derive $root @()
    Check ($r.Code -eq 1 -and ($r.Lines -join ' ') -match 'pass -Force') "a second run without -Force is refused"
    $r = Invoke-Derive $root @('-Force')
    Check ($r.Code -eq 0) "a run with -Force exits 0"
    Check ((Get-FileHash (Join-Path $dst 'seed.zip')).Hash -eq $first) "a second run writes the same zip"
    Check (-not (Test-Path (Join-Path $root 'seeds' 'dlc-two-colony-ri2.tmp'))) "no temp folder is left"

    $bad = Join-Path $temp 'anytime-false'
    New-Seed $bad $world.Replace($ritual, $ritual.Replace('<isAnytime>True<', '<isAnytime>False<'))
    $r = Invoke-Derive $bad @()
    Check ($r.Code -eq 1 -and ($r.Lines -join ' ') -match "isAnytime") "a ritual without isAnytime True is refused"
    Check (-not (Test-Path (Join-Path $bad 'seeds' 'dlc-two-colony-ri2'))) "a refused run writes no seed"

    $low = Join-Path $temp 'low'
    New-Seed $low $world
    $r = Invoke-Derive $low @('-WorldShift', '1000')
    Check ($r.Code -eq 1 -and ($r.Lines -join ' ') -match 'below 600000') "a shift that leaves the clock below 600000 is refused"
} finally {
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Output "derive-ri2-seed: $pass passed, $fail failed"
if ($fail -gt 0) { exit 1 }
