# Register silent 15-minute SmartRamGuard scheduled task (or remove with -Uninstall)
param(
    [string]$ExePath = (Join-Path (Split-Path -Parent $PSScriptRoot) 'tools\SmartRamGuard\SmartRamGuard.exe'),
    [int]$IntervalMinutes = 15,
    [switch]$Uninstall
)
$ErrorActionPreference = 'Stop'

if ($Uninstall) {
    Unregister-ScheduledTask -TaskName 'SmartRamGuard' -Confirm:$false -ErrorAction SilentlyContinue
    Write-Host '[OK] Removed \SmartRamGuard scheduled task.' -ForegroundColor Yellow
    return
}

if (-not (Test-Path -LiteralPath $ExePath)) {
    throw "SmartRamGuard.exe not found at $ExePath. Run scripts\build_all.ps1 first."
}

$action   = New-ScheduledTaskAction -Execute $ExePath -Argument '--auto' -WorkingDirectory (Split-Path -Parent $ExePath)
$trig1    = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
$trig2    = New-ScheduledTaskTrigger -Once -At ((Get-Date).AddMinutes($IntervalMinutes)) -RepetitionInterval (New-TimeSpan -Minutes $IntervalMinutes)
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Minutes 1) -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName 'SmartRamGuard' -Action $action -Trigger @($trig1, $trig2) -Settings $settings -Description 'Gentle 16GB RAM working-set trimmer (skips active foreground window & games)' -Force | Out-Null
Write-Host "[OK] Registered \SmartRamGuard every $IntervalMinutes minutes -> $ExePath" -ForegroundColor Green
