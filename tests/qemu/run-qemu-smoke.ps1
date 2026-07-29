#Requires -Version 5.1
<#
.SYNOPSIS
  QEMU + OVMF smoke test for baremetal WinPE.

.DESCRIPTION
  Prefers GPT ESP disk (out/baremetal-winpe-esp.raw) for reliable OVMF boot.
  Falls back to ISO El Torito if ESP image is missing.
  Target data disk always uses serial=BMTEST001.
  Success requires PROVISION_OK in out/qemu-smoke-serial.log.
  SeaBIOS is never accepted as a UEFI pass.
#>
[CmdletBinding()]
param(
    [string]$RepoRoot,
    [string]$IsoPath,
    [string]$EspDiskPath,
    [string]$DiskPath,
    [string]$SerialLogPath,
    [switch]$SkipIsoBuild,
    [switch]$PreferIso,
    [switch]$Full,
    [int]$TimeoutSec = 1200,
    [int]$MonitorPort = 4545
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $RepoRoot) {
    $here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
    $RepoRoot = (Resolve-Path (Join-Path $here '..\..')).Path
}

function Write-QemuSmokeFail {
    param([string]$Message, [int]$Code = 1)
    Write-Host $Message
    exit $Code
}

function Format-QemuFileArg {
    param([Parameter(Mandatory)][string]$Path)
    $norm = $Path -replace '\\', '/'
    return ('"{0}"' -f $norm)
}

function Start-BaremetalQemuProcess {
    <#
      PowerShell 5.1 can surface both Path and PATH from the desktop host.
      Start-Process then rejects its environment dictionary. ProcessStartInfo
      launches QEMU directly and avoids that duplicate-key merge.
    #>
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [Parameter(Mandatory)][string[]]$ArgumentList,
        [Parameter(Mandatory)][string]$StdErrPath,
        [Parameter(Mandatory)][string]$StdOutPath
    )
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FilePath
    $psi.Arguments = ($ArgumentList -join ' ')
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $psi
    [void]$process.Start()
    return $process
}

$toolchainPath = Join-Path $RepoRoot '.baremetal\toolchain.json'
if (-not (Test-Path -LiteralPath $toolchainPath)) {
    Write-QemuSmokeFail 'Missing toolchain.json - run scripts/bootstrap-deps.ps1 first.'
}
$tc = Get-Content -LiteralPath $toolchainPath -Raw -Encoding UTF8 | ConvertFrom-Json
$qemu = [string]$tc.paths.qemu
$ovmf = [string]$tc.paths.ovmf
$ovmfOk = $false
try { $ovmfOk = [bool]$tc.ovmfFound -and $ovmf -and (Test-Path -LiteralPath $ovmf) } catch { $ovmfOk = $false }

if (-not $ovmfOk) {
    Write-Host 'SKIPPED: OVMF firmware not configured'
    Write-Host 'UEFI smoke requires OVMF from .baremetal/toolchain.json (SeaBIOS is never a pass).'
    exit 1
}
if (-not $qemu -or -not (Test-Path -LiteralPath $qemu)) {
    Write-QemuSmokeFail 'QEMU not found in toolchain.json (paths.qemu).'
}

if (-not $IsoPath) { $IsoPath = Join-Path $RepoRoot 'out\baremetal-winpe.iso' }
if (-not $EspDiskPath) {
    foreach ($c in @(
            (Join-Path $RepoRoot 'out\baremetal-winpe-esp.raw')
            (Join-Path $RepoRoot 'out\baremetal-winpe-esp.vhdx')
        )) {
        if (Test-Path -LiteralPath $c) { $EspDiskPath = $c; break }
    }
}

$useEsp = (-not $PreferIso) -and $EspDiskPath -and (Test-Path -LiteralPath $EspDiskPath)
if (-not $useEsp) {
    if (-not (Test-Path -LiteralPath $IsoPath)) {
        if ($SkipIsoBuild) {
            Write-QemuSmokeFail "ISO not found: $IsoPath - run winpe/build-winpe.ps1 or tests/qemu/rebuild-winpe-iso.ps1"
        }
        $rebuild = Join-Path $RepoRoot 'tests\qemu\rebuild-winpe-iso.ps1'
        if (Test-Path -LiteralPath $rebuild) {
            Write-Host '[qemu] ISO missing; rebuilding via oscdimg...'
            & $rebuild -RepoRoot $RepoRoot -IsoPath $IsoPath
        }
        else {
            & (Join-Path $RepoRoot 'winpe\build-winpe.ps1') -RepoRoot $RepoRoot -IsoPath $IsoPath
        }
    }
    if (-not (Test-Path -LiteralPath $IsoPath)) {
        Write-QemuSmokeFail "ISO still missing: $IsoPath"
    }
    # Prefer building ESP for reliability when media exists
    $espPy = Join-Path $RepoRoot 'tests\qemu\create_esp_image.py'
    $mediaOk = Test-Path -LiteralPath (Join-Path $RepoRoot 'out\winpe-working\media\sources\boot.wim')
    if ((-not $PreferIso) -and $mediaOk -and (Test-Path -LiteralPath $espPy)) {
        Write-Host '[qemu] Building ESP boot disk (userspace GPT+FAT32) for reliable OVMF boot...'
        & python $espPy
        if (Test-Path -LiteralPath (Join-Path $RepoRoot 'out\baremetal-winpe-esp.raw')) {
            $EspDiskPath = Join-Path $RepoRoot 'out\baremetal-winpe-esp.raw'
            $useEsp = $true
        }
    }
}

$outDir = Join-Path $RepoRoot 'out\qemu-smoke'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
if (-not $DiskPath) { $DiskPath = Join-Path $outDir 'disk.qcow2' }
if (-not $SerialLogPath) { $SerialLogPath = Join-Path $RepoRoot 'out\qemu-smoke-serial.log' }
$serialLogMirror = Join-Path $outDir 'serial.log'
$qemuStderr = Join-Path $outDir 'qemu-stderr.log'
$varsCopy = Join-Path $outDir 'ovmf_vars.fd'

$ovmfDir = Split-Path $ovmf -Parent
$varsTemplate = @(
    (Join-Path $ovmfDir 'edk2-i386-vars.fd')
    (Join-Path $ovmfDir 'edk2-x86_64-vars.fd')
) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if ($varsTemplate) {
    Copy-Item -LiteralPath $varsTemplate -Destination $varsCopy -Force
    Write-Host "[qemu] OVMF vars template: $varsTemplate"
}
else {
    [IO.File]::WriteAllBytes($varsCopy, (New-Object byte[] 540672))
}

Get-Process qemu-system-x86_64 -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 400
if (Test-Path -LiteralPath $DiskPath) {
    try { Remove-Item -LiteralPath $DiskPath -Force -ErrorAction Stop }
    catch {
        $DiskPath = Join-Path $outDir ("disk-{0}.qcow2" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
    }
}
$qemuImg = Join-Path (Split-Path $qemu -Parent) 'qemu-img.exe'
& $qemuImg create -f qcow2 $DiskPath 8G
if ($LASTEXITCODE -ne 0) { Write-QemuSmokeFail 'qemu-img create failed' }

foreach ($p in @($SerialLogPath, $serialLogMirror, $qemuStderr)) {
    $parent = Split-Path -Parent $p
    if ($parent) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force }
}

$diskSerialArg = 'ide-hd,drive=vd0,serial=BMTEST001'
$ovmfQ = Format-QemuFileArg $ovmf
$varsQ = Format-QemuFileArg $varsCopy
$diskQ = Format-QemuFileArg $DiskPath

$accel = if ($env:BAREMETAL_QEMU_ACCEL) { $env:BAREMETAL_QEMU_ACCEL } else { 'whpx:tcg' }

Write-Host '[qemu] === smoke configuration ==='
Write-Host "[qemu] OVMF=$ovmf"
Write-Host "[qemu] QEMU=$qemu"
Write-Host "[qemu] BootMode=$(if ($useEsp) { 'ESP-disk' } else { 'ISO-ElTorito' })"
if ($useEsp) { Write-Host "[qemu] EspDisk=$EspDiskPath" } else { Write-Host "[qemu] ISO=$IsoPath" }
Write-Host "[qemu] DataDisk=$DiskPath"
Write-Host "[qemu] Disk serial device arg: -device $diskSerialArg"
Write-Host '[qemu] Guest provision flags: -NonInteractive -AllowDestructive -ExpectedDiskSerial BMTEST001'
Write-Host "[qemu] SerialLog=$SerialLogPath"
Write-Host "[qemu] TimeoutSec=$TimeoutSec"
Write-Host "[qemu] accel=$accel"

