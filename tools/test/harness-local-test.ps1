#requires -Version 7
# Tests for the settings of tools/harness/prepare-game.ps1: its generic defaults, the local file
# tools/harness/local.conf and the steamGame of an existing harness.toml. They run the script with -ShowSettings, and on
# Windows a dry run and a real run against a small fake Steam library in a temp folder.
# Run: pwsh -NoProfile -File tools/test/harness-local-test.ps1

$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '..' 'harness' 'prepare-game.ps1'
$temp = Join-Path ([IO.Path]::GetTempPath()) ('harness-local-test-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
$localFile = Join-Path $temp 'local.conf'
$pass = 0
$fail = 0

# Runs prepare-game.ps1 with the local file $localFile and the given variables (a hashtable; $null unsets), and returns
# its output lines and exit code.
function Invoke-Prepare([hashtable]$vars, [string[]]$arguments) {
    $all = @{ MP_HARNESS_LOCAL = $localFile; MP_HARNESS_ROOT = $null }
    if ($vars) { foreach ($k in $vars.Keys) { $all[$k] = $vars[$k] } }
    $saved = @{}
    foreach ($k in $all.Keys) { $saved[$k] = [Environment]::GetEnvironmentVariable($k); [Environment]::SetEnvironmentVariable($k, $all[$k]) }
    try {
        $out = & pwsh -NoProfile -File $script @arguments 2>&1 | ForEach-Object { "$_" }
        return @{ Lines = @($out); Code = $LASTEXITCODE }
    } finally {
        foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k]) }
    }
}

