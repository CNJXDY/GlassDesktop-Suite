# Deploy compiled GlassDesktop-Suite widgets, wallpapers, and SmartRamGuard to a live Windows desktop directory
param(
    [string]$WidgetsDir    = (Join-Path $env:LOCALAPPDATA 'GlassDesktopSuite\widgets'),
    [string]$WallpapersDir = (Join-Path $env:LOCALAPPDATA 'GlassDesktopSuite\wallpapers'),
    [string]$RamGuardDir   = (Join-Path $env:LOCALAPPDATA 'GlassDesktopSuite\SmartRamGuard')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

Write-Host '[1/4] Building latest binaries from source...' -ForegroundColor Cyan
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'build_all.ps1')

Write-Host '[2/4] Updating live wallpapers...' -ForegroundColor Cyan
foreach ($wp in @('guofeng-weather','cyber-monolith','obsidian-singularity')) {
    $dst = Join-Path $WallpapersDir $wp
    New-Item -ItemType Directory -Path $dst -Force | Out-Null
    Copy-Item (Join-Path $root "wallpapers\$wp\*") $dst -Force
}

Write-Host '[3/4] Deploying GlassWidgets & SmartRamGuard...' -ForegroundColor Cyan
Stop-Process -Name 'GlassClock','GlassPulse','DynamicIsland','GlassNotes','GlassStats','GlassFocus','GlassClip' -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500
New-Item -ItemType Directory -Path (Join-Path $WidgetsDir 'src') -Force | Out-Null
Copy-Item (Join-Path $root 'widgets\*.exe') $WidgetsDir -Force
Copy-Item (Join-Path $root 'widgets\src\*') (Join-Path $WidgetsDir 'src') -Force
New-Item -ItemType Directory -Path $RamGuardDir -Force | Out-Null
Copy-Item (Join-Path $root 'tools\SmartRamGuard\SmartRamGuard.exe'),(Join-Path $root 'tools\SmartRamGuard\SmartRamGuard.cs') $RamGuardDir -Force

Write-Host '[4/4] Relaunching desktop widgets via Explorer broker...' -ForegroundColor Cyan
$launcher = Join-Path $WidgetsDir 'GlassLauncher.exe'
$cfgPath = Join-Path $WidgetsDir 'tools-config.json'
$cfg = @{ notes = $true; stats = $true; clip = $true }
if (Test-Path $cfgPath) {
    try {
        $j = Get-Content $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($null -ne $j.notes) { $cfg.notes = [bool]$j.notes }
        if ($null -ne $j.stats) { $cfg.stats = [bool]$j.stats }
        if ($null -ne $j.clip)  { $cfg.clip  = [bool]$j.clip }
    } catch {}
}
$targets = New-Object System.Collections.Generic.List[string]
foreach ($core in @('clock','island','pulse')) { $targets.Add($core) }
if ($cfg.notes) { $targets.Add('notes') }
if ($cfg.stats) { $targets.Add('stats') }
if ($cfg.clip)  { $targets.Add('clip') }
foreach ($t in $targets) {
    Start-Process -FilePath $launcher -ArgumentList '--start', $t -Wait
    Start-Sleep -Milliseconds 220
}
Write-Host '[DONE] Live deployment complete.' -ForegroundColor Green
