#Requires -Version 5.1
# Shared helpers for WinPE entry (dot-sourced by run-baremetal.ps1; unit-tested on the host).

function Test-BaremetalCom1Ready {
    if ($null -ne $script:BaremetalCom1Ready) {
        return [bool]$script:BaremetalCom1Ready
    }

    # Opt-in only. Probing mode COM1 on real hardware can "succeed" while
    # redirects still print "The system cannot find the file specified."
    $script:BaremetalCom1Ready = $false
    $enableMarkers = @(
        'X:\Baremetal\ENABLE_COM1',
        (Join-Path $PSScriptRoot 'ENABLE_COM1')
    )
    $enabled = $false
    foreach ($marker in $enableMarkers) {
        if (-not [string]::IsNullOrWhiteSpace($marker) -and (Test-Path -LiteralPath $marker)) {
            $enabled = $true
            break
        }
    }
    if (-not $enabled -and $env:BAREMETAL_ENABLE_COM1 -match '^(?i)1|true|yes$') {
        $enabled = $true
    }
    if (-not $enabled) {
        return $false
    }

    try {
        cmd.exe /c "mode COM1 BAUD=115200 PARITY=N DATA=8 STOP=1 >NUL 2>&1" | Out-Null
        if ($LASTEXITCODE -eq 0) {
            $script:BaremetalCom1Ready = $true
        }
    }
    catch {
        $script:BaremetalCom1Ready = $false
    }

    return [bool]$script:BaremetalCom1Ready
}

function Write-BaremetalSerial {
    param([Parameter(Mandatory)][string]$Message)
    Write-Host $Message
    if (-not (Test-BaremetalCom1Ready)) {
        return
    }

    try {
        $safe = $Message -replace '[<>|&]', ''
        cmd.exe /c "echo $safe>COM1 2>NUL" | Out-Null
    }
    catch { }

    try {
        $fs = [IO.File]::Open('\\.\COM1', [IO.FileMode]::Open, [IO.FileAccess]::Write)
        $bytes = [Text.Encoding]::ASCII.GetBytes($Message + "`r`n")
        $fs.Write($bytes, 0, $bytes.Length)
        $fs.Close()
    }
    catch { }
}

function Get-BaremetalDataVolumeRoot {
    try {
        $vol = Get-Volume -FileSystemLabel 'BAREMETAL_DATA' -ErrorAction SilentlyContinue |
            Where-Object { $_.DriveLetter } |
            Select-Object -First 1
        if ($vol) {
            return ('{0}:\' -f $vol.DriveLetter)
        }
    }
    catch { }

    foreach ($letter in @('D', 'E', 'F', 'G', 'H', 'I', 'J', 'K')) {
        $marker = '{0}:\Baremetal\MEDIA_OK' -f $letter
        if (Test-Path -LiteralPath $marker) {
            return ('{0}:\' -f $letter)
        }
    }

    return $null
}

function Resolve-BaremetalEntryProfilePath {
    if (-not [string]::IsNullOrWhiteSpace($env:BAREMETAL_PROFILE)) {
        if (Test-Path -LiteralPath $env:BAREMETAL_PROFILE) {
            return (Resolve-Path -LiteralPath $env:BAREMETAL_PROFILE).Path
        }
        throw "BAREMETAL_PROFILE is set but not found: $($env:BAREMETAL_PROFILE)"
    }

    $dataRoot = Get-BaremetalDataVolumeRoot
    if ($dataRoot) {
        $profilesDir = Join-Path $dataRoot 'Baremetal\profiles'
        $studio = Join-Path $profilesDir 'studio-profile.yaml'
        if (Test-Path -LiteralPath $studio) {
            return (Resolve-Path -LiteralPath $studio).Path
        }

        if (Test-Path -LiteralPath $profilesDir) {
            $yamlFiles = @(Get-ChildItem -LiteralPath $profilesDir -Filter '*.yaml' -File -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -notmatch '^(?i)qemu-smoke\.yaml$' } |
                Sort-Object Name)
            if ($yamlFiles.Count -gt 0) {
                return $yamlFiles[0].FullName
            }
        }
    }

    foreach ($candidate in @(
            'X:\Baremetal\profiles\qemu-smoke.yaml',
            'X:\Baremetal\profiles\demo.yaml'
        )) {
        if (Test-Path -LiteralPath $candidate) {
            return (Resolve-Path -LiteralPath $candidate).Path
        }
    }

    throw 'No profile found. Place studio-profile.yaml on BAREMETAL_DATA\Baremetal\profiles, set BAREMETAL_PROFILE, or bake demo/qemu-smoke into the WinPE overlay.'
}

function Get-BaremetalProfileSelectorSerial {
    param([Parameter(Mandatory)][string]$ProfilePath)

    try {
        if (Get-Command -Name ConvertFrom-BaremetalYaml -ErrorAction SilentlyContinue) {
            $raw = ConvertFrom-BaremetalYaml -Path $ProfilePath
            $disk = $raw.disk
            if ($null -eq $disk) { $disk = $raw.Disk }
            $selector = $null
            if ($disk) {
                $selector = $disk.selector
                if ($null -eq $selector) { $selector = $disk.Selector }
            }
            if ($selector) {
                $serial = [string]$selector.serial
                if ([string]::IsNullOrWhiteSpace($serial)) { $serial = [string]$selector.Serial }
                if (-not [string]::IsNullOrWhiteSpace($serial)) {
                    return $serial.Trim()
                }
            }
        }
    }
    catch { }

    try {
        $text = Get-Content -LiteralPath $ProfilePath -Raw -Encoding UTF8
        if ($text -match '(?m)^\s*serial:\s*(.+)\s*$') {
            $value = $Matches[1].Trim().Trim('"', "'")
            if (-not [string]::IsNullOrWhiteSpace($value)) {
                return $value
            }
        }
    }
    catch { }

    return $null
}
