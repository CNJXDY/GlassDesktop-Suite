# Build all 10 native x64 binaries in GlassDesktop-Suite (zero NuGet / zero Visual Studio required!)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

Write-Host '=== [1/3] Building GlassWidgets (Launcher, Clock, Pulse, Island, Notes, Stats, Focus, Clip) ===' -ForegroundColor Cyan
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'widgets\src\build.ps1')
if ($LASTEXITCODE -ne 0) { throw 'GlassWidgets build failed' }

Write-Host '=== [2/3] Building SmartRamGuard ===' -ForegroundColor Cyan
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\SmartRamGuard\build.ps1')
if ($LASTEXITCODE -ne 0) { throw 'SmartRamGuard build failed' }

Write-Host '=== [3/3] Building SmartBrowserRouter ===' -ForegroundColor Cyan
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\SmartBrowserRouter\build_and_register.ps1')
if ($LASTEXITCODE -ne 0) { throw 'SmartBrowserRouter build failed' }

Write-Host '=== All 10 native x64 binaries built successfully ===' -ForegroundColor Green
