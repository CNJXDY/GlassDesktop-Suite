#Requires -Version 5.1
<#
.SYNOPSIS
    Build all 6 native x64 binaries and package a portable GitHub Release ZIP + SHA256SUMS.txt under dist/.
.EXAMPLE
    .\scripts\package_release.ps1 -Version "2.9.0"
#>
param(
    [string]$Version = '3.2.0'
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$distDir = Join-Path $repo 'dist'
$stageName = "GlassDesktop-Suite-v$Version-win-x64"
$stageDir = Join-Path $distDir $stageName
$zipPath = Join-Path $distDir "$stageName.zip"
$shaPath = Join-Path $distDir 'SHA256SUMS.txt'

Write-Host "=== [1/3] Running full verification & x64 build for v$Version ===" -ForegroundColor Cyan
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'verify_all.ps1')
if ($LASTEXITCODE -ne 0) { throw "verify_all.ps1 failed (exit=$LASTEXITCODE)" }

Write-Host "`n=== [2/3] Staging portable release package ===" -ForegroundColor Cyan
if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
if (Test-Path $zipPath)  { Remove-Item $zipPath -Force }
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

Copy-Item (Join-Path $repo 'README.md'), (Join-Path $repo 'CHANGELOG.md'), (Join-Path $repo 'LICENSE') $stageDir -Force
Copy-Item (Join-Path $repo 'wallpapers') $stageDir -Recurse -Force
Copy-Item (Join-Path $repo 'scripts') $stageDir -Recurse -Force
Copy-Item (Join-Path $repo 'tools') $stageDir -Recurse -Force
Copy-Item (Join-Path $repo 'widgets') $stageDir -Recurse -Force

# Remove any stray logs or runtime state files from staged directory
Get-ChildItem -Path $stageDir -Recurse -File -Include '*.log','*.bak','*.tmp','clock-layout.json','pulse-layout.json','notes.json','notes-layout.json','stats-layout.json','focus-layout.json','focus-state.json','focus-request.json','desktop-mode.json','clips.json','tools-config.json','weather-city.json','island-message.txt','island-state.txt' |
    Remove-Item -Force -ErrorAction SilentlyContinue

Write-Host "`n=== [3/3] Creating ZIP archive and SHA256 checksums ===" -ForegroundColor Cyan
Compress-Archive -Path "$stageDir\*" -DestinationPath $zipPath -CompressionLevel Optimal -Force

$lines = New-Object System.Collections.Generic.List[string]
$zipHash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$lines.Add("$zipHash  $stageName.zip")
foreach ($bin in @(
    'widgets\GlassLauncher.exe',
    'widgets\GlassClock.exe',
    'widgets\GlassPulse.exe',
    'widgets\DynamicIsland.exe',
    'widgets\GlassNotes.exe',
    'widgets\GlassStats.exe',
    'widgets\GlassFocus.exe',
    'widgets\GlassClip.exe',
    'tools\SmartRamGuard\SmartRamGuard.exe',
    'tools\SmartBrowserRouter\SmartBrowserRouter.exe'
)) {
    $full = Join-Path $stageDir $bin
    $h = (Get-FileHash -Path $full -Algorithm SHA256).Hash.ToLowerInvariant()
    $lines.Add("$h  $bin")
}
[System.IO.File]::WriteAllLines($shaPath, $lines, (New-Object System.Text.UTF8Encoding($false)))

Remove-Item $stageDir -Recurse -Force
$sizeMb = [math]::Round((Get-Item $zipPath).Length / 1MB, 2)
Write-Host "[OK] Packaged: $zipPath ($sizeMb MB)" -ForegroundColor Green
Write-Host "[OK] Checksums: $shaPath" -ForegroundColor Green
Get-Content $shaPath
