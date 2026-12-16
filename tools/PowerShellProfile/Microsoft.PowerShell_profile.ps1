# GlassDesktop-Suite PowerShell 5.1+ Productivity Profile
# Copy to $PROFILE (e.g., ~\Documents\WindowsPowerShell\Microsoft.PowerShell_profile.ps1)
try {
    [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
} catch {}

if (Get-Module -ListAvailable PSReadLine) {
    try {
        Import-Module PSReadLine -ErrorAction SilentlyContinue
        $ver = (Get-Module PSReadLine).Version
        Set-PSReadLineOption -EditMode Windows -HistoryNoDuplicates:$true -HistorySearchCursorMovesToEnd:$true -BellStyle None
        Set-PSReadLineKeyHandler -Key UpArrow -Function HistorySearchBackward
        Set-PSReadLineKeyHandler -Key DownArrow -Function HistorySearchForward
        Set-PSReadLineKeyHandler -Key Tab -Function MenuComplete
        if ($ver -ge [Version]'2.2.0') {
            Set-PSReadLineOption -PredictionSource History -PredictionViewStyle InlineView
        }
    } catch {}
}

# Portable helpers (set $env:GLASSDESKTOP_LAUNCHER / $env:SMARTRAMGUARD_EXE if installed in a custom directory)
function _GetGlassLauncher {
    $defaultLauncher = Join-Path $env:LOCALAPPDATA 'GlassDesktopSuite\widgets\GlassLauncher.exe'
    foreach ($p in @($env:GLASSDESKTOP_LAUNCHER, $defaultLauncher)) {
        if ($p -and (Test-Path $p)) { return $p }
    }
    return $null
}

function ram {
    $defaultGuard = Join-Path $env:LOCALAPPDATA 'GlassDesktopSuite\SmartRamGuard\SmartRamGuard.exe'
    $altGuard     = Join-Path $env:LOCALAPPDATA 'GlassDesktopSuite\widgets\SmartRamGuard.exe'
    foreach ($p in @($env:SMARTRAMGUARD_EXE, $defaultGuard, $altGuard)) {
        if ($p -and (Test-Path $p)) { Start-Process -FilePath $p -ArgumentList '--force','--notify' -NoNewWindow; return }
    }
    Write-Warning 'SmartRamGuard.exe not found. Set $env:SMARTRAMGUARD_EXE or run scripts\deploy_to_live.ps1.'
}

function wp-auto  { $l = _GetGlassLauncher; if ($l) { Start-Process $l -ArgumentList '--set-prop','weatherMode=0','已恢复实时天气同步' } }
function wp-clear { $l = _GetGlassLauncher; if ($l) { Start-Process $l -ArgumentList '--set-prop','weatherMode=1','清风朗月 · 晴' } }
function wp-rain  { $l = _GetGlassLauncher; if ($l) { Start-Process $l -ArgumentList '--set-prop','weatherMode=2','江南烟雨 · 雨' } }
function wp-snow  { $l = _GetGlassLauncher; if ($l) { Start-Process $l -ArgumentList '--set-prop','weatherMode=3','踏雪寒亭 · 雪' } }
