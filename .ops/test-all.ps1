param(
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9_-]*$')]
    [string]$Tag = ("check-" + (Get-Date -Format 'yyyyMMdd-HHmmss')),
    [switch]$PlayerOnly
)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
try {
    if (!$PlayerOnly) {
        & "$PSScriptRoot/build.ps1" -Tag "$Tag-editor" -Method Tide.LabCheck.Regression
        & "$PSScriptRoot/build.ps1" -Tag "$Tag-build"
    }
    # Each test owns the visible player for its duration. MenuProbe alone
    # starts in native fullscreen and exercises the display switch.
    $checks = @(
        @('boss',     '-bossProbe',     '1,2',             3, 1920, 1080),
        @('duel',     '-duelProbe',     '2,3,5,7,9',      12, 1366, 768),
        @('lab',      '-labProbe',      '3,6,10,12,17,20',22, 1600, 900),
        @('stress',   '-labStress',     '1,4,7',           9, 1280, 720),
        @('cycles',   '-cycleProbe 11', '1,2,7,13,18',    32, 1024, 576),
        @('controls', '-seed 17 -probe','1,2,8',          10, 1280, 720),
        @('effects',  '-effectsProbe',  '1,2,4,6,8',      10, 1280, 720),
        @('menu',     '-menuProbe',     '1,3,5,7,9,11,13,17',18,0,0),
        @('music',    '-musicProbe',    '2,16,30,44,57,70',78,1280,720)
    )
    $failed = @()
    foreach ($check in $checks) {
        $name, $options, $shots, $duration, $width, $height = $check
        $run = "$Tag-$name"
        try {
            if ($name -eq 'menu') {
                & "$PSScriptRoot/test-front.ps1" -Tag $run
            } else {
                & "$PSScriptRoot/play.ps1" -Tag $run -Options $options -Shots $shots -Duration $duration -Width $width -Height $height
            }
            $log = ".ops/$run.log"
            if (Select-String -LiteralPath $log -Pattern 'QA failed|Exception:|Shader error|Assertion failed' -Quiet) {
                throw "Runtime error in $log"
            }
            if (!(Select-String -LiteralPath $log -Pattern '^QA elapsed=' -Quiet)) { throw "Incomplete run in $log" }
            foreach ($second in $shots.Split(',')) {
                if (!(Test-Path -LiteralPath "Captures/${run}_$second.png")) { throw "Missing capture in $run" }
            }
            if ($name -eq 'duel') {
                & "$PSScriptRoot/radar.ps1" -File "Captures/${run}_7.png" -Teams 1,2
            }
            Write-Output "PASS $run"
        } catch {
            $failed += $name
            Write-Warning "FAIL $run $($_.Exception.Message)"
        }
    }
    if ($failed.Count) { throw "Failed checks $($failed -join ', '). See .ops/$Tag-*.log" }
    Write-Output "Passed $($checks.Count) Windows player checks. Logs in .ops/$Tag-*.log"
} finally {
    Pop-Location
}
