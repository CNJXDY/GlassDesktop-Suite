# build.ps1 —— 一键离线编译全套 GlassDesktop 原生 x64 组件
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
$out = Split-Path -Parent $src
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$fw  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$wpf = "$fw\WPF"
$winmd = 'C:\Windows\System32\WinMetadata'

Write-Host '[1/8] Building GlassLauncher.exe...'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
    /r:System.Management.dll `
    /out:"$out\GlassLauncher.exe" "$src\GlassLauncher.cs"
if ($LASTEXITCODE -ne 0) { throw 'GlassLauncher build failed' }

Write-Host '[2/8] Building GlassClock.exe...'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
    /r:"$wpf\PresentationFramework.dll" /r:"$wpf\PresentationCore.dll" /r:"$wpf\WindowsBase.dll" /r:"$fw\System.Xaml.dll" `
    /out:"$out\GlassClock.exe" "$src\GlassClock.cs"
if ($LASTEXITCODE -ne 0) { throw 'GlassClock build failed' }

$mediaRefs = @(
    "/r:$wpf\PresentationFramework.dll",
    "/r:$wpf\PresentationCore.dll",
    "/r:$wpf\WindowsBase.dll",
    "/r:$fw\System.Xaml.dll",
    "/r:$fw\System.Runtime.dll",
    "/r:$fw\System.Runtime.InteropServices.WindowsRuntime.dll",
    "/r:$winmd\Windows.Media.winmd",
    "/r:$winmd\Windows.Foundation.winmd",
    "/r:$winmd\Windows.Storage.winmd"
)

Write-Host '[3/8] Building GlassPulse.exe...'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 @mediaRefs `
    /out:"$out\GlassPulse.exe" "$src\GlassPulse.cs" "$src\MediaHub.cs"
if ($LASTEXITCODE -ne 0) { throw 'GlassPulse build failed' }

Write-Host '[4/8] Building DynamicIsland.exe...'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 @mediaRefs `
    /out:"$out\DynamicIsland.exe" "$src\DynamicIsland.cs" "$src\MediaHub.cs"
if ($LASTEXITCODE -ne 0) { throw 'DynamicIsland build failed' }

$wpfRefs = @(
    "/r:$wpf\PresentationFramework.dll",
    "/r:$wpf\PresentationCore.dll",
    "/r:$wpf\WindowsBase.dll",
    "/r:$fw\System.Xaml.dll"
)

Write-Host '[5/8] Building GlassNotes.exe...'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 @wpfRefs `
    /out:"$out\GlassNotes.exe" "$src\GlassNotes.cs"
if ($LASTEXITCODE -ne 0) { throw 'GlassNotes build failed' }

Write-Host '[6/8] Building GlassStats.exe...'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 @wpfRefs `
    /out:"$out\GlassStats.exe" "$src\GlassStats.cs"
if ($LASTEXITCODE -ne 0) { throw 'GlassStats build failed' }

Write-Host '[7/8] Building GlassFocus.exe...'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 @wpfRefs `
    /out:"$out\GlassFocus.exe" "$src\GlassFocus.cs"
if ($LASTEXITCODE -ne 0) { throw 'GlassFocus build failed' }

Write-Host '[8/8] Building GlassClip.exe...'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 @wpfRefs `
    /out:"$out\GlassClip.exe" "$src\GlassClip.cs"
if ($LASTEXITCODE -ne 0) { throw 'GlassClip build failed' }

Get-Item "$out\GlassLauncher.exe","$out\GlassClock.exe","$out\GlassPulse.exe","$out\DynamicIsland.exe","$out\GlassNotes.exe","$out\GlassStats.exe","$out\GlassFocus.exe","$out\GlassClip.exe" |
    Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize
