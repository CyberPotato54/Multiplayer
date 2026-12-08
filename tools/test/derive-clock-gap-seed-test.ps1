#requires -Version 7
# Tests for tools/harness/derive-clock-gap-seed.ps1 against a small fake seed in a temp harness root: the world clock and the named
# maps' clocks change by their shifts and nothing else does, the other entries and their order, seed.txt and facts.txt, the same bytes
# on a second run, the refusal without -Force, the refusal of a save the edits do not fit and of a bad -MapShift.
# Run: pwsh -NoProfile -File tools/test/derive-clock-gap-seed-test.ps1

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
$script = Join-Path $PSScriptRoot '..' 'harness' 'derive-clock-gap-seed.ps1'
$temp = Join-Path ([IO.Path]::GetTempPath()) ('derive-clock-gap-seed-test-' + [guid]::NewGuid().ToString('N'))
$pass = 0
$fail = 0

function Check([bool]$ok, [string]$what) {
    if ($ok) { $script:pass++ } else { $script:fail++; Write-Output "FAIL: $what" }
}

$world = '<savegame><game><tickManager><ticksGame>267233</ticksGame><gameStartAbsTick>615000</gameStartAbsTick>' +
    '</tickManager><x><ticksGame>5</ticksGame></x></game></savegame>'
$map0 = '<map><comp><mapTicks>313546</mapTicks><timeSpeed>Superfast</timeSpeed><gameStartAbsTickMap>615000</gameStartAbsTickMap></comp></map>'
$map1 = '<map><comp><mapTicks>314863</mapTicks><timeSpeed>Superfast</timeSpeed><gameStartAbsTickMap>615000</gameStartAbsTickMap></comp></map>'
$stamp = [DateTimeOffset]::new(2026, 11, 23, 23, 5, 52, [TimeSpan]::Zero)

function New-Seed([string]$root, [string]$worldText, [string]$map0Text = $map0) {
    $dir = Join-Path $root 'seeds' 'dlc-two-colony'
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    $zipPath = Join-Path $dir 'seed.zip'
    if (Test-Path $zipPath) { Remove-Item $zipPath }
    $zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $entries = [ordered]@{
            'info' = [byte[]](1, 2, 3)
            'world/000_save' = [byte[]](0xEF, 0xBB, 0xBF) + [Text.Encoding]::UTF8.GetBytes($worldText)
            'maps/000_0_save' = [Text.Encoding]::UTF8.GetBytes($map0Text)
            'maps/000_1_save' = [Text.Encoding]::UTF8.GetBytes($map1)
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
    Check (($r.Lines -join "`n") -match 'world clock 267233 -> 967233') "the run prints the world clock (got $($r.Lines -join ' | '))"
    Check (($r.Lines -join "`n") -match 'map 0 clock 313546 -> 1613546') "the run prints A's map clock (got $($r.Lines -join ' | '))"

    $dst = Join-Path $root 'seeds' 'dlc-two-colony-gap'
    $src = Read-Entries (Join-Path $root 'seeds' 'dlc-two-colony' 'seed.zip')
    $got = Read-Entries (Join-Path $dst 'seed.zip')
    Check ((@($got.Keys) -join ',') -eq (@($src.Keys) -join ',')) "the entries keep their names and order"
    foreach ($name in $src.Keys) {
        Check ($got[$name].Stamp -eq $src[$name].Stamp) "$name keeps its time stamp"
        if ($name -notin 'world/000_save', 'maps/000_0_save') {
            Check ([Convert]::ToBase64String($got[$name].Bytes) -eq [Convert]::ToBase64String($src[$name].Bytes)) "$name is unchanged"
        }
    }
    $saved = $got['world/000_save'].Bytes
    Check ($saved[0] -eq 0xEF -and $saved[1] -eq 0xBB -and $saved[2] -eq 0xBF) "the world save keeps its byte order mark"
    $text = [Text.Encoding]::UTF8.GetString($saved, 3, $saved.Length - 3)
    Check ($text -eq $world.Replace('<ticksGame>267233<', '<ticksGame>967233<')) "the world save changes only in the world clock (got $text)"
    $mapText = [Text.Encoding]::UTF8.GetString($got['maps/000_0_save'].Bytes)
    Check ($mapText -eq $map0.Replace('<mapTicks>313546<', '<mapTicks>1613546<')) "map 0 changes only in its clock (got $mapText)"

    $seedText = Get-Content -LiteralPath (Join-Path $dst 'seed.txt')
    Check (($seedText -join '|') -eq ('name=dlc-two-colony-gap|build=abc|from=dlc-two-colony|' +
        'derived=derive-clock-gap-seed.ps1 worldShift=700000 mapShift=0=1300000')) "seed.txt (got $($seedText -join '|'))"
    Check ((Get-Content -Raw (Join-Path $dst 'facts.txt')) -eq "aFaction=16`n") "facts.txt is copied"

    $first = (Get-FileHash (Join-Path $dst 'seed.zip')).Hash
    $r = Invoke-Derive $root @()
    Check ($r.Code -eq 1 -and ($r.Lines -join ' ') -match 'pass -Force') "a second run without -Force is refused"
    $r = Invoke-Derive $root @('-Force')
    Check ($r.Code -eq 0) "a run with -Force exits 0"
    Check ((Get-FileHash (Join-Path $dst 'seed.zip')).Hash -eq $first) "a second run writes the same zip"
    Check (-not (Test-Path (Join-Path $root 'seeds' 'dlc-two-colony-gap.tmp'))) "no temp folder is left"

    # two maps and another name
    $r = Invoke-Derive $root @('-Name', 'two', '-WorldShift', '10', '-MapShift', '0=5,1=7')
    Check ($r.Code -eq 0) "two map shifts exit 0 (got $($r.Lines -join ' | '))"
    $two = Read-Entries (Join-Path $root 'seeds' 'two' 'seed.zip')
    Check ([Text.Encoding]::UTF8.GetString($two['maps/000_1_save'].Bytes) -eq $map1.Replace('<mapTicks>314863<', '<mapTicks>314870<')) "map 1 changes by 7"

    $bad = Join-Path $temp 'two-clocks'
    New-Seed $bad $world $map0.Replace('</comp>', '<mapTicks>1</mapTicks></comp>')
    $r = Invoke-Derive $bad @()
    Check ($r.Code -eq 1 -and ($r.Lines -join ' ') -match 'the clock of map 0') "a map save with two clocks is refused"
    Check (-not (Test-Path (Join-Path $bad 'seeds' 'dlc-two-colony-gap'))) "a refused run writes no seed"

    $missing = Join-Path $temp 'missing'
    New-Seed $missing $world
    $r = Invoke-Derive $missing @('-MapShift', '5=1')
    Check ($r.Code -eq 1 -and ($r.Lines -join ' ') -match 'no map 5') "a map the zip lacks is refused"
    $r = Invoke-Derive $missing @('-MapShift', 'a=1')
    Check ($r.Code -eq 1 -and ($r.Lines -join ' ') -match 'map=ticks pairs') "a bad -MapShift is refused"
    $r = Invoke-Derive $missing @('-MapShift', '0=1,0=2')
    Check ($r.Code -eq 1 -and ($r.Lines -join ' ') -match 'twice') "a map named twice is refused"
} finally {
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Output "derive-clock-gap-seed: $pass passed, $fail failed"
if ($fail -gt 0) { exit 1 }
