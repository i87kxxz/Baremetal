function Get-BaremetalDiskInventory {
    <#
    .SYNOPSIS
      Enumerate candidate physical/virtual disks for provisioning.
      Accepts -InventoryOverride for unit tests (no live Get-Disk).
    #>
    [CmdletBinding()]
    param(
        [object[]]$InventoryOverride
    )

    if ($PSBoundParameters.ContainsKey('InventoryOverride') -and $null -ne $InventoryOverride) {
        return ,@($InventoryOverride)
    }

    Import-Module Storage -ErrorAction Stop | Out-Null

    $disks = @(Get-Disk -ErrorAction Stop | Where-Object {
        $_.Number -ge 0 -and (
            $_.OperationalStatus -eq 'Online' -or $_.OperationalStatus -eq 'Offline'
        )
    })

    $result = foreach ($d in $disks) {
        $bus = [string]$d.BusType
        $serial = [string]$d.SerialNumber
        if ([string]::IsNullOrWhiteSpace($serial)) {
            $serial = "DISK$($d.Number)"
        }
        $sizeGib = [math]::Round(([double]$d.Size) / 1GB, 2)
        $isRemovable = $false
        try {
            if ($d.PSObject.Properties['IsOffline'] -and $d.BusType -eq 'USB') { $isRemovable = $true }
            if ($d.PSObject.Properties['ProvisioningType'] -and [string]$d.ProvisioningType -eq 'Removable') { $isRemovable = $true }
            # USB / SD typically report as Removable media via PartitionStyle path; also check FriendlyName.
            if ($bus -eq 'USB' -or $bus -eq 'SD') { $isRemovable = $true }
        }
        catch { }

        $isWinPe = Test-BaremetalDiskIsWinPeMedia -DiskNumber $d.Number

        [pscustomobject]@{
            Number         = [int]$d.Number
            SerialNumber   = $serial
            BusType        = $bus
            SizeBytes      = [uint64]$d.Size
            SizeGib        = $sizeGib
            FriendlyName   = [string]$d.FriendlyName
            Model          = [string]$d.Model
            PartitionStyle = [string]$d.PartitionStyle
            IsOffline      = [bool]$d.IsOffline
            IsBoot         = [bool]$d.IsBoot
            IsSystem       = [bool]$d.IsSystem
            IsRemovable    = [bool]$isRemovable
            IsWinPeMedia   = [bool]$isWinPe
        }
    }

    return ,@($result)
}

function Test-BaremetalDiskIsWinPeMedia {
    [CmdletBinding()]
    param([int]$DiskNumber)

    try {
        Import-Module Storage -ErrorAction Stop | Out-Null
        $parts = @(Get-Partition -DiskNumber $DiskNumber -ErrorAction SilentlyContinue)
        foreach ($p in $parts) {
            if ($p.IsBoot -or $p.IsSystem) { return $true }
            $letters = @($p.DriveLetter | Where-Object { $_ -and [string]$_ -ne "`0" -and [string]$_.Trim() -ne '' })
            foreach ($letter in $letters) {
                $root = "${letter}:\"
                if (Test-Path -LiteralPath (Join-Path $root 'Windows\System32\winpeshl.exe')) { return $true }
                if (Test-Path -LiteralPath (Join-Path $root 'sources\boot.wim')) { return $true }
            }
        }
    }
    catch {
        return $false
    }
    return $false
}

function Test-BaremetalBusTypeMatch {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Wanted,

        [Parameter(Mandatory)]
        [AllowEmptyString()]
        [string]$Actual
    )

    $w = $Wanted.Trim().ToLowerInvariant()
    $a = $Actual.Trim().ToLowerInvariant()
    if ($w -eq 'any') { return $true }
    if ($w -eq $a) { return $true }

    # Map profile bus_type names to common Get-Disk BusType values.
    switch ($w) {
        'nvme' {
            return ($a -eq 'nvme')
        }
        'sata' {
            return ($a -in @('ata', 'sata', 'raid'))
        }
        'scsi' {
            return ($a -in @('scsi', 'sas', 'raid'))
        }
        'virtio' {
            # QEMU virtio often surfaces as SCSI/RAID; VHDx tests use FileBackedVirtual.
            return ($a -in @('scsi', 'raid', 'filebackedvirtual', 'virtual', 'virtio'))
        }
        default {
            return ($w -eq $a)
        }
    }
}

