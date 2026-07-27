#Requires -Version 5.1
<#
.SYNOPSIS
  Build a tiny synthetic WIM via New-BaremetalCaptureFixtureWim (DISM /Capture-Image).
  Does NOT include or require a Windows retail ISO/WIM.

.DESCRIPTION
  DISM /Capture-Image typically requires an elevated shell. When elevation is missing,
  this script fails clearly (does not silently invent a fake WIM).

.PARAMETER OutputPath
  Destination .wim path (default: out/images/demo.wim for WinPE bake-in).

.PARAMETER SourceRoot
  Folder to capture (default: tests/fixtures/synthetic-root, created if needed).
#>
[CmdletBinding()]
param(
    [string]$OutputPath,
    [string]$SourceRoot,
    [string]$ImageName = 'baremetal-synthetic',
    [string]$DismPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Import-Module (Join-Path $repoRoot 'engine\Baremetal.psd1') -Force

if (-not $OutputPath) {
    $OutputPath = Join-Path $repoRoot 'out\images\demo.wim'
}

if (-not $SourceRoot) {
    $defaultRoot = Join-Path $repoRoot 'tests\fixtures\synthetic-root'
    if (-not (Test-Path -LiteralPath $defaultRoot) -or
        -not (Test-Path -LiteralPath (Join-Path $defaultRoot 'Baremetal\FIXTURE'))) {
        $null = New-BaremetalFixtureWimContent -Root $defaultRoot
    }
    $SourceRoot = $defaultRoot
}

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
$isAdmin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Warning 'DISM Capture-Image usually requires an elevated PowerShell. Continuing; failure message will be explicit if access is denied.'
}

$captureParams = @{
    OutputPath = $OutputPath
    SourceRoot = $SourceRoot
    ImageName  = $ImageName
}
if ($DismPath) { $captureParams['DismPath'] = $DismPath }

try {
    $result = New-BaremetalCaptureFixtureWim @captureParams
}
catch {
    $msg = [string]$_
    if ($msg -match '(?i)access is denied|requires elevation|elevated permissions|0x80070005|740|administrator') {
        Write-Host 'FAILED: DISM Capture-Image needs elevation (Run as Administrator) to create the synthetic fixture WIM.'
        Write-Host "Source root (directory fallback for host smoke / WinPE overlay): $SourceRoot"
        Write-Host "Expected WIM path once captured: $OutputPath"
    }
    throw
}

Write-Host "OK: $($result.Path)"
Get-Item -LiteralPath $result.Path | Select-Object FullName, Length, LastWriteTime
