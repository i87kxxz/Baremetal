#Requires -Version 5.1
<#
.SYNOPSIS
  Build a GPT FAT32 WinPE boot disk (VHDX) for reliable OVMF smoke.

.DESCRIPTION
  Copies out/winpe-working/media (or -MediaRoot) onto a GPT EFI System Partition
  in out/baremetal-winpe-esp.vhdx. Prefer this over El Torito ISO boot under QEMU+OVMF
  when DVD StartImage times out.

  Requires Administrator (self-elevates unless -SkipElevate).
#>
[CmdletBinding()]
param(
    [string]$RepoRoot,
    [string]$MediaRoot,
    [string]$OutputVhdx,
    [uint64]$SizeMb = 2048,
    [switch]$SkipElevate
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $RepoRoot) {
    $here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
    $RepoRoot = (Resolve-Path (Join-Path $here '..\..')).Path
}

function Test-IsAdmin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    $p = [Security.Principal.WindowsPrincipal]::new($id)
    return $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if (-not $SkipElevate -and -not (Test-IsAdmin)) {
    Write-Host '[esp] Not elevated; re-launching with Administrator privileges...'
    $argList = @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass',
        '-File', $PSCommandPath,
        '-RepoRoot', $RepoRoot,
        '-SkipElevate'
    )
    if ($MediaRoot) { $argList += @('-MediaRoot', $MediaRoot) }
    if ($OutputVhdx) { $argList += @('-OutputVhdx', $OutputVhdx) }
    $argList += @('-SizeMb', "$SizeMb")
    $p = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -Verb RunAs -ArgumentList $argList -Wait -PassThru
    if ($null -eq $p) { throw 'Elevation cancelled.' }
    exit $p.ExitCode
}

if (-not (Test-IsAdmin)) {
    throw 'Administrator elevation required to create/attach VHDX and format ESP.'
}

if (-not $MediaRoot) {
    foreach ($c in @(
            (Join-Path $RepoRoot 'out\winpe-working\media')
            (Join-Path $RepoRoot 'out\winpe-work\media')
        )) {
        if ((Test-Path -LiteralPath (Join-Path $c 'EFI\Boot\bootx64.efi')) -and
            (Test-Path -LiteralPath (Join-Path $c 'sources\boot.wim'))) {
            $MediaRoot = $c
            break
        }
    }
}
if (-not $MediaRoot -or -not (Test-Path -LiteralPath $MediaRoot)) {
    throw "WinPE media not found. Run winpe/build-winpe.ps1 first (expected out/winpe-working/media)."
}
if (-not $OutputVhdx) {
    $OutputVhdx = Join-Path $RepoRoot 'out\baremetal-winpe-esp.vhdx'
}

$outDir = Split-Path -Parent $OutputVhdx
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

Write-Host "[esp] MediaRoot=$MediaRoot"
Write-Host "[esp] OutputVhdx=$OutputVhdx SizeMb=$SizeMb"

# Detach if already attached
$detach = @"
select vdisk file="$OutputVhdx"
detach vdisk
exit
"@
$detachPath = Join-Path $outDir 'esp-detach.txt'
Set-Content -LiteralPath $detachPath -Value $detach -Encoding ASCII
cmd /c "diskpart /s `"$detachPath`"" | Out-Null

if (Test-Path -LiteralPath $OutputVhdx) {
    Remove-Item -LiteralPath $OutputVhdx -Force
}

# Create expandable VHDX, GPT, large EFI partition (holds boot.wim), FAT32
$create = @"
create vdisk file="$OutputVhdx" maximum=$SizeMb type=expandable
select vdisk file="$OutputVhdx"
attach vdisk
convert gpt
create partition efi size=$SizeMb
format fs=fat32 quick label="WinPE"
assign
list volume
exit
"@
# Note: create partition efi size cannot equal entire disk (GPT overhead). Use SizeMb-32.
$efiSize = [Math]::Max(512, ($SizeMb - 64))
$create = @"
create vdisk file="$OutputVhdx" maximum=$SizeMb type=expandable
select vdisk file="$OutputVhdx"
attach vdisk
convert gpt
create partition efi size=$efiSize
format fs=fat32 quick label="WinPE"
assign
list volume
exit
"@
$createPath = Join-Path $outDir 'esp-create.txt'
Set-Content -LiteralPath $createPath -Value $create -Encoding ASCII
Write-Host '[esp] diskpart create/attach/format...'
$dpOut = cmd /c "diskpart /s `"$createPath`"" 2>&1 | Out-String
Write-Host $dpOut
if ($dpOut -match '(?i)error|failed|denied') {
    throw "diskpart failed creating ESP VHDX.`n$dpOut"
}

# Find the newly assigned WinPE volume letter
$vol = Get-Volume -FileSystemLabel 'WinPE' -ErrorAction SilentlyContinue |
    Where-Object { $_.DriveLetter } |
    Select-Object -First 1
if (-not $vol) {
    # Fallback: parse diskpart assign from Get-Partition on the vdisk
    throw 'Could not find mounted WinPE volume with label WinPE after diskpart.'
}
$letter = [string]$vol.DriveLetter
$destRoot = "${letter}:\"
Write-Host "[esp] Copying media -> $destRoot"

# robocopy is reliable for large boot.wim
$rc = Start-Process -FilePath 'robocopy.exe' -ArgumentList @(
    $MediaRoot, $destRoot, '/E', '/R:1', '/W:1', '/NFL', '/NDL', '/NJH', '/NJS'
) -Wait -PassThru -NoNewWindow
# robocopy exit 0-7 = success
if ($rc.ExitCode -gt 7) {
    throw "robocopy failed with exit $($rc.ExitCode)"
}

foreach ($must in @('EFI\Boot\bootx64.efi', 'sources\boot.wim', 'Baremetal\run-baremetal.ps1')) {
    $p = Join-Path $destRoot $must
    if (-not (Test-Path -LiteralPath $p)) {
        throw "Missing required file on ESP after copy: $p"
    }
}

Write-Host '[esp] Detaching VHDX...'
cmd /c "diskpart /s `"$detachPath`"" | Out-Null

$item = Get-Item -LiteralPath $OutputVhdx
Write-Host "[esp] OK: $($item.FullName) ($([Math]::Round($item.Length/1MB,1)) MiB on disk)"
Write-Host '[esp] Smoke should boot this VHDX under OVMF (bootindex=0) with BMTEST001 data disk (bootindex=1).'
exit 0
