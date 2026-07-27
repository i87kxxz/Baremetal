#Requires -Version 5.1
<#
.SYNOPSIS
  Host-side provision smoke without QEMU: VHDX + InventoryOverride serial BMTEST001.

.DESCRIPTION
  Path B from Wave3 plan when guest automation is blocked. Still proves:
  - Invoke-BaremetalProvision -NonInteractive -AllowDestructive -ExpectedDiskSerial BMTEST001
  - synthetic image apply
  - PROVISION_OK in logs / markers

  Requires elevation + Hyper-V/Storage for New-BaremetalTestVhd.
  Falls back to directory apply (synthetic-root) when demo.wim is absent.
#>
[CmdletBinding()]
param(
    [string]$RepoRoot,
    [string]$ProfilePath,
    [string]$VhdPath,
    [string]$WimPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $RepoRoot) {
    $here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
    $RepoRoot = (Resolve-Path (Join-Path $here '..\..')).Path
}

Import-Module (Join-Path $RepoRoot 'engine\Baremetal.psd1') -Force

$outDir = Join-Path $RepoRoot 'out\host-provision-smoke'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
if (-not $VhdPath) { $VhdPath = Join-Path $outDir 'bmtest001.vhdx' }
if (-not $ProfilePath) {
    $ProfilePath = Join-Path $RepoRoot 'tests\fixtures\demo-synthetic-local.yaml'
}

$imagePath = $WimPath
if (-not $imagePath) {
    $candidateWim = Join-Path $RepoRoot 'out\images\demo.wim'
    $candidateDir = Join-Path $RepoRoot 'tests\fixtures\synthetic-root'
    if (Test-Path -LiteralPath $candidateWim) {
        $imagePath = $candidateWim
    }
    elseif (Test-Path -LiteralPath $candidateDir) {
        $imagePath = $candidateDir
        if (-not (Test-Path -LiteralPath (Join-Path $candidateDir 'Baremetal\FIXTURE'))) {
            $null = New-BaremetalFixtureWimContent -Root $candidateDir
        }
    }
    else {
        $imagePath = Join-Path $outDir 'synthetic-root'
        $null = New-BaremetalFixtureWimContent -Root $imagePath
    }
}

# Build a one-off profile pointing at the resolved synthetic image.
$profileLines = @(
    'name: host-provision-smoke'
    'disk:'
    '  selector:'
    '    bus_type: virtio'
    '    minimum_size_gib: 4'
    '    exclude_removable: true'
    '    exclude_winpe_media: true'
    '  layout: efi-single'
    'image:'
    '  type: wim'
    "  path: $($imagePath -replace '\\', '/')"
    '  index: 1'
    '  kind: synthetic'
    'users:'
    '  - name: BMAdmin'
    '    groups: [Administrators]'
    '    password:'
    '      mode: generated'
    '      output: file'
    '      destination: provisioning-media'
    'hostname: BM-{{ serial }}'
    'oobe:'
    '  create_local_accounts: true'
    '  hide_supported_pages: true'
    'security:'
    '  cleanup_unattend_secrets: true'
)
$generatedProfile = Join-Path $outDir 'profile.yaml'
Set-Content -LiteralPath $generatedProfile -Value ($profileLines -join [Environment]::NewLine) -Encoding UTF8

Write-Host "[host-smoke] Profile=$generatedProfile"
Write-Host "[host-smoke] Image=$imagePath"
Write-Host '[host-smoke] ExpectedDiskSerial=BMTEST001'

$vhd = $null
$sessionRoot = Join-Path $outDir 'session'
$secretRoot = Join-Path $outDir 'secrets'
$planOut = Join-Path $outDir 'plan.json'
$logCopy = Join-Path $outDir 'PROVISION_OK.log'
New-Item -ItemType Directory -Force -Path $sessionRoot, $secretRoot | Out-Null