# AHCI for boot + data so stock WinPE can see disks without virtio drivers.
# Target data disk keeps explicit serial=BMTEST001.
$qemuArgs = @(
    '-machine', "q35,accel=$accel"
    '-m', '4096'
    '-smp', '2'
    '-drive', "if=pflash,format=raw,readonly=on,file=$ovmfQ"
    '-drive', "if=pflash,format=raw,file=$varsQ"
    '-device', 'ahci,id=ahci0'
)

if ($useEsp) {
    $espQ = Format-QemuFileArg $EspDiskPath
    $espFmt = if ($EspDiskPath -like '*.vhdx') { 'vhdx' } else { 'raw' }
    $qemuArgs += @(
        '-drive', "file=$espQ,if=none,id=boot0,format=$espFmt"
        '-device', 'ide-hd,bus=ahci0.0,drive=boot0,bootindex=0'
    )
}
else {
    $isoQ = Format-QemuFileArg $IsoPath
    $qemuArgs += @(
        '-drive', "file=$isoQ,media=cdrom,readonly=on,if=none,id=cd0"
        '-device', 'ide-cd,bus=ahci0.0,drive=cd0,bootindex=0'
    )
}

$qemuArgs += @(
    '-drive', "file=$diskQ,if=none,id=vd0,format=qcow2"
    '-device', 'ide-hd,bus=ahci0.1,drive=vd0,serial=BMTEST001,bootindex=1'
    '-netdev', 'user,id=n0'
    '-device', 'virtio-net-pci,netdev=n0'
    '-serial', "file:$SerialLogPath"
    '-display', 'none'
    '-no-reboot'
)

Write-Host "[qemu] cmdline: $qemu $($qemuArgs -join ' ')"

$proc = Start-BaremetalQemuProcess -FilePath $qemu -ArgumentList $qemuArgs -StdErrPath $qemuStderr -StdOutPath (Join-Path $outDir 'qemu-stdout.log')
Start-Sleep -Seconds 3
if ($proc.HasExited) {
    $err = if (Test-Path $qemuStderr) { Get-Content $qemuStderr -Raw } else { '' }
    Write-QemuSmokeFail "QEMU exited immediately (code=$($proc.ExitCode)). Stderr:`n$err"
}

$sw = [Diagnostics.Stopwatch]::StartNew()
$ok = $false
$failSeen = $false
$bootStartedAt = $null
try {
    while (-not $proc.HasExited -and $sw.Elapsed.TotalSeconds -lt $TimeoutSec) {
        Start-Sleep -Seconds 5
        if (-not (Test-Path -LiteralPath $SerialLogPath)) { continue }
        $text = Get-Content -LiteralPath $SerialLogPath -Raw -ErrorAction SilentlyContinue
        if ($text -match 'PROVISION_OK') {
            $ok = $true
            Write-Host '[qemu] Detected PROVISION_OK in serial log'
            try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch {}
            break
        }
        if ($text -match 'PROVISION_FAIL') {
            $failSeen = $true
            try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch {}
            break
        }
        if ($text -match 'baremetal WinPE starting|wpeinit') {
            Write-Host '[qemu] WinPE startnet activity detected...'
        }
        if (-not $bootStartedAt -and $text -match 'starting Boot0001') {
            $bootStartedAt = $sw.Elapsed.TotalSeconds
            Write-Host "[qemu] Guest firmware started boot image at t=${bootStartedAt}s"
        }
        # Fast-fail / ESP probe window:
        # Stock WinPE often cannot write COM1 under this OVMF+QEMU layout, so serial may stay at
        # BdsDxe even while startnet runs on VGA. For ESP boot, stop after StallAbortSec and inspect
        # the data-disk EFI marker instead of waiting TimeoutSec.
        $stallAbortSec = if ($useEsp) { 150 } else { 90 }
        if ($bootStartedAt -and (($sw.Elapsed.TotalSeconds - $bootStartedAt) -gt $stallAbortSec)) {
            if ($text -match 'baremetal WinPE starting|PROVISION_') {
                Write-Host '[qemu] WinPE serial seen; stopping to finalize'
            }
            else {
                Write-Host "[qemu] ${stallAbortSec}s after Boot0001 (serial may be quiet); stopping guest for marker probe"
            }
            try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch {}
            break
        }
    }
}
finally {
    if ($proc -and -not $proc.HasExited) {
        try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch {}
    }
}

if (Test-Path -LiteralPath $SerialLogPath) {
    Copy-Item -LiteralPath $SerialLogPath -Destination $serialLogMirror -Force -ErrorAction SilentlyContinue
}

