#Requires -Version 5.1
<#
.SYNOPSIS
  Optional QEMU + OVMF full path that applies a user-supplied Windows WIM.

.DESCRIPTION
  Skips (exit 0 with clear message) when -WindowsWim is not provided.
  When provided, boots the WinPE ISO under OVMF with disk serial=BMTEST001
  and expects PROVISION_OK plus (best-effort) Windows Boot Manager evidence.

  Never treats SeaBIOS as success. OVMF missing => SKIPPED message + exit 1.

.PARAMETER WindowsWim
  Path to a BYO Windows install WIM (not shipped in this repo).
#>
[CmdletBinding()]
param(
    [string]$RepoRoot,
    [string]$WindowsWim,
    [string]$IsoPath,
    [int]$TimeoutSec = 1200
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $RepoRoot) {
    $here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
    $RepoRoot = (Resolve-Path (Join-Path $here '..\..')).Path
}

if ([string]::IsNullOrWhiteSpace($WindowsWim)) {
    Write-Host 'SKIPPED: run-qemu-full.ps1 requires -WindowsWim <path-to-windows.wim> (BYO; not in repo).'
    Write-Host 'Default CI smoke uses synthetic image only: .\tests\qemu\run-qemu-smoke.ps1'
    exit 0
}

if (-not (Test-Path -LiteralPath $WindowsWim)) {
    Write-Host "FAILED: WindowsWim not found: $WindowsWim"
    exit 1
}

$toolchainPath = Join-Path $RepoRoot '.baremetal\toolchain.json'
if (-not (Test-Path -LiteralPath $toolchainPath)) {
    Write-Host 'Missing toolchain.json ??? run scripts/bootstrap-deps.ps1'
    exit 1
}
$tc = Get-Content -LiteralPath $toolchainPath -Raw -Encoding UTF8 | ConvertFrom-Json
$ovmf = [string]$tc.paths.ovmf
if (-not $tc.ovmfFound -or -not $ovmf -or -not (Test-Path -LiteralPath $ovmf)) {
    Write-Host 'SKIPPED: OVMF firmware not configured'
    Write-Host 'Full UEFI path requires OVMF; SeaBIOS is never a pass.'
    exit 1
}

Write-Host "[qemu-full] WindowsWim=$WindowsWim"
Write-Host '[qemu-full] Note: WinPE ISO must be rebuilt to reference this WIM (kind=windows).'
Write-Host '[qemu-full] Delegating boot/serial wait to run-qemu-smoke.ps1 (PROVISION_OK gate).'
Write-Host '[qemu-full] Boot Manager assertion is best-effort in v0.1; synthetic smoke remains the CI gate.'

$smoke = Join-Path $PSScriptRoot 'run-qemu-smoke.ps1'
$smokeParams = @{
    RepoRoot   = $RepoRoot
    TimeoutSec = $TimeoutSec
    Full       = $true
}
if ($IsoPath) { $smokeParams['IsoPath'] = $IsoPath }
& $smoke @smokeParams
exit $LASTEXITCODE