function Assert-Lines($result, [string[]]$want) {
    foreach ($line in $want) {
        if ($result.Lines -notcontains $line) {
            throw "missing '$line' in:`n      $($result.Lines -join "`n      ")"
        }
    }
}

# A Steam library with RimWorld and Harmony in its Workshop folder; returns the RimWorld folder.
function New-FakeSteam([string]$name) {
    $library = Join-Path $temp $name 'steamapps'
    $game = Join-Path $library 'common' 'RimWorld'
    New-Item -ItemType Directory -Force -Path $game | Out-Null
    Set-Content -Path (Join-Path $game 'Version.txt') -Value '1.6.4871 rev590'
    New-Item -ItemType Directory -Force -Path (Join-Path $library 'workshop' 'content' '294100' '2009463077' 'About') | Out-Null
    return $game
}

$tests = [ordered]@{
    'without a local file the defaults name no machine' = {
        Remove-Item -Force -ErrorAction SilentlyContinue $localFile
        $r = Invoke-Prepare @{} @('-ShowSettings')
        $root = Join-Path ([Environment]::GetFolderPath('UserProfile')) 'rwmp-harness'
        Assert-Lines $r @("local=none ($localFile)", "root=$root", 'prepatcher=none')
        if (-not (Test-Path (Join-Path $root 'harness.toml'))) {
            Assert-Lines $r @('steam=C:\Program Files (x86)\Steam\steamapps\common\RimWorld')
        }
    }
    'the local file sets root and prepatcher, and harness.toml sets the Steam folder' = {
        $root = Join-Path $temp 'r1'
        $steam = Join-Path $temp 'Games' 'Steam' 'steamapps' 'common' 'RimWorld'
        New-Item -ItemType Directory -Force -Path $root | Out-Null
        Set-Content -Path (Join-Path $root 'harness.toml') -Value "steamGame = '$steam'"
        Set-Content -Path $localFile -Value @('# this PC', '', '   ', '  # indented', "root = $root", 'clone=~/b',
            'prepatcher=E:\pp')
        Assert-Lines (Invoke-Prepare @{} @('-ShowSettings')) @("local=$localFile", "root=$root", "steam=$steam",
            'prepatcher=E:\pp')
    }
    'a basic string steamGame is unescaped' = {
        $root = Join-Path $temp 'r2'
        $steam = Join-Path $temp 'Games' 'Steam' 'steamapps' 'common' 'RimWorld'
        New-Item -ItemType Directory -Force -Path $root | Out-Null
        Set-Content -Path (Join-Path $root 'harness.toml') -Value "steamGame = `"$($steam.Replace('\', '\\'))`""
        Set-Content -Path $localFile -Value "root=$root"
        Assert-Lines (Invoke-Prepare @{} @('-ShowSettings')) @("steam=$steam")
    }
    'a local value may be quoted' = {
        $root = Join-Path $temp 'r q'
        Set-Content -Path $localFile -Value @("root=`"$root`"", "prepatcher='E:\p p'", 'clone="x')
        $r = Invoke-Prepare @{} @('-ShowSettings')
        if ($r.Code -ne 0) { throw "exit $($r.Code): $($r.Lines -join ' | ')" }
        Assert-Lines $r @("root=$root", 'prepatcher=E:\p p')
    }
    'a relative Steam folder becomes absolute' = {
        $root = Join-Path $temp 'r6'
        Set-Content -Path $localFile -Value "root=$root"
        Push-Location $temp
        try { $r = Invoke-Prepare @{} @('-ShowSettings', '-Steam', (Join-Path 'rel' 'RimWorld')) } finally { Pop-Location }
        Assert-Lines $r @("steam=$(Join-Path $temp 'rel' 'RimWorld')")
    }
    'a quote in the Steam folder is refused only when harness.toml is to be written' = {
        $root = Join-Path $temp 'r7'
        $steam = Join-Path $temp "it's" 'RimWorld'
        Set-Content -Path $localFile -Value "root=$root"
        $r = Invoke-Prepare @{} @('-ShowSettings', '-Steam', $steam)
        if ($r.Code -ne 1 -or -not ($r.Lines -match "cannot hold a steamGame with a ' in it")) {
            throw "exit $($r.Code): $($r.Lines -join ' | ')"
        }
        New-Item -ItemType Directory -Force -Path $root | Out-Null
        Set-Content -Path (Join-Path $root 'harness.toml') -Value 'maxInstances = 2'
        Assert-Lines (Invoke-Prepare @{} @('-ShowSettings', '-Steam', $steam)) @("steam=$steam")
    }
    'parameters and MP_HARNESS_ROOT come before the local file' = {
        $fromFile = Join-Path $temp 'from-file'
        $fromEnv = Join-Path $temp 'from-env'
        $fromParam = Join-Path $temp 'from-param'
        $steam = Join-Path $temp 's' 'steamapps' 'common' 'RimWorld'
        Set-Content -Path $localFile -Value @("root=$fromFile", 'prepatcher=E:\pp')
        Assert-Lines (Invoke-Prepare @{ MP_HARNESS_ROOT = $fromEnv } @('-ShowSettings')) @("root=$fromEnv")
        Assert-Lines (Invoke-Prepare @{ MP_HARNESS_ROOT = $fromEnv } @('-ShowSettings', '-Root', $fromParam,
            '-Steam', $steam, '-Prepatcher', 'E:\other')) @("root=$fromParam", "steam=$steam", 'prepatcher=E:\other')
    }
    'an unknown key is named and ignored' = {
        $root = Join-Path $temp 'r3'
        Set-Content -Path $localFile -Value @('root17=E:\other', "root=$root")
        $r = Invoke-Prepare @{} @('-ShowSettings')
        if ($r.Code -ne 0) { throw "exit $($r.Code)" }
        Assert-Lines $r @("prepare-game: ${localFile}: unknown key 'root17', ignored", "root=$root")
    }
}
# prepare-game.ps1 joins Windows paths (Mods\Harmony, workshop\content\294100), so these run on Windows only.
if ($IsWindows) {
    $tests['a dry run copies Prepatcher from the local folder and writes steamGame into harness.toml'] = {
        $steam = New-FakeSteam 'lib1'
        $root = Join-Path $temp 'r4'
        $pp = Join-Path $temp 'pp'
        New-Item -ItemType Directory -Force -Path $pp | Out-Null
        Set-Content -Path $localFile -Value @("root=$root", "prepatcher=$pp")
        $r = Invoke-Prepare @{} @('-DryRun', '-Steam', $steam)
        if ($r.Code -ne 0) { throw "exit $($r.Code): $($r.Lines -join ' | ')" }
        Assert-Lines $r @("[dry run] mirror Prepatcher from $pp into Mods\Prepatcher",
            "[dry run] write $(Join-Path $root 'harness.toml') (steamGame = '$steam')")
        if (Test-Path $root) { throw "the dry run made $root" }
    }
    $tests['a run writes harness.toml with the Steam folder it copied and an empty busy list'] = {
        $steam = New-FakeSteam 'lib2'
        $root = Join-Path $temp 'r5'
        $pp = Join-Path $temp 'pp2'
        New-Item -ItemType Directory -Force -Path (Join-Path $pp 'About') | Out-Null
        Set-Content -Path $localFile -Value @("root=$root", "prepatcher=$pp")
        $r = Invoke-Prepare @{} @('-Steam', $steam)
        if ($r.Code -ne 0) { throw "exit $($r.Code): $($r.Lines -join ' | ')" }
        $toml = Get-Content (Join-Path $root 'harness.toml')
        if ($toml -notcontains "steamGame = '$steam'") { throw "harness.toml: $($toml -join ' | ')" }
        if ($toml -notcontains 'busyProcesses = []') { throw "harness.toml: $($toml -join ' | ')" }
        $source = Get-Content (Join-Path $root 'game' '1.6.4871' 'Mods' 'Prepatcher' 'harness-source.txt')
        if ($source[0] -ne 'source=local') { throw "harness-source.txt: $($source -join ' | ')" }
        # A second run without -Steam reads the Steam folder from that harness.toml.
        Assert-Lines (Invoke-Prepare @{} @('-ShowSettings')) @("steam=$steam")
    }
}

try {
    foreach ($name in $tests.Keys) {
        try {
            & $tests[$name]
            $pass++
            Write-Host "ok   $name"
        } catch {
            $fail++
            Write-Host "FAIL $name"
            Write-Host "    $($_.Exception.Message)"
        }
    }
} finally {
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $temp
}

Write-Host "harness local settings tests (prepare-game): $pass passed, $fail failed."
exit ([int]($fail -ne 0))
