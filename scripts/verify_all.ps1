#Requires -Version 5.1
<#
.SYNOPSIS
    Run full pre-commit / CI verification for GlassDesktop-Suite:
    1) Validate all JSON files
    2) Build all 10 native x64 C# binaries
    3) Run SmartBrowserRouter --test routing self-test suite
    4) Run privacy / secrets / hardcoded personal-path audit
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

Write-Host '=== [1/4] Validating all JSON configuration files ===' -ForegroundColor Cyan
$jsonFiles = Get-ChildItem -Path $repo -Recurse -Filter '*.json' | Where-Object { $_.FullName -notmatch '\\(\.git|dist)\\' }
foreach ($f in $jsonFiles) {
    Get-Content $f.FullName -Raw -Encoding UTF8 | ConvertFrom-Json | Out-Null
    Write-Host ("  [OK] " + $f.FullName.Replace($repo, '')) -ForegroundColor Green
}

Write-Host "`n=== [2/4] Building all 10 native x64 binaries ===" -ForegroundColor Cyan
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'build_all.ps1')
if ($LASTEXITCODE -ne 0) { throw "build_all.ps1 failed (exit=$LASTEXITCODE)" }

Write-Host "`n=== [3/4] Running SmartBrowserRouter --test self-tests ===" -ForegroundColor Cyan
$tmpOut = Join-Path $env:TEMP 'glassdesktop_sbr_test.txt'
$proc = Start-Process -FilePath (Join-Path $repo 'tools\SmartBrowserRouter\SmartBrowserRouter.exe') `
    -ArgumentList '--test' -RedirectStandardOutput $tmpOut -Wait -PassThru -WindowStyle Hidden
Get-Content $tmpOut
Remove-Item $tmpOut -Force -ErrorAction SilentlyContinue
if ($proc.ExitCode -ne 0) { throw "SmartBrowserRouter --test failed (exit=$($proc.ExitCode))" }

Write-Host "`n=== [4/4] Running privacy & portability audit ===" -ForegroundColor Cyan
$textFiles = Get-ChildItem -Path $repo -Recurse -File | Where-Object {
    $_.FullName -notmatch '\\(\.git|dist)\\' -and
    $_.Extension -notin @('.exe', '.jpg', '.png', '.pdb', '.dll', '.zip')
}
$hits = @(Select-String -Path ($textFiles | Select-Object -ExpandProperty FullName) `
    -Pattern 'ghp_[A-Za-z0-9]{16,}|github_pat_[A-Za-z0-9_]{16,}|sk-[A-Za-z0-9]{16,}|C:\\Users\\[^\\]+' -ErrorAction SilentlyContinue)
if ($hits.Count -gt 0) {
    $hits | ForEach-Object { Write-Host ("  [AUDIT HIT] " + $_.Path.Replace($repo, '') + ":" + $_.LineNumber + "  " + $_.Line.Trim()) -ForegroundColor Red }
    throw "Audit detected $($hits.Count) potential leak(s)."
}
Write-Host '  [OK] 0 secrets / user-path leaks detected.' -ForegroundColor Green
Write-Host "`n=== ALL CHECKS PASSED ===" -ForegroundColor Green
