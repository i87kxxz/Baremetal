#Requires -Version 5.1
<#
  Non-interactive WinPE entry for baremetal.
  Override with BAREMETAL_PROFILE / BAREMETAL_DISK_SERIAL as needed.
  For QEMU smoke: uses qemu-smoke.yaml with ExpectedDiskSerial=BMTEST001 when that profile exists.
  Writes PROVISION_OK / PROVISION_FAIL to both host console and COM1 (QEMU -serial file:...).
#>
$ErrorActionPreference = 'Stop'

function Write-BaremetalSerial {
    param([Parameter(Mandatory)][string]$Message)
    Write-Host $Message
    try { cmd.exe /c "echo $($Message -replace '[<>|&]', '')>COM1" | Out-Null } catch { }
    try {
        $fs = [IO.File]::Open('\\.\COM1', [IO.FileMode]::Open, [IO.FileAccess]::Write)
        $bytes = [Text.Encoding]::ASCII.GetBytes($Message + "`r`n")
        $fs.Write($bytes, 0, $bytes.Length)
        $fs.Close()
    }
    catch { }
}

Start-Transcript -Path 'X:\Baremetal\provision-transcript.log' -Force | Out-Null
try {
    Import-Module 'X:\Baremetal\engine\Baremetal.psd1' -Force

    $profilePath = $env:BAREMETAL_PROFILE
    if ([string]::IsNullOrWhiteSpace($profilePath)) {
        foreach ($candidate in @(
                'X:\Baremetal\profiles\qemu-smoke.yaml',
                'X:\Baremetal\profiles\demo.yaml'
            )) {
            if (Test-Path -LiteralPath $candidate) { $profilePath = $candidate; break }
        }
    }
    if ([string]::IsNullOrWhiteSpace($profilePath) -or -not (Test-Path -LiteralPath $profilePath)) {
        throw 'No profile found. Set BAREMETAL_PROFILE or place demo.yaml under X:\Baremetal\profiles.'
    }

    Write-BaremetalSerial "baremetal profile: $profilePath"

    $params = @{
        Profile        = $profilePath
        NonInteractive = $true
        SessionRoot    = 'X:\baremetal-state'
        PlanOut        = 'X:\Baremetal\plan.json'
        SecretSinkRoot = 'X:\Baremetal\secrets'
    }

    $serial = $env:BAREMETAL_DISK_SERIAL
    if ([string]::IsNullOrWhiteSpace($serial) -and ($profilePath -like '*qemu-smoke.yaml')) {
        $serial = 'BMTEST001'
    }
    if (-not [string]::IsNullOrWhiteSpace($serial)) {
        $params['AllowDestructive'] = $true
        $params['ExpectedDiskSerial'] = $serial
    }

    New-Item -ItemType Directory -Force -Path 'X:\Baremetal\secrets' | Out-Null

    $result = Invoke-BaremetalProvision @params
    $status = [string]$result.Status
    Write-BaremetalSerial "Provision status: $status"

    if ($result.Success -and $status -eq 'PROVISION_OK') {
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
