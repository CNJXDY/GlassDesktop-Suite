# Build SmartBrowserRouter.exe and optionally register in HKCU Default Apps
param(
    [switch]$Register
)
$ErrorActionPreference = 'Stop'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$outExe = Join-Path $PSScriptRoot 'SmartBrowserRouter.exe'
$srcCs  = Join-Path $PSScriptRoot 'SmartBrowserRouter.cs'

& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /r:System.Management.dll /out:$outExe $srcCs
if ($LASTEXITCODE -ne 0) { throw "SmartBrowserRouter build failed (exit=$LASTEXITCODE)" }
Write-Host "[OK] Built $outExe" -ForegroundColor Green

if ($Register) {
    $progId = 'SmartBrowserRouterURL'
    $cmd = "`"$outExe`" `"%1`""
    New-Item -Path "HKCU:\Software\Classes\$progId\shell\open\command" -Force | Out-Null
    Set-ItemProperty -Path "HKCU:\Software\Classes\$progId" -Name '(Default)' -Value 'Smart Browser Router URL'
    Set-ItemProperty -Path "HKCU:\Software\Classes\$progId\shell\open\command" -Name '(Default)' -Value $cmd

    $cap = 'HKCU:\Software\Clients\StartMenuInternet\SmartBrowserRouter\Capabilities'
    New-Item -Path "$cap\URLAssociations" -Force | Out-Null
    New-Item -Path 'HKCU:\Software\Clients\StartMenuInternet\SmartBrowserRouter\shell\open\command' -Force | Out-Null
    Set-ItemProperty -Path 'HKCU:\Software\Clients\StartMenuInternet\SmartBrowserRouter' -Name '(Default)' -Value 'SmartBrowserRouter'
    Set-ItemProperty -Path $cap -Name 'ApplicationName' -Value 'SmartBrowserRouter'
    Set-ItemProperty -Path $cap -Name 'ApplicationDescription' -Value 'Route foreign URLs/apps to Chrome and domestic URLs/apps to Edge (0 MB resident RAM)'
    Set-ItemProperty -Path "$cap\URLAssociations" -Name 'http'  -Value $progId
    Set-ItemProperty -Path "$cap\URLAssociations" -Name 'https' -Value $progId
    Set-ItemProperty -Path 'HKCU:\Software\Clients\StartMenuInternet\SmartBrowserRouter\shell\open\command' -Name '(Default)' -Value "`"$outExe`""

    New-Item -Path 'HKCU:\Software\RegisteredApplications' -Force | Out-Null
    Set-ItemProperty -Path 'HKCU:\Software\RegisteredApplications' -Name 'SmartBrowserRouter' -Value 'Software\Clients\StartMenuInternet\SmartBrowserRouter\Capabilities'
    Write-Host "[OK] Registered SmartBrowserRouter in Windows Default Apps. Open ms-settings:defaultapps and select SmartBrowserRouter." -ForegroundColor Cyan
}
