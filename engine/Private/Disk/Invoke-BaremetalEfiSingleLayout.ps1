function New-BaremetalEfiSingleDiskpartScript {
    <#
    .SYNOPSIS
      Build a diskpart script for efi-single (EFI FAT32 + MSR + Windows NTFS).
      Unit-testable without elevation; live apply uses Storage cmdlets instead.
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory)]
        [int]$DiskNumber,

        [ValidateRange(100, 260)]
        [int]$EfiSizeMb = 260,

        [ValidateRange(1, 128)]
        [int]$MsrSizeMb = 16,

        [string]$EfiLabel = 'EFI',
        [string]$WindowsLabel = 'Windows'
    )

    $lines = @(
        "rem baremetal efi-single layout for disk $DiskNumber"
        "select disk $DiskNumber"
        'clean'
        'convert gpt'
        "create partition efi size=$EfiSizeMb"
        "format fs=fat32 label=$EfiLabel quick"
        "create partition msr size=$MsrSizeMb"
        'create partition primary'
        "format fs=ntfs label=$WindowsLabel quick"
        'assign'
        'list partition'
    )
    return ($lines -join [Environment]::NewLine)
}

function Invoke-BaremetalEfiSingleLayout {
    <#
    .SYNOPSIS
      Apply GPT efi-single layout: EFI (FAT32 ~260MB) + MSR (16MB) + Windows (NTFS remainder).
      Returns mount paths for EFI and Windows volumes.
    #>
    [CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
    param(
        [Parameter(Mandatory)]
        [int]$DiskNumber,

        [Parameter(Mandatory)]
        [string]$DiskSerial,

        [string]$EfiMountPath,
        [string]$WindowsMountPath,

        [int]$EfiSizeMb = 260,
        [int]$MsrSizeMb = 16,

        [switch]$WhatIfPass
    )

    $whatIf = $WhatIfPreference -or $WhatIfPass
    if ($EfiSizeMb -lt 100 -or $EfiSizeMb -gt 260) {
        throw "EFI size must be between 100 and 260 MB (got $EfiSizeMb)."
    }

    # Dry-run returns the diskpart script text for offline verification (no Storage calls).
    $diskpartScript = New-BaremetalEfiSingleDiskpartScript -DiskNumber $DiskNumber -EfiSizeMb $EfiSizeMb -MsrSizeMb $MsrSizeMb

    if ($whatIf) {
        Write-BaremetalLog -Level INFO -Message "WhatIf: would clear disk $DiskNumber and apply efi-single (EFI ${EfiSizeMb}MB FAT32, MSR ${MsrSizeMb}MB, Windows NTFS remainder)."
        return [pscustomobject]@{
            DiskNumber        = $DiskNumber
            DiskSerial        = $DiskSerial
            Layout            = 'efi-single'
            EfiMountPath      = $EfiMountPath
            WindowsMountPath  = $WindowsMountPath
            EfiSizeMb         = $EfiSizeMb
            MsrSizeMb         = $MsrSizeMb
            DiskpartScript    = $diskpartScript
            WhatIf            = $true
        }
    }

    if (-not $PSCmdlet.ShouldProcess("Disk $DiskNumber ($DiskSerial)", 'Clear and apply efi-single GPT layout')) {
        throw 'Disk layout cancelled by ShouldProcess.'
    }

    Import-Module Storage -ErrorAction Stop | Out-Null

    $disk = Get-Disk -Number $DiskNumber -ErrorAction Stop
    if ($disk.IsOffline) {
        Set-Disk -Number $DiskNumber -IsOffline $false -ErrorAction Stop
    }
    if ($disk.IsReadOnly) {
        Set-Disk -Number $DiskNumber -IsReadOnly $false -ErrorAction Stop
    }

    Write-BaremetalLog -Level INFO -Message "Preparing disk $DiskNumber (serial=$DiskSerial, style=$($disk.PartitionStyle))."
    if ([string]$disk.PartitionStyle -match '(?i)^RAW$') {
        Initialize-Disk -Number $DiskNumber -PartitionStyle GPT -Confirm:$false -ErrorAction Stop
    }
    else {
        try {
            Clear-Disk -Number $DiskNumber -RemoveData -RemoveOEM -Confirm:$false -ErrorAction Stop
        }
        catch {
            Write-BaremetalLog -Level WARN -Message "Clear-Disk failed ($($_.Exception.Message)); initializing GPT."
            try {
                Initialize-Disk -Number $DiskNumber -PartitionStyle GPT -Confirm:$false -ErrorAction Stop
            }
            catch {
                # Already GPT after partial clear, or needs re-init
                Clear-Disk -Number $DiskNumber -RemoveData -Confirm:$false -ErrorAction SilentlyContinue
                Initialize-Disk -Number $DiskNumber -PartitionStyle GPT -Confirm:$false -ErrorAction Stop
            }
        }
        $disk = Get-Disk -Number $DiskNumber -ErrorAction Stop
        if ($disk.PartitionStyle -ne 'GPT') {
            Initialize-Disk -Number $DiskNumber -PartitionStyle GPT -Confirm:$false -ErrorAction Stop
        }
    }

    # EFI System Partition
    $efiPart = New-Partition -DiskNumber $DiskNumber -Size ($EfiSizeMb * 1MB) -GptType '{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}' -ErrorAction Stop
    $efiVol = Format-Volume -Partition $efiPart -FileSystem FAT32 -NewFileSystemLabel 'EFI' -Confirm:$false -ErrorAction Stop

    # Microsoft Reserved
    $null = New-Partition -DiskNumber $DiskNumber -Size ($MsrSizeMb * 1MB) -GptType '{e3c9e316-0b5c-4db8-817d-f92df00215ae}' -ErrorAction Stop

    # Windows / data partition (remainder)
    $winPart = New-Partition -DiskNumber $DiskNumber -UseMaximumSize -GptType '{ebd0a0a2-b9e5-4433-87c0-68b6b72699c7}' -ErrorAction Stop
    $winVol = Format-Volume -Partition $winPart -FileSystem NTFS -NewFileSystemLabel 'Windows' -Confirm:$false -ErrorAction Stop

    # Mount EFI
    $efiRoot = $EfiMountPath
    if ($efiRoot) {
        if (-not (Test-Path -LiteralPath $efiRoot)) {
            New-Item -ItemType Directory -Force -Path $efiRoot | Out-Null
        }
        # Prefer path mount (no drive letter required).
        Remove-PartitionAccessPath -DiskNumber $DiskNumber -PartitionNumber $efiPart.PartitionNumber -AccessPath $efiRoot -ErrorAction SilentlyContinue
        Add-PartitionAccessPath -DiskNumber $DiskNumber -PartitionNumber $efiPart.PartitionNumber -AccessPath $efiRoot -ErrorAction Stop
    }
    else {
        $efiPart | Add-PartitionAccessPath -AssignDriveLetter -ErrorAction SilentlyContinue | Out-Null
        $efiPart = Get-Partition -DiskNumber $DiskNumber -PartitionNumber $efiPart.PartitionNumber
        if ($efiPart.DriveLetter -and [string]$efiPart.DriveLetter -ne "`0") {
            $efiRoot = "$($efiPart.DriveLetter):\"
        }
        else {
            throw 'Failed to assign a mount path for the EFI partition.'
        }
    }

    # Mount Windows
    $winRoot = $WindowsMountPath
    if ($winRoot) {
        if (-not (Test-Path -LiteralPath $winRoot)) {
            New-Item -ItemType Directory -Force -Path $winRoot | Out-Null
        }
        Remove-PartitionAccessPath -DiskNumber $DiskNumber -PartitionNumber $winPart.PartitionNumber -AccessPath $winRoot -ErrorAction SilentlyContinue
        Add-PartitionAccessPath -DiskNumber $DiskNumber -PartitionNumber $winPart.PartitionNumber -AccessPath $winRoot -ErrorAction Stop
    }
    else {
        $winPart | Add-PartitionAccessPath -AssignDriveLetter -ErrorAction SilentlyContinue | Out-Null
        $winPart = Get-Partition -DiskNumber $DiskNumber -PartitionNumber $winPart.PartitionNumber
        if ($winPart.DriveLetter -and [string]$winPart.DriveLetter -ne "`0") {
            $winRoot = "$($winPart.DriveLetter):\"
        }
        else {
            throw 'Failed to assign a mount path for the Windows partition.'
        }
    }

    # Ensure EFI\Baremetal and EFI\Microsoft exist as scaffolding
    $efiBaremetal = Join-Path $efiRoot 'EFI\Baremetal'
    New-Item -ItemType Directory -Force -Path $efiBaremetal | Out-Null

    Write-BaremetalLog -Level INFO -Message "efi-single applied on disk $DiskNumber. EFI=$efiRoot Windows=$winRoot"

    return [pscustomobject]@{
        DiskNumber       = $DiskNumber
        DiskSerial       = $DiskSerial
        Layout           = 'efi-single'
        EfiMountPath     = $efiRoot
        WindowsMountPath = $winRoot
        EfiSizeMb        = $EfiSizeMb
        MsrSizeMb        = $MsrSizeMb
        EfiPartitionNumber = [int]$efiPart.PartitionNumber
        WindowsPartitionNumber = [int]$winPart.PartitionNumber
        DiskpartScript   = $diskpartScript
        WhatIf           = $false
    }
}

function New-BaremetalTestVhd {
    <#
    .SYNOPSIS
      Create and attach a test VHDx for integration tests. Requires elevation + Hyper-V/Storage.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Path,

        [uint64]$SizeBytes = 8GB,

        [string]$SerialNumber = 'BMTEST001'
    )

    Import-Module Hyper-V -ErrorAction Stop | Out-Null
    Import-Module Storage -ErrorAction Stop | Out-Null

    $dir = Split-Path -Parent $Path
    if ($dir -and -not (Test-Path -LiteralPath $dir)) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }
    if (Test-Path -LiteralPath $Path) {
        Dismount-VHD -Path $Path -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    }

    $null = New-VHD -Path $Path -SizeBytes $SizeBytes -Dynamic -ErrorAction Stop
    $null = Mount-VHD -Path $Path -Passthru -ErrorAction Stop
    Start-Sleep -Milliseconds 500

    $disk = Get-Disk | Where-Object { $_.Location -like "*$([IO.Path]::GetFileName($Path))*" -or $_.FriendlyName -like '*Virtual*' } |
        Sort-Object Number -Descending |
        Select-Object -First 1

    # More reliable: match by path via Get-VHD / Get-DiskNumber
    try {
        $vhd = Get-VHD -Path $Path -ErrorAction Stop
        if ($null -ne $vhd.DiskNumber) {
            $disk = Get-Disk -Number $vhd.DiskNumber -ErrorAction Stop
        }
    }
    catch { }

    if (-not $disk) {
        throw "Failed to locate mounted VHD disk for $Path"
    }

    if ($disk.IsOffline) {
        Set-Disk -Number $disk.Number -IsOffline $false
    }
    if ($disk.IsReadOnly) {
        Set-Disk -Number $disk.Number -IsReadOnly $false
    }

    # SerialNumber on VHDs is often empty; tests pass ExpectedDiskSerial and inventory override as needed.
    return [pscustomobject]@{
        Path         = $Path
        DiskNumber   = [int]$disk.Number
        SerialNumber = if ($disk.SerialNumber) { [string]$disk.SerialNumber } else { $SerialNumber }
        BusType      = [string]$disk.BusType
        SizeBytes    = [uint64]$disk.Size
        SizeGib      = [math]::Round(([double]$disk.Size) / 1GB, 2)
        FriendlyName = [string]$disk.FriendlyName
        Model        = [string]$disk.Model
        IsOffline    = [bool]$disk.IsOffline
        IsBoot       = $false
        IsSystem     = $false
        IsRemovable  = $false
        IsWinPeMedia = $false
        PartitionStyle = [string]$disk.PartitionStyle
    }
}

function Remove-BaremetalTestVhd {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Path
    )

    try {
        Import-Module Hyper-V -ErrorAction SilentlyContinue | Out-Null
        if (Test-Path -LiteralPath $Path) {
            Dismount-VHD -Path $Path -ErrorAction SilentlyContinue
            Start-Sleep -Milliseconds 300
            Remove-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
        }
    }
    catch {
        Write-BaremetalLog -Level WARN -Message "Failed to remove test VHD '$Path': $_"
    }
}