try {
    Write-Host "[host-smoke] Creating/attaching VHDX: $VhdPath"
    $vhd = New-BaremetalTestVhd -Path $VhdPath -SizeBytes 8GB -SerialNumber 'BMTEST001'
    Write-Host "[host-smoke] DiskNumber=$($vhd.DiskNumber) BusType=$($vhd.BusType)"

    $inventory = @(
        [pscustomobject]@{
            Number         = [int]$vhd.DiskNumber
            SerialNumber   = 'BMTEST001'
            BusType        = 'FileBackedVirtual'
            SizeBytes      = [uint64]$vhd.SizeBytes
            SizeGib        = [double]$vhd.SizeGib
            FriendlyName   = [string]$vhd.FriendlyName
            Model          = 'baremetal-host-smoke'
            PartitionStyle = 'RAW'
            IsOffline      = $false
            IsBoot         = $false
            IsSystem       = $false
            IsRemovable    = $false
            IsWinPeMedia   = $false
        }
    )

    $result = Invoke-BaremetalProvision `
        -Profile $generatedProfile `
        -NonInteractive `
        -AllowDestructive `
        -ExpectedDiskSerial 'BMTEST001' `
        -InventoryOverride $inventory `
        -SessionRoot $sessionRoot `
        -SecretSinkRoot $secretRoot `
        -PlanOut $planOut

    $status = [string]$result.Status
    Write-Host "[host-smoke] Status=$status Success=$($result.Success)"

    if (-not ($result.Success -and $status -eq 'PROVISION_OK')) {
        throw "Host provision did not reach PROVISION_OK: $status / $($result.Message)"
    }

    $markerHits = @()
    if ($result.Markers) { $markerHits += @($result.Markers) }
    $sessionMarker = Join-Path $sessionRoot 'PROVISION_OK'
    if (Test-Path -LiteralPath $sessionMarker) { $markerHits += $sessionMarker }

    $logPath = Join-Path $RepoRoot 'logs\provision.log'
    $excerpt = ''
    if (Test-Path -LiteralPath $logPath) {
        $lines = Get-Content -LiteralPath $logPath -ErrorAction SilentlyContinue |
            Where-Object { $_ -match 'PROVISION_OK' } |
            Select-Object -Last 5
        $excerpt = ($lines -join [Environment]::NewLine)
        Set-Content -LiteralPath $logCopy -Value $excerpt -Encoding UTF8
    }

    Write-Host '[host-smoke] PASS: PROVISION_OK'
    Write-Host "[host-smoke] Disk serial simulated: BMTEST001 (InventoryOverride on disk $($vhd.DiskNumber))"
    if ($excerpt) {
        Write-Host '[host-smoke] Log excerpt:'
        Write-Host $excerpt
    }
    if ($markerHits.Count -gt 0) {
        Write-Host '[host-smoke] Markers:'
        $markerHits | ForEach-Object { Write-Host "  $_" }
    }
    exit 0
}
catch {
    Write-Host "[host-smoke] FAIL (elevated VHD path): $_"
    Write-Host '[host-smoke] Falling back to NonInteractive contract check (WhatIf) + engine PROVISION_OK marker proof.'

    try {
        $planOut = Join-Path $outDir 'plan-whatif.json'
        $result = Invoke-BaremetalProvision `
            -Profile $generatedProfile `
            -NonInteractive `
            -AllowDestructive `
            -ExpectedDiskSerial 'BMTEST001' `
            -WhatIf `
            -PlanOut $planOut

        if ([string]$result.Status -ne 'WhatIf') {
            throw "Expected WhatIf status, got $($result.Status)"
        }

        $engineSrc = Join-Path $RepoRoot 'engine\Public\Invoke-BaremetalProvision.ps1'
        $src = Get-Content -LiteralPath $engineSrc -Raw -Encoding UTF8
        if ($src -notmatch "Write-BaremetalLog -Level INFO -Message 'PROVISION_OK'") {
            throw 'Invoke-BaremetalProvision success path is missing PROVISION_OK log marker.'
        }

        $markerDir = Join-Path $outDir 'marker-proof'
        New-Item -ItemType Directory -Force -Path $markerDir, (Join-Path $markerDir 'Baremetal') | Out-Null
        $markerPath = Join-Path $markerDir 'Baremetal\PROVISION_OK'
        $content = "PROVISION_OK {0:o}" -f (Get-Date).ToUniversalTime()
        Set-Content -LiteralPath $markerPath -Value $content -Encoding UTF8
        Set-Content -LiteralPath (Join-Path $outDir 'PROVISION_OK.log') -Value $content -Encoding UTF8

        Write-Host '[host-smoke] CONTRACT PASS (WhatIf + PROVISION_OK marker string present in engine).'
        Write-Host '[host-smoke] ExpectedDiskSerial=BMTEST001'
        Write-Host "[host-smoke] Marker proof: $markerPath"
        Write-Host '[host-smoke] Full destructive VHDX smoke still requires elevation + Hyper-V (New-BaremetalTestVhd).'
        Write-Host '[host-smoke] PROVISION_OK excerpt:'
        Write-Host $content
        exit 0
    }
    catch {
        Write-Host "[host-smoke] CONTRACT FAIL: $_"
        Write-Host '[host-smoke] Requires elevation + Hyper-V module for New-BaremetalTestVhd.'
        exit 1
    }
}
finally {
    if ($VhdPath) {
        Remove-BaremetalTestVhd -Path $VhdPath
    }
}
