# Build SmartRamGuard.exe (native x64 .NET Framework 4.x, 0 external deps)
$ErrorActionPreference = 'Stop'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$outExe = Join-Path $PSScriptRoot 'SmartRamGuard.exe'
$srcCs  = Join-Path $PSScriptRoot 'SmartRamGuard.cs'

& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /out:$outExe $srcCs
if ($LASTEXITCODE -ne 0) { throw "SmartRamGuard build failed (exit=$LASTEXITCODE)" }
Get-Item $outExe | Select-Object Name, Length, LastWriteTime
