#Requires -Version 5.1
<#
.SYNOPSIS
  One-command local CI for baremetal (unit tests + optional QEMU ESP smoke).

.DESCRIPTION
  1. Ensures toolchain via scripts/bootstrap-deps.ps1 (detect-first → .baremetal/)
  2. Runs Pester unit tests under tests/unit
  3. Unless -SkipQemu: runs tests/qemu/run-qemu-smoke.ps1 (ESP-disk preferred under OVMF)
  4. With -Full: requires -WindowsWim and runs the full/BYO path

  Exit codes:
    0  all selected steps passed
    1  unit test failure, smoke failure, or invalid arguments
    2  toolchain bootstrap reported critical tools missing

.PARAMETER SkipQemu
  Skip QEMU / OVMF guest smoke (still runs unit tests + toolchain ensure).

.PARAMETER Full
  Optional Windows Boot Manager / windows-kind path. Requires -WindowsWim.

.PARAMETER WindowsWim
  Path to a user-supplied Windows install WIM (never shipped in this repo).

.PARAMETER SkipInstall
  Pass -SkipInstall to bootstrap-deps (detect/write toolchain.json only).

.PARAMETER TimeoutSec
  QEMU smoke timeout (seconds). Default 1200.
#>
[CmdletBinding()]
param(
    [switch]$SkipQemu,
    [switch]$Full,
    [string]$WindowsWim,
    [switch]$SkipInstall,
    [int]$TimeoutSec = 1200
)

$ErrorActionPreference = 'Stop'
# Do not enable Set-StrictMode here: bootstrap-deps and Pester scripts are not StrictMode-clean
# and inherit the caller's mode when invoked with &.

$RepoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $RepoRoot

function Write-Ci {
    param([string]$Message)
    Write-Host "[ci-local] $Message"
}

function Exit-Ci {
    param(
        [int]$Code,
        [string]$Message
    )
    if ($Message) {
        if ($Code -eq 0) { Write-Ci $Message }
        else { Write-Host "[ci-local] FAIL: $Message" }
    }
    exit $Code
}

# --- validate switches ---
if ($Full -and [string]::IsNullOrWhiteSpace($WindowsWim)) {
    Exit-Ci -Code 1 -Message '-Full requires -WindowsWim <path> (BYO Windows WIM; not in repo).'
}
if (-not [string]::IsNullOrWhiteSpace($WindowsWim) -and -not (Test-Path -LiteralPath $WindowsWim)) {
    Exit-Ci -Code 1 -Message "WindowsWim not found: $WindowsWim"
}
if (-not [string]::IsNullOrWhiteSpace($WindowsWim) -and -not $Full) {
    Write-Ci 'Note: -WindowsWim provided without -Full; enabling -Full.'
    $Full = $true
}

# --- 1) toolchain ---
Write-Ci '== bootstrap-deps (detect-first) =='
$bootstrap = Join-Path $RepoRoot 'scripts\bootstrap-deps.ps1'
# Run bootstrap in a fresh process so its exit code and scope stay isolated.
$bootArgList = @(
    '-NoProfile', '-ExecutionPolicy', 'Bypass',
    '-File', $bootstrap
)
if ($SkipInstall) { $bootArgList += '-SkipInstall' }
$bootProc = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') `
    -ArgumentList $bootArgList `
    -Wait -PassThru -NoNewWindow
$bootExit = $bootProc.ExitCode
if ($null -eq $bootExit) { $bootExit = 0 }
if ($bootExit -eq 2) {
    Exit-Ci -Code 2 -Message 'bootstrap-deps reported critical ADK/system tools missing (exit 2).'
}
if ($bootExit -ne 0) {
    Exit-Ci -Code 1 -Message "bootstrap-deps failed (exit $bootExit)."
}

$toolchainPath = Join-Path $RepoRoot '.baremetal\toolchain.json'
if (-not (Test-Path -LiteralPath $toolchainPath)) {
    Exit-Ci -Code 2 -Message "Missing $toolchainPath after bootstrap."
}

# --- 2) unit tests ---
Write-Ci '== unit tests (Pester) =='
try {
    Import-Module Pester -MinimumVersion 5.0.0 -ErrorAction Stop
}
catch {
    Exit-Ci -Code 1 -Message "Pester 5+ required. Install-Module Pester -MinimumVersion 5 -Scope CurrentUser. ($_)"
}

$pesterResult = Invoke-Pester -Path (Join-Path $RepoRoot 'tests\unit') -PassThru
if ($null -eq $pesterResult) {
    Exit-Ci -Code 1 -Message 'Invoke-Pester returned no result object.'
}
if ($pesterResult.FailedCount -gt 0) {
    Exit-Ci -Code 1 -Message "Pester failed: $($pesterResult.FailedCount) failed, $($pesterResult.PassedCount) passed."
}
Write-Ci "unit tests PASS ($($pesterResult.PassedCount) passed)"

# --- 3) qemu smoke (ESP path) ---
if ($SkipQemu) {
    Write-Ci 'Skipping QEMU smoke (-SkipQemu).'
    Exit-Ci -Code 0 -Message 'ci-local PASS (unit only)'
}

Write-Ci '== QEMU smoke (ESP-disk preferred; OVMF required; SeaBIOS never a pass) =='

if ($Full) {
    Write-Ci "Full/BYO path: WindowsWim=$WindowsWim"
    $fullScript = Join-Path $RepoRoot 'tests\qemu\run-qemu-full.ps1'
    & $fullScript -RepoRoot $RepoRoot -WindowsWim $WindowsWim -TimeoutSec $TimeoutSec
    $smokeExit = $LASTEXITCODE
    if ($null -eq $smokeExit) { $smokeExit = 0 }
    if ($smokeExit -ne 0) {
        Exit-Ci -Code 1 -Message "run-qemu-full / smoke failed (exit $smokeExit)."
    }
}
else {
    Write-Ci 'Default synthetic CI smoke via run-qemu-smoke.ps1 (ESP preferred).'
    $smokeScript = Join-Path $RepoRoot 'tests\qemu\run-qemu-smoke.ps1'
    & $smokeScript -RepoRoot $RepoRoot -TimeoutSec $TimeoutSec
    $smokeExit = $LASTEXITCODE
    if ($null -eq $smokeExit) { $smokeExit = 0 }
    if ($smokeExit -ne 0) {
        Exit-Ci -Code 1 -Message "run-qemu-smoke failed (exit $smokeExit)."
    }
}

Exit-Ci -Code 0 -Message 'ci-local PASS'
