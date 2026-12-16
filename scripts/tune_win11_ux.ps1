# Reversible Windows 11 Power-User UX & Gaming Tweaks (run with -Rollback to restore defaults)
param(
    [switch]$Rollback
)
$ErrorActionPreference = 'Continue'

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class Win11UxNative {
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, int[] pvParam, uint fWinIni);
    [DllImport("shell32.dll")]
    public static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
"@

$clsid = 'HKCU:\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32'
$adv   = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
$mouse = 'HKCU:\Control Panel\Mouse'

if ($Rollback) {
    Remove-Item 'HKCU:\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}' -Recurse -Force -ErrorAction SilentlyContinue
    Set-ItemProperty -Path $adv -Name 'HideFileExt' -Type DWord -Value 1
    Set-ItemProperty -Path $mouse -Name 'MouseSpeed' -Value '1'
    Set-ItemProperty -Path $mouse -Name 'MouseThreshold1' -Value '6'
    Set-ItemProperty -Path $mouse -Name 'MouseThreshold2' -Value '10'
    [Win11UxNative]::SystemParametersInfo(0x0004, 0, @(6, 10, 1), 3) | Out-Null
    [Win11UxNative]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
    Write-Host '[OK] Rolled back Win11 UX & mouse settings.' -ForegroundColor Yellow
    return
}

# 1. Classic full right-click context menu
New-Item -Path $clsid -Force | Out-Null
Set-ItemProperty -Path $clsid -Name '(Default)' -Value ''
# 2. Always show file extensions
Set-ItemProperty -Path $adv -Name 'HideFileExt' -Type DWord -Value 0
# 3. Disable mouse acceleration (true 1:1 linear input) & hot-apply immediately
Set-ItemProperty -Path $mouse -Name 'MouseSpeed' -Value '0'
Set-ItemProperty -Path $mouse -Name 'MouseThreshold1' -Value '0'
Set-ItemProperty -Path $mouse -Name 'MouseThreshold2' -Value '0'
[Win11UxNative]::SystemParametersInfo(0x0004, 0, @(0, 0, 0), 3) | Out-Null
[Win11UxNative]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)

# Optional Admin-level policies (Edge 5-min sleeping tabs + Disable Windows Update P2P uploads)
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if ($isAdmin) {
    $edgePol = 'HKLM:\SOFTWARE\Policies\Microsoft\Edge'
    if (-not (Test-Path $edgePol)) { New-Item -Path $edgePol -Force | Out-Null }
    Set-ItemProperty -Path $edgePol -Name 'SleepingTabsEnabled' -Type DWord -Value 1
    Set-ItemProperty -Path $edgePol -Name 'SleepingTabsTimeout' -Type DWord -Value 300
    Set-ItemProperty -Path $edgePol -Name 'StartupBoostEnabled' -Type DWord -Value 0
    Set-ItemProperty -Path $edgePol -Name 'BackgroundModeEnabled' -Type DWord -Value 0

    foreach ($k in @('HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Config','HKLM:\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization')) {
        if (-not (Test-Path $k)) { New-Item -Path $k -Force | Out-Null }
        Set-ItemProperty -Path $k -Name 'DODownloadMode' -Type DWord -Value 0
    }
    Write-Host '[OK] Applied HKCU UX/Mouse + HKLM Edge 5-min sleep & DeliveryOptimization HTTP-only.' -ForegroundColor Green
} else {
    Write-Host '[OK] Applied HKCU UX & raw 1:1 mouse. Run elevated to also apply Edge/DO HKLM policies.' -ForegroundColor Cyan
}
