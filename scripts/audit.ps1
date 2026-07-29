#Requires -Version 5.1
<#
.SYNOPSIS
  Studio / v0.2 honesty audit gates (Pester, dotnet test, docs, layout, schemas).

.DESCRIPTION
  Runs non-QEMU CI plus static Studio/v0.2 checks. Prints AUDIT_RESULT=PASS or FAIL.

  Gates:
    1. Pester unit + dotnet test via ci-local -SkipQemu (unless -SkipTests)
    2. docs/RELEASES.md contains Future Products and Baremetal Server separate-product wording
    3. No Companion / Overlay / Server product code folders under src/
    4. schemas/events/event.schema.json exists

.PARAMETER SkipInstall
  Pass -SkipInstall through to ci-local / bootstrap-deps.

.PARAMETER SkipTests
  Skip invoking ci-local (static gates only). Useful when tests already ran.

.PARAMETER SkipDotNet
  Pass -SkipDotNet to ci-local (engine-only / Pester-focused).
#>
[CmdletBinding()]
param(
    [switch]$SkipInstall,
    [switch]$SkipTests,
    [switch]$SkipDotNet
)

$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $RepoRoot

$failures = New-Object System.Collections.Generic.List[string]

function Write-Audit {
    param([string]$Message)
    Write-Host "[audit] $Message"
}

function Add-Failure {
    param([string]$Message)
    [void]$failures.Add($Message)
    Write-Host "[audit] FAIL: $Message"
}

# --- 1) tests (Pester + dotnet via ci-local; QEMU skipped) ---
if ($SkipTests) {
    Write-Audit 'Skipping tests (-SkipTests).'
}
else {
    Write-Audit '== ci-local -SkipQemu (Pester + dotnet) =='
    $ciLocal = Join-Path $RepoRoot 'scripts\ci-local.ps1'
    $ciArgs = @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass',
        '-File', $ciLocal,
        '-SkipQemu'
    )
    if ($SkipInstall) { $ciArgs += '-SkipInstall' }
    if ($SkipDotNet) { $ciArgs += '-SkipDotNet' }

    $ciProc = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') `
        -ArgumentList $ciArgs `
        -Wait -PassThru -NoNewWindow
    $ciExit = $ciProc.ExitCode
    if ($null -eq $ciExit) { $ciExit = 0 }
    if ($ciExit -ne 0) {
        Add-Failure "ci-local failed (exit $ciExit)."
    }
    else {
        Write-Audit 'ci-local PASS (QEMU skipped).'
    }
}

# --- 2) RELEASES.md Future Products / Baremetal Server wording ---
Write-Audit '== docs/RELEASES.md Future Products / Baremetal Server =='
$releasesPath = Join-Path $RepoRoot 'docs\RELEASES.md'
if (-not (Test-Path -LiteralPath $releasesPath)) {
    Add-Failure 'Missing docs/RELEASES.md.'
}
else {
    $releasesText = Get-Content -LiteralPath $releasesPath -Raw
    if ($releasesText -notmatch 'Future Products') {
        Add-Failure 'docs/RELEASES.md missing "Future Products" wording.'
    }
    else {
        Write-Audit 'Found "Future Products".'
    }
    # Baremetal Server called out as a separate product (not a v2.0 tag of this repo).
    $serverOk = ($releasesText -match 'Baremetal Server') -and (
        ($releasesText -match 'separate product') -or
        ($releasesText -match 'separate repository') -or
        ($releasesText -match 'not a v2\.0 tag')
    )
    if (-not $serverOk) {
        Add-Failure 'docs/RELEASES.md missing Baremetal Server separate-product wording.'
    }
    else {
        Write-Audit 'Found Baremetal Server separate-product wording.'
    }
}

# --- 3) no Companion / Overlay / Server product folders under src/ ---
Write-Audit '== src/ product-folder gate (no Companion/Overlay/Server) =='
$srcRoot = Join-Path $RepoRoot 'src'
$forbiddenNamePattern = '(?i)(Companion|Overlay|Server)'
$badDirs = @()
if (Test-Path -LiteralPath $srcRoot) {
    $badDirs = @(
        Get-ChildItem -LiteralPath $srcRoot -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match $forbiddenNamePattern }
    )
}
if ($badDirs.Count -gt 0) {
    $names = ($badDirs | ForEach-Object { $_.Name }) -join ', '
    Add-Failure "Forbidden product folders under src/: $names"
}
else {
    Write-Audit 'No Companion/Overlay/Server product folders under src/.'
}

# --- 4) event schema ---
Write-Audit '== schemas/events/event.schema.json =='
$eventSchema = Join-Path $RepoRoot 'schemas\events\event.schema.json'
if (-not (Test-Path -LiteralPath $eventSchema)) {
    Add-Failure 'Missing schemas/events/event.schema.json.'
}
else {
    Write-Audit 'event.schema.json present.'
}

# --- result ---
if ($failures.Count -gt 0) {
    Write-Audit ("$($failures.Count) gate(s) failed.")
    Write-Host 'AUDIT_RESULT=FAIL'
    exit 1
}

Write-Audit 'All gates passed.'
Write-Host 'AUDIT_RESULT=PASS'
exit 0
