# build.ps1 —— 一键离线编译全套 GlassDesktop 原生 x64 组件
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
$out = Split-Path -Parent $src
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$fw  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$wpf = "$fw\WPF"
$winmd = 'C:\Windows\System32\WinMetadata'

Write-Host '[1/4] Building GlassLauncher.exe...'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
    /r:System.Management.dll `
    /out:"$out\GlassLauncher.exe" "$src\GlassLauncher.cs"
if ($LASTEXITCODE -ne 0) { throw 'GlassLauncher build failed' }

Write-Host '[2/4] Building GlassClock.exe...'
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

Write-Host '[3/4] Building GlassPulse.exe...'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 @mediaRefs `
    /out:"$out\GlassPulse.exe" "$src\GlassPulse.cs" "$src\MediaHub.cs"
if ($LASTEXITCODE -ne 0) { throw 'GlassPulse build failed' }

Write-Host '[4/4] Building DynamicIsland.exe...'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 @mediaRefs `
    /out:"$out\DynamicIsland.exe" "$src\DynamicIsland.cs" "$src\MediaHub.cs"
if ($LASTEXITCODE -ne 0) { throw 'DynamicIsland build failed' }

Get-Item "$out\GlassLauncher.exe","$out\GlassClock.exe","$out\GlassPulse.exe","$out\DynamicIsland.exe" |
    Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize
