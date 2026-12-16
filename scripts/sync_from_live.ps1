#Requires -Version 5.1
<#
.SYNOPSIS
    Sync live wallpapers from the local machine back into the GlassDesktop-Suite repository.
    Note: C# widget sources in the repo use portable dynamic path discovery, so widgets are
    best edited inside the repo first and deployed via scripts\deploy_to_live.ps1.
#>
param(
    [string]$WallpaperRoot = (Join-Path $env:LOCALAPPDATA 'GlassDesktopSuite\wallpapers')
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot

Write-Host "=== Syncing Live Wallpapers -> Repository ===" -ForegroundColor Cyan
foreach ($wp in @('guofeng-weather', 'cyber-monolith', 'obsidian-singularity')) {
    $src = Join-Path $WallpaperRoot $wp
    $dst = Join-Path $repoRoot "wallpapers\$wp"
    if (Test-Path $src) {
        if (-not (Test-Path $dst)) { New-Item -ItemType Directory -Path $dst -Force | Out-Null }
        Get-ChildItem -Path $src -File | Where-Object { $_.Extension -notin @('.log', '.bak', '.tmp') } | ForEach-Object {
            Copy-Item -Path $_.FullName -Destination (Join-Path $dst $_.Name) -Force
        }
        Write-Host "  [OK] Synced wallpaper: $wp" -ForegroundColor Green
    } else {
        Write-Host "  [SKIP] Not found on live machine: $src" -ForegroundColor Yellow
    }
}

Write-Host "`nRun 'git status' and 'git diff' in $repoRoot to review changes before committing." -ForegroundColor Cyan
