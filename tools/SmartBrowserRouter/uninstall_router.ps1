#Requires -Version 5.1
# Uninstall / rollback script for SmartBrowserRouter HKCU browser registration.
$ErrorActionPreference = 'Continue'
Write-Host "=== Removing SmartBrowserRouter Windows Registration ===" -ForegroundColor Cyan
Remove-Item -Path 'HKCU:\Software\Clients\StartMenuInternet\SmartBrowserRouter' -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -Path 'HKCU:\Software\Classes\SmartBrowserRouterURL' -Recurse -Force -ErrorAction SilentlyContinue
Remove-ItemProperty -Path 'HKCU:\Software\RegisteredApplications' -Name 'SmartBrowserRouter' -ErrorAction SilentlyContinue
Write-Host "[OK] Unregistered SmartBrowserRouter (open Windows Default Apps to pick Edge or Chrome if previously selected)." -ForegroundColor Green
