function Invoke-BaremetalDiskStage {
    <#
    .SYNOPSIS
      Select target disk and apply efi-single GPT layout. Supports -WhatIf.
    #>
    [CmdletBinding(SupportsShouldProcess = $true)]
    param(
        [Parameter(Mandatory)]
        [object]$Plan,

        [switch]$WhatIfPass,

        [string]$SessionRoot,
        [string]$PersistentRoot,
        [string]$ExternalRoot,

        [object[]]$InventoryOverride,

        [string]$ConfirmResponse,

        [string]$EfiMountPath,
        [string]$WindowsMountPath
    )

    $whatIf = $WhatIfPreference -or $WhatIfPass

    try {
        $invParams = @{}
        if ($PSBoundParameters.ContainsKey('InventoryOverride')) {
            $invParams['InventoryOverride'] = $InventoryOverride
        }
        $inventory = @()
        try {
            $inventory = Get-BaremetalDiskInventory @invParams
        }
        catch {
            if (-not $whatIf) { throw }
            Write-BaremetalLog -Level INFO -Message "WhatIf: disk inventory unavailable ($($_.Exception.Message))."
            $inventory = @()
        }

        if ($whatIf) {
            $target = $null
            try {
                $target = Select-BaremetalTargetDisk -DiskPlan $Plan.Disk -Inventory $inventory -ExpectedDiskSerial $Plan.TargetDiskSerial
            }
            catch {
                # WhatIf must not fail the dry-run when no live disk matches (CI / developer host).
                Write-BaremetalLog -Level INFO -Message "WhatIf: no live disk match ($($_.Exception.Message)); using plan serial placeholder."
                $target = [pscustomobject]@{
                    Number       = -1
                    SerialNumber = $Plan.TargetDiskSerial
                    BusType      = $Plan.Disk.BusType
                    SizeGib      = $Plan.Disk.MinimumSizeGib
                    Model        = 'WhatIf-Placeholder'
                }
            }
            return (New-BaremetalStageResult -Stage 'DISK' -Status 'WhatIf' -Message 'Would select target disk and apply efi-single layout.' -Details @{
                Serial           = $target.SerialNumber
                DiskNumber       = $target.Number
                Layout           = $Plan.Disk.Layout
                BusType          = $target.BusType
                SizeGib          = $target.SizeGib
                Model            = $target.Model
                Operations       = @($Plan.Disk.Operations)
                EfiMountPath     = $EfiMountPath
                WindowsMountPath = $WindowsMountPath
            })
        }

        $target = Select-BaremetalTargetDisk -DiskPlan $Plan.Disk -Inventory $inventory -ExpectedDiskSerial $Plan.TargetDiskSerial

        $null = Confirm-BaremetalDiskErase `
            -TargetDisk $target `
            -NonInteractive:$Plan.Disk.NonInteractive `
            -AllowDestructive:$Plan.Disk.AllowDestructive `
            -ExpectedDiskSerial $Plan.TargetDiskSerial `
            -ConfirmResponse $ConfirmResponse

        # Session: DISK_PLANNED
        $state = New-BaremetalStateObject `
            -ProfileHash $Plan.ProfileHash `
            -DiskSerial $target.SerialNumber `
            -CurrentStage 'DISK_PLANNED' `
            -CompletedStages @('precheck')
        if ($SessionRoot) {
            $null = Save-BaremetalState -State $state -Store Session -SessionRoot $SessionRoot -PersistentRoot $PersistentRoot -ExternalRoot $ExternalRoot
        }

        # Operator already confirmed via Confirm-BaremetalDiskErase; do not re-prompt Storage/ShouldProcess.
        $layout = Invoke-BaremetalEfiSingleLayout `
            -DiskNumber $target.Number `
            -DiskSerial $target.SerialNumber `
            -EfiMountPath $EfiMountPath `
            -WindowsMountPath $WindowsMountPath `
            -Confirm:$false

        # Persistent state on EFI after successful partition
        $efiPersistentRoot = $PersistentRoot
        if (-not $efiPersistentRoot) {
            $efiPersistentRoot = Join-Path $layout.EfiMountPath 'EFI\Baremetal'
        }
        New-Item -ItemType Directory -Force -Path $efiPersistentRoot | Out-Null

        $state.currentStage = 'DISK_APPLIED'
        $state.completedStages = @('precheck', 'disk')
        $state.diskSerial = $target.SerialNumber

        if ($SessionRoot) {
            $null = Save-BaremetalState -State $state -Store Session -SessionRoot $SessionRoot -PersistentRoot $efiPersistentRoot -ExternalRoot $ExternalRoot
        }
        $null = Save-BaremetalState -State $state -Store Persistent -SessionRoot $SessionRoot -PersistentRoot $efiPersistentRoot -ExternalRoot $ExternalRoot

        return (New-BaremetalStageResult -Stage 'DISK' -Status 'Succeeded' -Message 'efi-single layout applied.' -Details @{
            Serial               = $target.SerialNumber
            DiskNumber           = $target.Number
            Layout               = 'efi-single'
            EfiMountPath         = $layout.EfiMountPath
            WindowsMountPath     = $layout.WindowsMountPath
            PersistentRoot       = $efiPersistentRoot
            EfiPartitionNumber   = $layout.EfiPartitionNumber
            WindowsPartitionNumber = $layout.WindowsPartitionNumber
        })
    }
    catch {
        Write-BaremetalLog -Level ERROR -Message "Disk stage failed: $($_.Exception.Message)"
        return (New-BaremetalStageResult -Stage 'DISK' -Status 'Failed' -Message $_.Exception.Message)
    }
}

function Invoke-BaremetalImageStage {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param(
        [Parameter(Mandatory)]
        [object]$Plan,

        [switch]$WhatIfPass,

        [string]$WindowsRoot,
        [string]$SessionRoot,
        [string]$PersistentRoot,
        [string]$ExternalRoot
    )

    $whatIf = $WhatIfPreference -or $WhatIfPass

    if ($whatIf) {
        return (New-BaremetalStageResult -Stage 'IMAGE' -Status 'WhatIf' -Message 'Would apply image.' -Details @{
            Path  = $Plan.Image.Path
            Index = $Plan.Image.Index
            Kind  = $Plan.Image.Kind
            WindowsRoot = $WindowsRoot
        })
    }

    if ([string]::IsNullOrWhiteSpace($WindowsRoot)) {
        return (New-BaremetalStageResult -Stage 'IMAGE' -Status 'Failed' -Message 'WindowsRoot is required for image apply.')
    }

    try {
        $applied = Invoke-BaremetalImageApply -ImagePlan $Plan.Image -WindowsRoot $WindowsRoot

        Update-BaremetalStageState `
            -Plan $Plan `
            -CurrentStage 'IMAGE_APPLIED' `
            -CompletedStages @('precheck', 'disk', 'image') `
            -SessionRoot $SessionRoot `
            -PersistentRoot $PersistentRoot `
            -ExternalRoot $ExternalRoot

        return (New-BaremetalStageResult -Stage 'IMAGE' -Status 'Succeeded' -Message 'Image applied.' -Details @{
            Path        = $applied.Path
            Index       = $applied.Index
            Kind        = $applied.Kind
            Method      = $applied.Method
            WindowsRoot = $applied.WindowsRoot
            MarkerFiles = @($applied.MarkerFiles)
        })
    }
    catch {
        Write-BaremetalLog -Level ERROR -Message "Image stage failed: $($_.Exception.Message)"
        return (New-BaremetalStageResult -Stage 'IMAGE' -Status 'Failed' -Message $_.Exception.Message)
    }
}

