function Invoke-BaremetalCleanupSecrets {
    <#
    .SYNOPSIS
      Remove temporary unattend copies and secret files marked for cleanup when policy is enabled.

    .DESCRIPTION
      When security.cleanup_unattend_secrets is true, deletes each path listed in CleanupPaths
      (secret sink files, temporary unattend.xml copies, and marked Panther/Autounattend paths).

      Real Windows path (honest lifetime model):
        1. Engine writes temporary unattend (often under Windows\Panther).
        2. Windows Setup consumes unattend and may leave Panther copies that still contain credentials.
        3. After Setup / first boot, SetupComplete.cmd, first-logon scripts, or this cleanup stage
           should remove:
             - Windows\Panther\unattend.xml / unattend-original.xml
             - Autounattend.xml at the volume root
             - temporary secret sink files
             - other provisioning artifacts listed in CleanupPaths

      This minimizes secret lifetime and references. It does not claim guaranteed memory wipe.
    #>
    [CmdletBinding(SupportsShouldProcess = $true)]
    param(
        [Parameter(Mandatory)]
        [object]$Plan,

        [string[]]$CleanupPaths,

        [switch]$WhatIfPass
    )

    $whatIf = $WhatIfPreference -or $WhatIfPass
    $enabled = $true
    if ($Plan.Security) {
        $enabled = ConvertTo-BaremetalBool (
            $(if ($null -ne $Plan.Security.CleanupUnattendSecrets) { $Plan.Security.CleanupUnattendSecrets } else { $Plan.Security.cleanup_unattend_secrets })
        ) $true
    }

    if (-not $enabled) {
        Write-BaremetalLog -Level INFO -Message 'cleanup_unattend_secrets is false; skipping secret/unattend cleanup.'
        return [pscustomobject]@{
            Enabled      = $false
            RemovedCount = 0
            RemovedPaths = @()
            WhatIf       = $whatIf
        }
    }

    $removed = New-Object System.Collections.Generic.List[string]
    $paths = @($CleanupPaths | Where-Object { $_ } | Select-Object -Unique)

    foreach ($p in $paths) {
        if ($whatIf) {
            Write-BaremetalLog -Level INFO -Message "WhatIf: would remove cleanup path $p"
            $removed.Add($p) | Out-Null
            continue
        }
        if (-not (Test-Path -LiteralPath $p)) { continue }
        if (-not $PSCmdlet.ShouldProcess($p, 'Remove unattend/secret cleanup path')) { continue }
        try {
            Remove-Item -LiteralPath $p -Force -ErrorAction Stop
            $removed.Add($p) | Out-Null
            Write-BaremetalLog -Level INFO -Message "Removed cleanup path $p"
        }
        catch {
            Write-BaremetalLog -Level WARN -Message "Failed to remove cleanup path $p : $_"
        }
    }

    return [pscustomobject]@{
        Enabled      = $true
        RemovedCount = $removed.Count
        RemovedPaths = @($removed)
        WhatIf       = $whatIf
    }
}

function Write-BaremetalProvisionOkMarker {
    <#
    .SYNOPSIS
      Emit PROVISION_OK marker for later QEMU expect hooks.
    #>
    [CmdletBinding()]
    param(
        [string]$WindowsRoot,
        [string]$SessionRoot,
        [string]$MarkerName = 'PROVISION_OK'
    )

    $targets = @()
    if ($WindowsRoot) {
        $dir = Join-Path $WindowsRoot 'Baremetal'
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        $targets += (Join-Path $dir $MarkerName)
    }
    if ($SessionRoot) {
        if (-not (Test-Path -LiteralPath $SessionRoot)) {
            New-Item -ItemType Directory -Force -Path $SessionRoot | Out-Null
        }
        $targets += (Join-Path $SessionRoot $MarkerName)
    }

    $written = @()
    $content = "PROVISION_OK {0:o}" -f (Get-Date).ToUniversalTime()
    foreach ($t in $targets) {
        Set-Content -LiteralPath $t -Value $content -Encoding UTF8
        $written += $t
        Write-BaremetalLog -Level INFO -Message "Wrote $MarkerName marker at $t"
    }
    return ,@($written)
}
