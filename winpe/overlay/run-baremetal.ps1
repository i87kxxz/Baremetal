#Requires -Version 5.1
<#
  Non-interactive WinPE entry for baremetal.

  Profile resolution order (see BaremetalEntryHelpers.ps1):
    BAREMETAL_PROFILE → BAREMETAL_DATA studio-profile → other data YAML → X:\ qemu-smoke → demo.

  COM1 is optional (QEMU). Missing COM1 must not spam "cannot find the file specified."
#>
$ErrorActionPreference = 'Stop'

$helpers = Join-Path $PSScriptRoot 'BaremetalEntryHelpers.ps1'
if (-not (Test-Path -LiteralPath $helpers)) {
    throw "Missing BaremetalEntryHelpers.ps1 next to run-baremetal.ps1 ($helpers)."
}
. $helpers

Start-Transcript -Path 'X:\Baremetal\provision-transcript.log' -Force | Out-Null
try {
    Import-Module 'X:\Baremetal\engine\Baremetal.psd1' -Force

    $profilePath = Resolve-BaremetalEntryProfilePath
    Write-BaremetalSerial "baremetal profile: $profilePath"

    $forceWhatIf = $false
    if ($env:BAREMETAL_WHATIF -match '^(?i)1|true|yes$') {
        $forceWhatIf = $true
    }
    else {
        $dataRootForWhatIf = Get-BaremetalDataVolumeRoot
        if ($dataRootForWhatIf) {
            $whatIfMarker = Join-Path $dataRootForWhatIf 'Baremetal\BAREMETAL_WHATIF'
            if (Test-Path -LiteralPath $whatIfMarker) {
                $forceWhatIf = $true
                Write-BaremetalSerial "Found $whatIfMarker — forcing -WhatIf."
            }
        }
    }

    $serial = $env:BAREMETAL_DISK_SERIAL
    if ([string]::IsNullOrWhiteSpace($serial)) {
        $serial = Get-BaremetalProfileSelectorSerial -ProfilePath $profilePath
    }
    if ([string]::IsNullOrWhiteSpace($serial) -and ($profilePath -match '(?i)qemu-smoke\.yaml$')) {
        $serial = 'BMTEST001'
    }

    $params = @{
        Profile        = $profilePath
        NonInteractive = $true
        SessionRoot    = 'X:\baremetal-state'
        PlanOut        = 'X:\Baremetal\plan.json'
        SecretSinkRoot = 'X:\Baremetal\secrets'
    }

    New-Item -ItemType Directory -Force -Path 'X:\Baremetal\secrets' | Out-Null

    if ($forceWhatIf -or [string]::IsNullOrWhiteSpace($serial)) {
        $params['WhatIf'] = $true
        if ([string]::IsNullOrWhiteSpace($serial)) {
            Write-BaremetalSerial 'No disk.selector.serial in profile and BAREMETAL_DISK_SERIAL unset — running -WhatIf only (no erase).'
        }
        else {
            Write-BaremetalSerial 'BAREMETAL_WHATIF set — running -WhatIf only (no erase).'
            $params['ExpectedDiskSerial'] = $serial
        }
    }
    else {
        $params['AllowDestructive'] = $true
        $params['ExpectedDiskSerial'] = $serial
        Write-BaremetalSerial "NonInteractive destructive authorized for ExpectedDiskSerial=$serial"
    }

    $result = Invoke-BaremetalProvision @params
    $status = [string]$result.Status
    Write-BaremetalSerial "Provision status: $status"

    if ($params.ContainsKey('WhatIf') -and $params['WhatIf']) {
        if ($result.Success -or $status -eq 'WhatIf' -or $status -eq 'PROVISION_OK') {
            Set-Content -Path 'X:\Baremetal\WHATIF_OK' -Value ((Get-Date).ToUniversalTime().ToString('o')) -Encoding UTF8
            Write-BaremetalSerial 'WHATIF_OK'
        }
        else {
            $msg = if ($result.PSObject.Properties['Message']) { [string]$result.Message } else { $status }
            Set-Content -Path 'X:\Baremetal\PROVISION_FAIL' -Value $msg -Encoding UTF8
            Write-BaremetalSerial "PROVISION_FAIL: $msg"
            exit 1
        }
    }
    elseif ($result.Success -and $status -eq 'PROVISION_OK') {
        Set-Content -Path 'X:\Baremetal\PROVISION_OK' -Value ((Get-Date).ToUniversalTime().ToString('o')) -Encoding UTF8
        if ($result.PSObject.Properties['EfiRoot'] -and $result.EfiRoot) {
            $efi = Join-Path $result.EfiRoot 'EFI\Baremetal'
            New-Item -ItemType Directory -Force -Path $efi | Out-Null
            Set-Content -Path (Join-Path $efi 'PROVISION_OK') -Value 'PROVISION_OK' -Encoding UTF8
        }
        Write-BaremetalSerial 'PROVISION_OK'
    }
    else {
        $msg = if ($result.PSObject.Properties['Message']) { [string]$result.Message } else { $status }
        Set-Content -Path 'X:\Baremetal\PROVISION_FAIL' -Value $msg -Encoding UTF8
        Write-BaremetalSerial "PROVISION_FAIL: $msg"
        exit 1
    }
}
catch {
    $_ | Out-String | Set-Content -Path 'X:\Baremetal\PROVISION_FAIL' -Encoding UTF8
    Write-BaremetalSerial ("PROVISION_FAIL: " + $_)
    exit 1
}
finally {
    try { Stop-Transcript | Out-Null } catch { }
}
Start-Sleep -Seconds 8
