# Checks the mod loader without the game, each way in a folder of its own. Build it first (packaging\build.ps1, or CMake). Exit 1 when one fails.
param([string]$Built = "$PSScriptRoot\..\build\Release", [string]$Work = "$env:TEMP\vics-loader-test-$PID")
$ErrorActionPreference = 'Stop'
$runs = [ordered]@{
    byhand = 'harness', 'victory-image-test.dll byhand'; plain = 'harness', ''; late = 'harness', 'victory-image-test.dll late'
    stale = 'harness', 'victory-image-test.dll stale'; bare = 'harness', 'victory-image-test.dll bare'
    shared = 'harness', 'victory-image-test.dll shared "{0}\a game\title.exe"'; sharedbad = 'harness', 'victory-image-test.dll sharedbad "{0}\a game\title.exe"'
    sharedcoroq = 'harness', 'victory-image-test.dll sharedcoroq "{0}\a game"'
}
foreach ($v in 'LARP_GAME_DIR', 'DARNER_GAME_DIR', 'SUSPECT_NATIVE_GAME_DIR', 'LARP_GAME_EXE') { $runs["native $v"] = 'nativegame', $v }
foreach ($v in 'off', 'changed') { $runs["native check $v before"] = 'nativegame', "SUSPECT_NATIVE_GAME_DIR $v" }
$going = foreach ($name in $runs.Keys) {
    $dir = "$Work\$name"
    New-Item -ItemType Directory -Force "$dir\a game", "$dir\mods" | Out-Null
    if ($name -in 'shared', 'sharedbad') { New-Item -ItemType File -Force "$dir\a game\title.exe" | Out-Null }
    Copy-Item "$Built\vicerpf_mods.dll", "$Built\victory-image-test.dll", "$Built\harness.exe", "$Built\nativegame.exe" $dir
    $program, $more = $runs[$name]
    $p = Start-Process "$dir\$program.exe" ("`"$dir`" " + ($more -f $dir)) -WindowStyle Hidden -PassThru -RedirectStandardOutput "$dir\out.txt" -RedirectStandardError "$dir\err.txt"
    $null = $p.Handle   # else its exit code is lost
    [pscustomobject]@{ Name = $name; Process = $p; Dir = $dir }
}
$bad = 0
foreach ($g in $going) {
    $done = $g.Process.WaitForExit(60000)
    if (-not $done) { $g.Process.Kill() }
    $ok = $done -and $g.Process.ExitCode -eq 0
    if (-not $ok) { $bad++ }
    "{0} {1}" -f $(if ($ok) { 'ok    ' } else { 'FAILED' }), $g.Name
    if (-not $ok) { Get-Content "$($g.Dir)\out.txt", "$($g.Dir)\err.txt" }
}
& "$Built\overlay.exe" | Tee-Object -Variable drawn | Where-Object { $_ -match 'FAILED|slowest|taken' }
if ($LASTEXITCODE -ne 0) { $drawn; $bad++; 'FAILED overlay' } else { 'ok     overlay' }
if ($bad) { "$bad of $($runs.Count + 1) failed, in $Work"; exit 1 }
Remove-Item -Recurse -Force $Work
"all $($runs.Count + 1) passed"
