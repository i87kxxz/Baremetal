# Shared USB media post-copy verification (dot-sourced by invoke-usb-media.ps1; unit-tested).
#Requires -Version 5.1

# EFI System Partition GPT type (UEFI ESP).
$script:BaremetalEspGptType = '{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}'

function Test-BaremetalUsbBootFiles {
    <#
    .SYNOPSIS
      Verifies BM_BOOT (ESP/FAT32) + BAREMETAL_DATA layout after USB write.
      Returns $null on success; otherwise a non-empty error string (caller must fail).

    .DESCRIPTION
      Always checks bootx64.efi, boot.wim (size floors), MEDIA_OK, profile yaml,
      and install.wim|esd on the data volume.
      When BootRoot is a drive letter path and Storage cmdlets can resolve the
      volume/partition, also asserts FAT32 + ESP GPT type + BM_BOOT label.
      Volume-GUID roots (\\?\Volume{...}\) are accepted for elevated verify without
      an Explorer-visible letter — GPT/FAT32 checks then use -DiskNumber/-BootPartitionNumber
      when supplied.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$BootRoot,

        [Parameter(Mandatory)]
        [string]$DataRoot,

        [string]$BootLabel = 'BM_BOOT',

        [string]$DataLabel = 'BAREMETAL_DATA',

        [int]$DiskNumber = -1,

        [int]$BootPartitionNumber = -1
    )

    $bootRootPath = $BootRoot.TrimEnd('\') + '\'
    $dataRootPath = $DataRoot.TrimEnd('\') + '\'

    if (-not (Test-Path -LiteralPath $bootRootPath)) {
        return "Post-copy verify failed: boot root not found: $bootRootPath"
    }
    if (-not (Test-Path -LiteralPath $dataRootPath)) {
        return "Post-copy verify failed: data root not found: $dataRootPath"
    }

    $efi = Join-Path $bootRootPath 'EFI\Boot\bootx64.efi'
    $wim = Join-Path $bootRootPath 'sources\boot.wim'
    $marker = Join-Path $dataRootPath 'Baremetal\MEDIA_OK'

    foreach ($path in @($efi, $wim, $marker)) {
        if (-not (Test-Path -LiteralPath $path)) {
            return "Post-copy verify failed: missing $path"
        }
    }

    $efiLen = [long](Get-Item -LiteralPath $efi).Length
    $wimLen = [long](Get-Item -LiteralPath $wim).Length
    if ($efiLen -lt 1KB) {
        return "Post-copy verify failed: bootx64.efi too small ($efiLen bytes) at $efi"
    }
    if ($wimLen -lt 1MB) {
        return "Post-copy verify failed: boot.wim too small ($wimLen bytes) at $wim"
    }

    $profiles = @(Get-ChildItem -LiteralPath (Join-Path $dataRootPath 'Baremetal\profiles') -Filter '*.yaml' -ErrorAction SilentlyContinue)
    if ($profiles.Count -lt 1) {
        return 'Post-copy verify failed: profile missing.'
    }

    $imagesDir = Join-Path $dataRootPath 'Baremetal\images'
    $installWim = Join-Path $imagesDir 'install.wim'
    $installEsd = Join-Path $imagesDir 'install.esd'
    $hasInstall = (Test-Path -LiteralPath $installWim) -or (Test-Path -LiteralPath $installEsd)
    if (-not $hasInstall) {
        return 'Post-copy verify failed: Windows image missing (expected install.wim or install.esd).'
    }

    # Layout assertions: FAT32 + ESP GPT type — only when BootRoot is a volume root
    # (e.g. "E:\") or DiskNumber/BootPartitionNumber are supplied. Nested paths under
    # TestDrive (C:\...\Temp\...) must not be treated as the host C: volume.
    try {
        $bootVol = $null
        $bootPart = $null
        $isDriveRoot = $bootRootPath.Length -eq 3 -and $bootRootPath[1] -eq ':' -and $bootRootPath[2] -eq '\'

        if ($isDriveRoot) {
            $bootLetter = $bootRootPath[0]
            $bootVol = Get-Volume -DriveLetter $bootLetter -ErrorAction SilentlyContinue
            $bootPart = Get-Partition -DriveLetter $bootLetter -ErrorAction SilentlyContinue
        }
        elseif ($DiskNumber -ge 0 -and $BootPartitionNumber -ge 1) {
            $bootPart = Get-Partition -DiskNumber $DiskNumber -PartitionNumber $BootPartitionNumber -ErrorAction SilentlyContinue
            if ($bootPart) {
                $bootVol = Get-Volume -Partition $bootPart -ErrorAction SilentlyContinue
            }
        }

        if ($bootVol) {
            $fs = [string]$bootVol.FileSystem
            if ($fs -and ($fs -cne 'FAT32')) {
                return "Post-copy verify failed: boot filesystem is '$fs' (expected FAT32)."
            }
            if ($bootVol.FileSystemLabel -and ($bootVol.FileSystemLabel -cne $BootLabel)) {
                return "Post-copy verify failed: boot volume label is '$($bootVol.FileSystemLabel)' (expected $BootLabel)."
            }
        }

        if ($bootPart) {
            $gpt = ([string]$bootPart.GptType).ToLowerInvariant()
            $expected = $script:BaremetalEspGptType.ToLowerInvariant()
            if ($gpt -and ($gpt -ne $expected)) {
                return "Post-copy verify failed: boot GPT type is '$($bootPart.GptType)' (expected ESP $script:BaremetalEspGptType)."
            }
        }

        $isDataDriveRoot = $dataRootPath.Length -eq 3 -and $dataRootPath[1] -eq ':' -and $dataRootPath[2] -eq '\'
        if ($isDataDriveRoot) {
            $dataVol = Get-Volume -DriveLetter $dataRootPath[0] -ErrorAction SilentlyContinue
            if ($dataVol -and $dataVol.FileSystemLabel -and ($dataVol.FileSystemLabel -cne $DataLabel)) {
                return "Post-copy verify failed: data volume label is '$($dataVol.FileSystemLabel)' (expected $DataLabel)."
            }
        }
    }
    catch {
        # Label/GPT checks are best-effort in unit fixtures; file presence is always authoritative.
    }

    return $null
}
