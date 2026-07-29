function Invoke-BaremetalProvision {
    <#
    .SYNOPSIS
      Orchestrate provision stages: disk -> image -> unattend -> boot -> cleanup -> PROVISION_OK.
    #>
    [CmdletBinding(SupportsShouldProcess = $true)]
    param(
        [Parameter(Mandatory)]
        [string]$Profile,

        [string]$PlanOut,

        [switch]$NonInteractive,

        [switch]$AllowDestructive,

        [string]$ExpectedDiskSerial,

        [string]$SessionRoot,
        [string]$PersistentRoot,
        [string]$ExternalRoot,

        [string]$SecretSinkRoot,

        [object[]]$InventoryOverride,

        [string]$ConfirmResponse,

        [string]$EfiMountPath,
        [string]$WindowsMountPath,

        [string]$UnattendOutputPath,

        # Optional JSONL progress events for Baremetal Studio bridge (does not replace console logs).
        [switch]$EmitJsonEvents
    )

    Set-BaremetalJsonEventEmission -Enabled:$EmitJsonEvents
    try {
        Write-BaremetalJsonEvent -Event 'run-started' -Percent 0 -Message "Provision run starting for profile: $Profile"

        Write-BaremetalLog -Level INFO -Message "Resolve profile: $Profile"
        $resolved = Resolve-BaremetalProfile -Path $Profile

        if ($NonInteractive -and $AllowDestructive -and [string]::IsNullOrWhiteSpace($ExpectedDiskSerial)) {
            throw 'NonInteractive + AllowDestructive requires -ExpectedDiskSerial.'
        }

        $plan = New-BaremetalProvisionPlan `
            -Profile $resolved `
            -ExpectedDiskSerial $ExpectedDiskSerial `
            -NonInteractive:$NonInteractive `
            -AllowDestructive:$AllowDestructive

        $plan.WhatIf = [bool]$WhatIfPreference

        if ($PlanOut) {
            $dir = [System.IO.Path]::GetDirectoryName($PlanOut)
            if ($dir -and -not [System.IO.Directory]::Exists($dir)) {
                [void][System.IO.Directory]::CreateDirectory($dir)
            }
            $json = ($plan | ConvertTo-Json -Depth 10) + [Environment]::NewLine
            [System.IO.File]::WriteAllText($PlanOut, $json, [System.Text.UTF8Encoding]::new($false))
            Write-BaremetalLog -Level INFO -Message "Wrote plan to $PlanOut"
            Write-BaremetalJsonEvent -Event 'plan-written' -Percent 5 -Message "Wrote plan to $PlanOut"
        }

        $sessionState = New-BaremetalStateObject `
            -ProfileHash $plan.ProfileHash `
            -DiskSerial $plan.TargetDiskSerial `
            -CurrentStage 'PRECHECK_OK' `
            -CompletedStages @('precheck')

        $effectiveSession = $SessionRoot
        if (-not $effectiveSession) {
            if (Test-Path -LiteralPath 'X:\') {
                $effectiveSession = 'X:\baremetal-state'
            }
            else {
                $effectiveSession = Join-Path ([System.IO.Path]::GetTempPath()) 'baremetal-session-state'
            }
        }

        # Session write: skip on WhatIf unless an explicit SessionRoot is provided.
        if (-not $WhatIfPreference -or $SessionRoot) {
            try {
                $null = Save-BaremetalState -State $sessionState -Store Session `
                    -SessionRoot $effectiveSession -PersistentRoot $PersistentRoot -ExternalRoot $ExternalRoot
            }
            catch {
                if (-not $WhatIfPreference) { throw }
                Write-BaremetalLog -Level WARN -Message "WhatIf: skipped session state write ($_)"
            }
        }

        $results = [System.Collections.Generic.List[object]]::new()
        $cleanupPaths = [System.Collections.Generic.List[string]]::new()

        if ($WhatIfPreference) {
            Write-BaremetalLog -Level INFO -Message 'WhatIf: emitting ordered operations; no destructive work.'
            foreach ($op in $plan.Operations) {
                Write-BaremetalLog -Level INFO -Message ("WhatIf [{0}] {1} (destructive={2})" -f $op.Stage, $op.Action, $op.Destructive)
            }

            $diskWhatIfParams = @{
                Plan       = $plan
                WhatIfPass = $true
            }
            if ($PSBoundParameters.ContainsKey('InventoryOverride')) {
                $diskWhatIfParams['InventoryOverride'] = $InventoryOverride
            }
            if ($EfiMountPath) { $diskWhatIfParams['EfiMountPath'] = $EfiMountPath }
            if ($WindowsMountPath) { $diskWhatIfParams['WindowsMountPath'] = $WindowsMountPath }

            Write-BaremetalJsonEvent -Event 'stage-started' -Stage 'disk' -Percent 10 -Message 'Disk stage starting'
            $results.Add((Invoke-BaremetalDiskStage @diskWhatIfParams))
            Write-BaremetalJsonEvent -Event 'stage-completed' -Stage 'disk' -Percent 30 -Message 'Disk stage WhatIf complete'

            Write-BaremetalJsonEvent -Event 'stage-started' -Stage 'image' -Percent 35 -Message 'Image stage starting'
            $results.Add((Invoke-BaremetalImageStage -Plan $plan -WhatIfPass -WindowsRoot $WindowsMountPath))
            Write-BaremetalJsonEvent -Event 'stage-completed' -Stage 'image' -Percent 55 -Message 'Image stage WhatIf complete'

            Write-BaremetalJsonEvent -Event 'stage-started' -Stage 'unattend' -Percent 60 -Message 'Unattend stage starting'
            $results.Add((Invoke-BaremetalUnattendStage -Plan $plan -WhatIfPass))
            Write-BaremetalJsonEvent -Event 'stage-completed' -Stage 'unattend' -Percent 75 -Message 'Unattend stage WhatIf complete'

            Write-BaremetalJsonEvent -Event 'stage-started' -Stage 'boot' -Percent 80 -Message 'Boot stage starting'
            $results.Add((Invoke-BaremetalBootStage -Plan $plan -WhatIfPass))
            Write-BaremetalJsonEvent -Event 'stage-completed' -Stage 'boot' -Percent 90 -Message 'Boot stage WhatIf complete'

            $results.Add((Invoke-BaremetalCleanupStage -Plan $plan -WhatIfPass))

            Write-BaremetalJsonEvent -Event 'whatif-completed' -Percent 100 -Message 'WhatIf complete. No changes applied.'
            Write-BaremetalJsonEvent -Event 'run-completed' -Percent 100 -Message 'Provision run completed (WhatIf).'

            return [pscustomobject]@{
                PSTypeName   = 'Baremetal.ProvisionResult'
                Status       = 'WhatIf'
                Success      = $true
                WhatIf       = $true
                Plan         = $plan
                PlanOut      = $PlanOut
                StageResults = @($results)
                Message      = 'WhatIf complete. No changes applied.'
                Markers      = @()
            }
        }

        # --- Real stages ---
        $diskParams = @{
            Plan             = $plan
            SessionRoot      = $effectiveSession
            PersistentRoot   = $PersistentRoot
            ExternalRoot     = $ExternalRoot
            ConfirmResponse  = $ConfirmResponse
            EfiMountPath     = $EfiMountPath
            WindowsMountPath = $WindowsMountPath
        }
        if ($PSBoundParameters.ContainsKey('InventoryOverride')) {
            $diskParams['InventoryOverride'] = $InventoryOverride
        }

        Write-BaremetalJsonEvent -Event 'stage-started' -Stage 'disk' -Percent 10 -Message 'Disk stage starting'
        $diskResult = Invoke-BaremetalDiskStage @diskParams
        $results.Add($diskResult)
        if ($diskResult.Status -ne 'Succeeded') {
            return New-BaremetalFailedProvisionResult -Plan $plan -PlanOut $PlanOut -Results $results -Message "Disk stage $($diskResult.Status): $($diskResult.Message)"
        }
        Write-BaremetalJsonEvent -Event 'stage-completed' -Stage 'disk' -Percent 30 -Message 'Disk stage completed'

        $efiRoot = [string]$diskResult.Details.EfiMountPath
        $winRoot = [string]$diskResult.Details.WindowsMountPath
        $persistRoot = [string]$diskResult.Details.PersistentRoot
        if (-not $persistRoot) { $persistRoot = $PersistentRoot }

        Write-BaremetalJsonEvent -Event 'stage-started' -Stage 'image' -Percent 35 -Message 'Image stage starting'
        $imageResult = Invoke-BaremetalImageStage `
            -Plan $plan `
            -WindowsRoot $winRoot `
            -SessionRoot $effectiveSession `
            -PersistentRoot $persistRoot `
            -ExternalRoot $ExternalRoot
        $results.Add($imageResult)
        if ($imageResult.Status -ne 'Succeeded') {
            return New-BaremetalFailedProvisionResult -Plan $plan -PlanOut $PlanOut -Results $results -Message "Image stage $($imageResult.Status): $($imageResult.Message)"
        }
        Write-BaremetalJsonEvent -Event 'stage-completed' -Stage 'image' -Percent 55 -Message 'Image stage completed'

        Write-BaremetalJsonEvent -Event 'stage-started' -Stage 'unattend' -Percent 60 -Message 'Unattend stage starting'
        $unattendResult = Invoke-BaremetalUnattendStage `
            -Plan $plan `
            -WindowsRoot $winRoot `
            -SecretSinkRoot $SecretSinkRoot `
            -UnattendOutputPath $UnattendOutputPath `
            -CleanupPaths $cleanupPaths `
            -SessionRoot $effectiveSession `
            -PersistentRoot $persistRoot `
            -ExternalRoot $ExternalRoot
        $results.Add($unattendResult)
        if ($unattendResult.Status -ne 'Succeeded') {
            return New-BaremetalFailedProvisionResult -Plan $plan -PlanOut $PlanOut -Results $results -Message "Unattend stage $($unattendResult.Status): $($unattendResult.Message)"
        }
        Write-BaremetalJsonEvent -Event 'stage-completed' -Stage 'unattend' -Percent 75 -Message 'Unattend stage completed'

        Write-BaremetalJsonEvent -Event 'stage-started' -Stage 'boot' -Percent 80 -Message 'Boot stage starting'
        $bootResult = Invoke-BaremetalBootStage `
            -Plan $plan `
            -WindowsRoot $winRoot `
            -EfiRoot $efiRoot `
            -SessionRoot $effectiveSession `
            -PersistentRoot $persistRoot `
            -ExternalRoot $ExternalRoot
        $results.Add($bootResult)
        if ($bootResult.Status -ne 'Succeeded') {
            return New-BaremetalFailedProvisionResult -Plan $plan -PlanOut $PlanOut -Results $results -Message "Boot stage $($bootResult.Status): $($bootResult.Message)"
        }
        Write-BaremetalJsonEvent -Event 'stage-completed' -Stage 'boot' -Percent 90 -Message 'Boot stage completed'

        $cleanupResult = Invoke-BaremetalCleanupStage `
            -Plan $plan `
            -CleanupPaths @($cleanupPaths) `
            -SessionRoot $effectiveSession `
            -PersistentRoot $persistRoot `
            -ExternalRoot $ExternalRoot
        $results.Add($cleanupResult)
        if ($cleanupResult.Status -ne 'Succeeded') {
            return New-BaremetalFailedProvisionResult -Plan $plan -PlanOut $PlanOut -Results $results -Message "Cleanup stage $($cleanupResult.Status): $($cleanupResult.Message)"
        }

        $markers = Write-BaremetalProvisionOkMarker -WindowsRoot $winRoot -SessionRoot $effectiveSession

        Update-BaremetalStageState `
            -Plan $plan `
            -CurrentStage 'PROVISION_OK' `
            -CompletedStages @('precheck', 'disk', 'image', 'unattend', 'boot', 'cleanup') `
            -SessionRoot $effectiveSession `
            -PersistentRoot $persistRoot `
            -ExternalRoot $ExternalRoot

        Write-BaremetalLog -Level INFO -Message 'PROVISION_OK'
        Write-BaremetalJsonEvent -Event 'run-completed' -Percent 100 -Message 'PROVISION_OK'

        return [pscustomobject]@{
            PSTypeName   = 'Baremetal.ProvisionResult'
            Status       = 'PROVISION_OK'
            Success      = $true
            WhatIf       = $false
            Plan         = $plan
            PlanOut      = $PlanOut
            StageResults = @($results)
            Message      = 'Provisioning completed successfully.'
            Markers      = @($markers)
            WindowsRoot  = $winRoot
            EfiRoot      = $efiRoot
        }
    }
    catch {
        $errMsg = [string]$_.Exception.Message
        if ([string]::IsNullOrWhiteSpace($errMsg)) { $errMsg = [string]$_ }
        Write-BaremetalJsonEvent -Event 'error' -Message $errMsg
        throw
    }
    finally {
        Set-BaremetalJsonEventEmission -Enabled:$false
    }
}

function New-BaremetalFailedProvisionResult {
    param(
        [object]$Plan,
        [string]$PlanOut,
        [System.Collections.IList]$Results,
        [string]$Message
    )

    Write-BaremetalLog -Level ERROR -Message $Message
    Write-BaremetalJsonEvent -Event 'error' -Message $Message
    Write-BaremetalJsonEvent -Event 'run-completed' -Percent 100 -Message 'Provision run completed with failure.'
    return [pscustomobject]@{
        PSTypeName   = 'Baremetal.ProvisionResult'
        Status       = 'Failed'
        Success      = $false
        WhatIf       = $false
        Plan         = $Plan
        PlanOut      = $PlanOut
        StageResults = @($Results)
        Message      = $Message
        Markers      = @()
    }
}
