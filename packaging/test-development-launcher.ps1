[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$launcher = Join-Path $PSScriptRoot 'start-development.ps1'

# Exercise script binding without creating a window, even if the guard regresses.
try {
    & $launcher -Preflight -SingleMonitor -DisplayDevice '\\.\DISPLAY3'
    throw 'Conflicting modes passed preflight.'
}
catch {
    if ($_.Exception.Message -ne 'SingleMonitor and DisplayDevice cannot be combined.') { throw }
}

# Require an eligible Display 3 and a Release build for the seed rejection test.
$target = & $launcher -Preflight
if ($target.Mode -ne 'DedicatedDisplay' -or $target.DeviceName -ne '\\.\DISPLAY3' -or $target.ForegroundTargetInUse) {
    throw 'Default preflight selected an unexpected display or mode.'
}
$root = Join-Path ([IO.Path]::GetTempPath()) 'WindowThumbWall-development'
$before = @(if (Test-Path -LiteralPath $root) { Get-ChildItem -LiteralPath $root -Directory -Name })
$seed = [IO.Path]::GetTempFileName()
try {
    [IO.File]::WriteAllText($seed, '[]')
    try {
        & $launcher -StateSeedPath $seed
        throw 'A non-object seed was accepted.'
    }
    catch {
        if ($_.Exception.Message -ne 'The state seed must contain a JSON object.') { throw }
    }
    # A locked empty file exercises a real CreateProcessW failure without running a child.
    $fixture = [IO.Directory]::CreateTempSubdirectory('wtw-launch-')
    $lockedPath = Join-Path $fixture.FullName 'WindowThumbWall.exe'
    try {
        $lock = [IO.File]::Create($lockedPath)
        try {
            & $launcher -ExecutablePath $lockedPath
            throw 'A locked invalid executable was accepted.'
        }
        catch {
            if ($_.Exception.GetBaseException() -isnot [WindowThumbWall.DevelopmentLauncher.ProcessNotStartedException]) { throw }
        }
        finally { $lock.Dispose() }
    }
    finally {
        [IO.File]::Delete($lockedPath)
        $fixture.Delete()
    }
    if (Test-Path -LiteralPath $root) {
        $created = @(Get-ChildItem -LiteralPath $root -Directory -Name | Where-Object { $_ -notin $before })
        if ($created.Count) { throw 'A rejected launch left a development profile.' }
    }
}
finally { [IO.File]::Delete($seed) }
'Launcher argument and rejected-seed checks passed.'