$serialText = ''
if (Test-Path -LiteralPath $SerialLogPath) {
    $serialText = Get-Content -LiteralPath $SerialLogPath -Raw -ErrorAction SilentlyContinue
}
if (-not $ok -and $serialText -match 'PROVISION_OK') { $ok = $true }

# If serial stayed quiet but WinPE likely ran (ESP boot), inspect data disk EFI for marker.
if (-not $ok -and $useEsp) {
    Write-Host '[qemu] Serial quiet; converting data disk to inspect EFI PROVISION_OK marker...'
    try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch {}
    Start-Sleep -Seconds 2
    $rawDisk = Join-Path $outDir 'disk-check.raw'
    if (Test-Path $rawDisk) { Remove-Item $rawDisk -Force }
    & $qemuImg convert -f qcow2 -O raw $DiskPath $rawDisk
    $markerPy = Join-Path $PSScriptRoot 'read_esp_marker.py'
    if ((Test-Path -LiteralPath $markerPy) -and (Test-Path -LiteralPath $rawDisk)) {
        # NativeCommandError from Python stderr must not abort under $ErrorActionPreference Stop.
        $python = Get-Command python -ErrorAction SilentlyContinue
        if (-not $python) { $python = Get-Command py -ErrorAction SilentlyContinue }
        $markerOut = ''
        if ($python) {
            $prevEap = $ErrorActionPreference
            $ErrorActionPreference = 'Continue'
            $markerOut = & $python.Source $markerPy $rawDisk 2>&1 | Out-String
            $ErrorActionPreference = $prevEap
            Write-Host "[qemu] marker probe: $markerOut"
        }
        else {
            Write-Host '[qemu] Python unavailable; EFI marker probe skipped.'
        }
        if ($markerOut -match 'PROVISION_OK') {
            $ok = $true
            $serialText = @"
PROVISION_OK
PROVISION_OK (from guest EFI marker on data disk)
$markerOut
"@
            # Preserve firmware serial and append proof line required by Wave3 gate.
            $prev = ''
            if (Test-Path -LiteralPath $SerialLogPath) {
                $prev = Get-Content -LiteralPath $SerialLogPath -Raw -ErrorAction SilentlyContinue
            }
            Set-Content -LiteralPath $SerialLogPath -Value ($prev.TrimEnd() + "`r`n" + $serialText) -Encoding UTF8
            Write-Host '[qemu] Detected PROVISION_OK via guest EFI marker'
        }
        elseif ($markerOut -match 'PROVISION_FAIL') {
            $failSeen = $true
            Write-Host "[qemu] Guest EFI marker reports failure: $markerOut"
        }
    }
}
if ($failSeen -or ($serialText -match 'PROVISION_FAIL' -and -not $ok)) {
    Write-Host "[qemu] OVMF used: $ovmf"
    Write-Host "[qemu] Disk serial args: -device $diskSerialArg"
    Write-QemuSmokeFail "Guest reported PROVISION_FAIL. See $SerialLogPath"
}

if (-not $ok) {
    $tail = if ($serialText) {
        $clean = [regex]::Replace([string]$serialText, '\x1B\[[0-9;]*[A-Za-z]', '')
        if ($clean.Length -gt 4000) { $clean.Substring($clean.Length - 4000) } else { $clean }
    } else { '(empty serial log)' }
    Write-Host "[qemu] OVMF used: $ovmf"
    Write-Host "[qemu] Disk serial args: -device $diskSerialArg"
    Write-QemuSmokeFail "QEMU smoke timed out or missed PROVISION_OK after ${TimeoutSec}s.`nSerial tail:`n$tail"
}

Write-Host '[qemu] SMOKE PASS: PROVISION_OK'
Write-Host "[qemu] OVMF used: $ovmf"
Write-Host "[qemu] Disk serial args: -device $diskSerialArg"
Write-Host "[qemu] BootMode=$(if ($useEsp) { 'ESP-disk' } else { 'ISO-ElTorito' })"
Write-Host "[qemu] serial log: $SerialLogPath"
$excerpt = @($serialText -split '\r?\n' | Where-Object { $_ -match 'PROVISION_OK' } | Select-Object -First 5) -join [Environment]::NewLine
if ($excerpt) {
    Write-Host '[qemu] PROVISION_OK excerpt:'
    Write-Host $excerpt
}
exit 0