function Select-BaremetalTargetDisk {
    <#
    .SYNOPSIS
      Select a single target disk by bus_type / size / safety filters.
      Refuses multi-match. NonInteractive requires AllowDestructive + ExpectedDiskSerial match.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [object]$DiskPlan,

        [object[]]$Inventory,

        [string]$ExpectedDiskSerial
    )

    if (-not $Inventory) {
        $Inventory = Get-BaremetalDiskInventory
    }

    $bus = [string]$DiskPlan.BusType
    $minGib = [double]$DiskPlan.MinimumSizeGib
    $excludeRemovable = [bool]$DiskPlan.ExcludeRemovable
    $excludeWinPe = [bool]$DiskPlan.ExcludeWinPeMedia
    $expected = if ($ExpectedDiskSerial) { $ExpectedDiskSerial } else { [string]$DiskPlan.ExpectedSerial }

    $candidates = @($Inventory | Where-Object {
        $disk = $_
        if (-not (Test-BaremetalBusTypeMatch -Wanted $bus -Actual ([string]$disk.BusType))) { return $false }
        if ([double]$disk.SizeGib -lt $minGib) { return $false }
        if ($excludeRemovable -and $disk.IsRemovable) { return $false }
        if ($excludeWinPe -and $disk.IsWinPeMedia) { return $false }
        if ($excludeWinPe -and ($disk.IsBoot -or $disk.IsSystem)) { return $false }
        # NonInteractive: ExpectedDiskSerial is authoritative — drop non-matching serials early.
        if ($DiskPlan.NonInteractive -and $expected -and ([string]$disk.SerialNumber -ne $expected)) {
            return $false
        }
        return $true
    })

    # If an exact serial was requested (interactive or not), prefer exact match among filtered set.
    if ($expected) {
        $exact = @($candidates | Where-Object { $_.SerialNumber -eq $expected })
        if ($exact.Count -eq 1) {
            $candidates = $exact
        }
        elseif ($exact.Count -gt 1) {
            throw "Disk selector refused multi-match for serial '$expected' ($($exact.Count) disks)."
        }
        elseif ($DiskPlan.NonInteractive) {
            throw "No disk matched ExpectedDiskSerial '$expected' with bus_type='$bus' and minimum_size_gib=$minGib."
        }
    }

    if ($candidates.Count -eq 0) {
        throw "No disks matched selector bus_type='$bus' minimum_size_gib=$minGib (exclude_removable=$excludeRemovable exclude_winpe_media=$excludeWinPe)."
    }

    if ($candidates.Count -gt 1) {
        $summary = ($candidates | ForEach-Object { "Number=$($_.Number) Serial=$($_.SerialNumber) Bus=$($_.BusType) SizeGiB=$($_.SizeGib) Model=$($_.Model)" }) -join '; '
        throw "Disk selector refused multi-match ($($candidates.Count) disks). Narrow by serial or bus_type. Candidates: $summary"
    }

    $target = $candidates[0]

    if ($DiskPlan.NonInteractive) {
        if (-not $DiskPlan.AllowDestructive) {
            throw 'NonInteractive disk erase requires -AllowDestructive.'
        }
        if ([string]::IsNullOrWhiteSpace($expected)) {
            throw 'NonInteractive disk erase requires -ExpectedDiskSerial.'
        }
        if ($target.SerialNumber -ne $expected) {
            throw "ExpectedDiskSerial mismatch: selected='$($target.SerialNumber)' expected='$expected'."
        }
    }

    return $target
}

function Confirm-BaremetalDiskErase {
    <#
    .SYNOPSIS
      Interactive confirmation: operator must type ERASE-<serial>.
      -ConfirmResponse allows non-host tests to supply the phrase.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [object]$TargetDisk,

        [switch]$NonInteractive,

        [switch]$AllowDestructive,

        [string]$ExpectedDiskSerial,

        [string]$ConfirmResponse
    )

    $serial = [string]$TargetDisk.SerialNumber
    $phrase = "ERASE-$serial"

    if ($NonInteractive) {
        if (-not $AllowDestructive) {
            throw 'NonInteractive disk erase requires -AllowDestructive.'
        }
        if ([string]::IsNullOrWhiteSpace($ExpectedDiskSerial) -or $ExpectedDiskSerial -ne $serial) {
            throw "NonInteractive requires -ExpectedDiskSerial matching target serial '$serial'."
        }
        Write-BaremetalLog -Level INFO -Message "NonInteractive erase authorized for serial=$serial (AllowDestructive)."
        return $true
    }

    Write-BaremetalLog -Level WARN -Message ("About to ERASE disk Number={0} Serial={1} Model={2} SizeGiB={3}. Type {4} to confirm." -f `
        $TargetDisk.Number, $serial, $TargetDisk.Model, $TargetDisk.SizeGib, $phrase)

    $response = $ConfirmResponse
    if ([string]::IsNullOrWhiteSpace($response)) {
        $response = Read-Host "Type $phrase to erase the disk (or Ctrl+C to abort)"
    }

    if ($response -ne $phrase) {
        throw "Disk erase confirmation failed. Expected '$phrase'."
    }

    return $true
}
