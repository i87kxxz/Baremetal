function Resolve-BaremetalSecretSinkRoot {
    <#
    .SYNOPSIS
      Resolve a logical password.destination to a filesystem sink root.
      Prefers provisioning-media over hard-coded drive letters.
    #>
    [CmdletBinding()]
    param(
        [string]$Destination = 'provisioning-media',

        [string]$SinkRoot
    )

    if (-not $SinkRoot) {
        $SinkRoot = Join-Path (Get-BaremetalRepoRoot) 'secrets'
    }

    $dest = if ([string]::IsNullOrWhiteSpace($Destination)) {
        'provisioning-media'
    }
    else {
        $Destination.Trim()
    }

    # Hard-coded drive letters / UNC are discouraged; remap to the logical sink.
    if ($dest -match '^[A-Za-z]:[\\/]' -or $dest.StartsWith('\\')) {
        Write-BaremetalLog -Level WARN -Message "password.destination uses a rooted path; remapping to logical sink 'provisioning-media'. Prefer destination=provisioning-media."
        $dest = 'provisioning-media'
    }

    switch -Regex ($dest) {
        '^(?i)provisioning-media$' { return $SinkRoot }
        '^(?i)secrets$' { return $SinkRoot }
        default {
            if ($dest -match '^[A-Za-z]:' -or $dest.StartsWith('\\') -or $dest.Contains('\') -or $dest.Contains('/')) {
                throw "password.destination must be a logical name (e.g. provisioning-media), not a path: $Destination"
            }
            $safe = ($dest -replace '[^\w\.-]', '_')
            return (Join-Path $SinkRoot $safe)
        }
    }
}

function Write-BaremetalSecretSinkInternal {
    <#
    .SYNOPSIS
      Writes a secret to the secrets/ sink. Never logs the secret value.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Name,

        [Parameter(Mandatory)]
        [securestring]$Secret,

        [string]$Destination = 'provisioning-media',

        [string]$SinkRoot
    )

    $resolvedRoot = Resolve-BaremetalSecretSinkRoot -Destination $Destination -SinkRoot $SinkRoot

    if (-not (Test-Path -LiteralPath $resolvedRoot)) {
        New-Item -ItemType Directory -Force -Path $resolvedRoot | Out-Null
    }

    $safeName = ($Name -replace '[^\w\.-]', '_')
    $path = Join-Path $resolvedRoot "$safeName.txt"

    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Secret)
    try {
        $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
        # Write without echoing; do not Write-BaremetalLog the value.
        Set-Content -LiteralPath $path -Value $plain -Encoding UTF8
        $plain = $null
    }
    finally {
        if ($bstr -ne [IntPtr]::Zero) {
            [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
        }
    }

    $logicalDest = if ([string]::IsNullOrWhiteSpace($Destination)) { 'provisioning-media' } else { $Destination }
    Write-BaremetalLog -Level INFO -Message "Secret sink wrote reference for '$Name' (destination=$logicalDest). Value not logged."

    return [pscustomobject]@{
        Name         = $Name
        Path         = $path
        Destination  = $logicalDest
        SinkRoot     = $resolvedRoot
        WrittenAtUtc = (Get-Date).ToUniversalTime().ToString('o')
    }
}
