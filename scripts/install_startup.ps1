#Requires -Version 5.1
<#
.SYNOPSIS
    Register or unregister GlassDesktop-Suite auto-start on Windows login (HKCU Run).
.EXAMPLE
    .\scripts\install_startup.ps1
    .\scripts\install_startup.ps1 -WidgetsDir "D:\MyDesktop\GlassWidgets"
    .\scripts\install_startup.ps1 -Uninstall
#>
param(
    [string]$WidgetsDir = (Join-Path $env:LOCALAPPDATA 'GlassDesktopSuite\widgets'),
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$valName = 'GlassDesktopSuite'

if ($Uninstall) {
    Remove-ItemProperty -Path $runKey -Name $valName -ErrorAction SilentlyContinue
    Write-Host "[OK] Removed startup entry '$valName' from $runKey" -ForegroundColor Green
    exit 0
}

$launcher = Join-Path $WidgetsDir 'GlassLauncher.exe'
if (-not (Test-Path $launcher)) {
    throw "GlassLauncher.exe not found at '$launcher'. Run scripts\deploy_to_live.ps1 first or pass -WidgetsDir."
}

$cmd = "`"$launcher`" --boot-check"
New-Item -Path $runKey -Force | Out-Null
Set-ItemProperty -Path $runKey -Name $valName -Value $cmd
Write-Host "[OK] Registered login auto-start: $valName -> $cmd" -ForegroundColor Green
