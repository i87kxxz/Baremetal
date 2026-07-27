function Get-BaremetalHardwareHints {
    <#
    .SYNOPSIS
      Collects lightweight hardware hints for plan generation (Wave1 stub-friendly).
    #>
    [CmdletBinding()]
    param(
        [string]$SerialOverride,
        [string]$BusTypeHint
    )

    $serial = $SerialOverride
    if (-not $serial) {
        try {
            $bios = Get-CimInstance -ClassName Win32_BIOS -ErrorAction Stop
            $serial = [string]$bios.SerialNumber
        }
        catch {
            $serial = 'UNKNOWN'
        }
    }

    $computerName = $env:COMPUTERNAME
    if (-not $computerName) { $computerName = 'HOST' }

    [pscustomobject]@{
        Serial       = $serial
        ComputerName = $computerName
        BusTypeHint  = $BusTypeHint
        CollectedAt  = (Get-Date).ToUniversalTime().ToString('o')
    }
}

function Get-BaremetalProfileHash {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [object]$Profile
    )

    $json = ($Profile | ConvertTo-Json -Depth 20 -Compress)
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($json)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $hash = $sha.ComputeHash($bytes)
        return ([BitConverter]::ToString($hash) -replace '-', '').ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }
}