function Invoke-BaremetalUnattendStage {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param(
        [Parameter(Mandatory)]
        [object]$Plan,

        [switch]$WhatIfPass,

        [string]$WindowsRoot,
        [string]$SecretSinkRoot,
        [string]$UnattendOutputPath,
        [System.Collections.IList]$CleanupPaths,
        [string]$SessionRoot,
        [string]$PersistentRoot,
        [string]$ExternalRoot
    )

    $whatIf = $WhatIfPreference -or $WhatIfPass

    if ($whatIf) {
        return (New-BaremetalStageResult -Stage 'UNATTEND' -Status 'WhatIf' -Message 'Would generate unattend and write secret refs (values not logged).' -Details @{
            AccountCount  = @($Plan.Accounts).Count
            CleanupPolicy = $Plan.Security.CleanupUnattendSecrets
        })
    }

    try {
        if ($null -eq $CleanupPaths) {
            $CleanupPaths = [System.Collections.Generic.List[string]]::new()
        }

        $gen = Invoke-BaremetalUnattendGenerate `
            -Plan $Plan `
            -WindowsRoot $WindowsRoot `
            -SecretSinkRoot $SecretSinkRoot `
            -UnattendOutputPath $UnattendOutputPath `
            -CleanupPaths $CleanupPaths

        # Optional v0.4 handoff. It is activated only when all three process-local
        # values are supplied by the caller; the frozen v0-v0.3 path is unchanged.
        $postSource = [Environment]::GetEnvironmentVariable('BAREMETAL_POSTPROVISION_SOURCE_ROOT')
        $postConfig = [Environment]::GetEnvironmentVariable('BAREMETAL_POSTPROVISION_CONFIG')
        $postAdmin = [Environment]::GetEnvironmentVariable('BAREMETAL_POSTPROVISION_ADMIN')
        $handoff = $null
        if (-not [string]::IsNullOrWhiteSpace($postSource) -and
            -not [string]::IsNullOrWhiteSpace($postConfig) -and
            -not [string]::IsNullOrWhiteSpace($postAdmin)) {
            $handoff = Invoke-BaremetalPostProvisionHandoff -WindowsRoot $WindowsRoot -SourceRoot $postSource -ConfigurationPath $postConfig -Administrator $postAdmin
            if (-not $handoff.Succeeded) { Write-BaremetalLog -Level WARN -Message 'PostProvision handoff was not staged; continuing provisioning.' }
        }

        Update-BaremetalStageState `
            -Plan $Plan `
            -CurrentStage 'UNATTEND_INJECTED' `
            -CompletedStages @('precheck', 'disk', 'image', 'unattend') `
            -SessionRoot $SessionRoot `
            -PersistentRoot $PersistentRoot `
            -ExternalRoot $ExternalRoot

        return (New-BaremetalStageResult -Stage 'UNATTEND' -Status 'Succeeded' -Message 'Unattend generated; secrets written to sink (values not logged).' -Details @{
            AccountCount = $gen.AccountCount
            UnattendPath = $gen.UnattendPath
            SecretPaths  = @($gen.SecretPaths)
            CleanupCount = @($CleanupPaths).Count
            PostProvision = $handoff
        })
    }
    catch {
        Write-BaremetalLog -Level ERROR -Message "Unattend stage failed: $($_.Exception.Message)"
        return (New-BaremetalStageResult -Stage 'UNATTEND' -Status 'Failed' -Message $_.Exception.Message)
    }
}

function Invoke-BaremetalBootStage {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param(
        [Parameter(Mandatory)]
        [object]$Plan,

        [switch]$WhatIfPass,

        [string]$WindowsRoot,
        [string]$EfiRoot,
        [string]$SessionRoot,
        [string]$PersistentRoot,
        [string]$ExternalRoot
    )

    $whatIf = $WhatIfPreference -or $WhatIfPass
    $kind = [string]$Plan.Image.Kind

    $msg = if ($kind -eq 'synthetic') {
        'Synthetic image: markers only (no BCDBoot).'
    }
    else {
        'Windows image: BCDBoot.'
    }

    if ($whatIf) {
        return (New-BaremetalStageResult -Stage 'BOOT' -Status 'WhatIf' -Message $msg -Details @{ Kind = $kind })
    }

    if ([string]::IsNullOrWhiteSpace($WindowsRoot)) {
        return (New-BaremetalStageResult -Stage 'BOOT' -Status 'Failed' -Message 'WindowsRoot is required for boot stage.')
    }

    try {
        $boot = Invoke-BaremetalBootConfigure -ImageKind $kind -WindowsRoot $WindowsRoot -EfiRoot $EfiRoot

        Update-BaremetalStageState `
            -Plan $Plan `
            -CurrentStage 'BOOT_CONFIGURED' `
            -CompletedStages @('precheck', 'disk', 'image', 'unattend', 'boot') `
            -SessionRoot $SessionRoot `
            -PersistentRoot $PersistentRoot `
            -ExternalRoot $ExternalRoot

        return (New-BaremetalStageResult -Stage 'BOOT' -Status 'Succeeded' -Message $msg -Details @{
            Kind       = $kind
            Method     = $boot.Method
            MarkerPath = $(if ($boot.PSObject.Properties['MarkerPath']) { $boot.MarkerPath } else { $null })
        })
    }
    catch {
        Write-BaremetalLog -Level ERROR -Message "Boot stage failed: $($_.Exception.Message)"
        return (New-BaremetalStageResult -Stage 'BOOT' -Status 'Failed' -Message $_.Exception.Message)
    }
}

function Invoke-BaremetalCleanupStage {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param(
        [Parameter(Mandatory)]
        [object]$Plan,

        [switch]$WhatIfPass,

        [string[]]$CleanupPaths,
        [string]$SessionRoot,
        [string]$PersistentRoot,
        [string]$ExternalRoot
    )

    $whatIf = $WhatIfPreference -or $WhatIfPass

    if ($whatIf) {
        $pathCount = 0
        if ($null -ne $CleanupPaths) {
            $pathCount = @($CleanupPaths).Length
        }
        $cleanupPolicy = $true
        if ($null -ne $Plan.Security) {
            $cleanupPolicy = ConvertTo-BaremetalBool (
                $(if ($null -ne $Plan.Security.CleanupUnattendSecrets) { $Plan.Security.CleanupUnattendSecrets } else { $Plan.Security.cleanup_unattend_secrets })
            ) $true
        }
        return (New-BaremetalStageResult -Stage 'CLEANUP' -Status 'WhatIf' -Message 'Would apply cleanup_unattend_secrets policy.' -Details @{
            CleanupPolicy = $cleanupPolicy
            PathCount     = $pathCount
        })
    }

    try {
        $result = Invoke-BaremetalCleanupSecrets -Plan $Plan -CleanupPaths $CleanupPaths

        Update-BaremetalStageState `
            -Plan $Plan `
            -CurrentStage 'CLEANUP_DONE' `
            -CompletedStages @('precheck', 'disk', 'image', 'unattend', 'boot', 'cleanup') `
            -SessionRoot $SessionRoot `
            -PersistentRoot $PersistentRoot `
            -ExternalRoot $ExternalRoot

        return (New-BaremetalStageResult -Stage 'CLEANUP' -Status 'Succeeded' -Message 'Cleanup policy applied.' -Details @{
            Enabled      = $result.Enabled
            RemovedCount = $result.RemovedCount
            RemovedPaths = @($result.RemovedPaths)
        })
    }
    catch {
        Write-BaremetalLog -Level ERROR -Message "Cleanup stage failed: $($_.Exception.Message)"
        return (New-BaremetalStageResult -Stage 'CLEANUP' -Status 'Failed' -Message $_.Exception.Message)
    }
}

function Update-BaremetalStageState {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [object]$Plan,

        [Parameter(Mandatory)]
        [string]$CurrentStage,

        [string[]]$CompletedStages,

        [string]$SessionRoot,
        [string]$PersistentRoot,
        [string]$ExternalRoot
    )

    $state = New-BaremetalStateObject `
        -ProfileHash $Plan.ProfileHash `
        -DiskSerial $Plan.TargetDiskSerial `
        -CurrentStage $CurrentStage `
        -CompletedStages $CompletedStages

    if ($SessionRoot) {
        try {
            $null = Save-BaremetalState -State $state -Store Session -SessionRoot $SessionRoot -PersistentRoot $PersistentRoot -ExternalRoot $ExternalRoot
        }
        catch {
            Write-BaremetalLog -Level WARN -Message "Session state update failed: $_"
        }
    }
    if ($PersistentRoot) {
        try {
            $null = Save-BaremetalState -State $state -Store Persistent -SessionRoot $SessionRoot -PersistentRoot $PersistentRoot -ExternalRoot $ExternalRoot
        }
        catch {
            Write-BaremetalLog -Level WARN -Message "Persistent state update failed: $_"
        }
    }
}
