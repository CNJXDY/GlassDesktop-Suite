# Reversible AMD Ryzen Laptop High Performance Power Scheme Thermal & Noise Tuning
# Keeps 100% peak boost under load while eliminating unnecessary idle turbo heat & fan noise
param(
    [string]$SchemeGuid = '8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c',
    [switch]$Rollback
)
$ErrorActionPreference = 'Stop'

if ($Rollback) {
    & powercfg.exe /setacvalueindex $SchemeGuid SUB_PROCESSOR be337238-0d82-4146-a960-4f3749d470c7 2
    & powercfg.exe /setdcvalueindex $SchemeGuid SUB_PROCESSOR be337238-0d82-4146-a960-4f3749d470c7 2
    & powercfg.exe /setacvalueindex $SchemeGuid SUB_PROCESSOR 36687f9e-e3a5-4dbf-b1dc-15eb381c6863 0
    & powercfg.exe /setdcvalueindex $SchemeGuid SUB_PROCESSOR 36687f9e-e3a5-4dbf-b1dc-15eb381c6863 0
    & powercfg.exe /setacvalueindex $SchemeGuid SUB_PROCESSOR 0cc5b647-c1df-4637-891a-dec35c318583 100
    & powercfg.exe /setdcvalueindex $SchemeGuid SUB_PROCESSOR 0cc5b647-c1df-4637-891a-dec35c318583 100
    & powercfg.exe /setacvalueindex $SchemeGuid SUB_PCIEXPRESS ee12f906-d277-404b-b6da-e5fa1a576df5 0
    & powercfg.exe /setdcvalueindex $SchemeGuid SUB_PCIEXPRESS ee12f906-d277-404b-b6da-e5fa1a576df5 0
    & powercfg.exe /setactive $SchemeGuid
    Write-Host "[OK] Restored default High Performance power scheme ($SchemeGuid)." -ForegroundColor Yellow
    return
}

# PERFBOOSTMODE = 4 (Efficient Aggressive)
& powercfg.exe /setacvalueindex $SchemeGuid SUB_PROCESSOR be337238-0d82-4146-a960-4f3749d470c7 4
& powercfg.exe /setdcvalueindex $SchemeGuid SUB_PROCESSOR be337238-0d82-4146-a960-4f3749d470c7 4
# PERFEPP = 20% AC / 50% DC
& powercfg.exe /setacvalueindex $SchemeGuid SUB_PROCESSOR 36687f9e-e3a5-4dbf-b1dc-15eb381c6863 20
& powercfg.exe /setdcvalueindex $SchemeGuid SUB_PROCESSOR 36687f9e-e3a5-4dbf-b1dc-15eb381c6863 50
# CPMINCORES = 25% AC / 10% DC
& powercfg.exe /setacvalueindex $SchemeGuid SUB_PROCESSOR 0cc5b647-c1df-4637-891a-dec35c318583 25
& powercfg.exe /setdcvalueindex $SchemeGuid SUB_PROCESSOR 0cc5b647-c1df-4637-891a-dec35c318583 10
# PCIe ASPM = 0 (Off) AC / 1 (Moderate) DC
& powercfg.exe /setacvalueindex $SchemeGuid SUB_PCIEXPRESS ee12f906-d277-404b-b6da-e5fa1a576df5 0
& powercfg.exe /setdcvalueindex $SchemeGuid SUB_PCIEXPRESS ee12f906-d277-404b-b6da-e5fa1a576df5 1
& powercfg.exe /setactive $SchemeGuid
Write-Host "[OK] Tuned and activated Ryzen High Performance power scheme ($SchemeGuid)." -ForegroundColor Green
