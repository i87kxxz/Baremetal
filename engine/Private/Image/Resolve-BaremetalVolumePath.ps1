function Resolve-BaremetalVolumePath {
    <#
    .SYNOPSIS
      Resolve a label-relative media path (volume:BAREMETAL_DATA\...) to a drive letter path.

    .DESCRIPTION
      WinPE X: is typically a RAM disk — media profiles must not hardcode X:\Baremetal\...
      This helper finds the volume by label (and optional MEDIA_OK marker) and joins the relative path.

    .PARAMETER Path
      Either a normal filesystem path, or volume:LABEL\relative\path

    .PARAMETER RequireMediaMarker
      When set, require Baremetal\MEDIA_OK on the resolved data volume.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Path,

        [switch]$RequireMediaMarker
    )

    if ([string]::IsNullOrWhiteSpace($Path)) {
        throw 'Image path is required.'
    }

    $trimmed = $Path.Trim()
    if ($trimmed -notmatch '^(?i)volume:') {
        return (Resolve-Path -LiteralPath $trimmed).Path
    }

    $rest = $trimmed.Substring('volume:'.Length)
    $slash = $rest.IndexOfAny([char[]]@('\', '/'))
    if ($slash -le 0) {
        throw "Invalid volume path (expected volume:LABEL\relative): $Path"
    }

    $label = $rest.Substring(0, $slash)
    $relative = ($rest.Substring($slash + 1) -replace '/', '\')

    $driveRoot = Find-BaremetalVolumeRoot -VolumeLabel $label -RequireMediaMarker:$RequireMediaMarker
    if (-not $driveRoot) {
        throw "Could not resolve volume label '$label' for path: $Path"
    }

    $full = Join-Path $driveRoot $relative
    if (-not (Test-Path -LiteralPath $full)) {
        throw "Resolved volume path not found: $full (from $Path)"
    }

    return (Resolve-Path -LiteralPath $full).Path
}

function Find-BaremetalVolumeRoot {
    <#
    .SYNOPSIS
      Locate a drive root by volume label, optionally requiring Baremetal\MEDIA_OK.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$VolumeLabel,

        [switch]$RequireMediaMarker
    )

    $vols = @()
    try {
        $vols = @(Get-Volume -ErrorAction Stop | Where-Object {
            $_.DriveLetter -and
            -not [string]::IsNullOrWhiteSpace([string]$_.FileSystemLabel) -and
            ([string]$_.FileSystemLabel).Equals($VolumeLabel, [StringComparison]::OrdinalIgnoreCase)
        })
    }
    catch {
        # Fallback for hosts without Get-Volume / Storage module
        $vols = @()
    }

    foreach ($v in $vols) {
        $root = ('{0}:\' -f $v.DriveLetter)
        if ($RequireMediaMarker) {
            $marker = Join-Path $root 'Baremetal\MEDIA_OK'
            if (-not (Test-Path -LiteralPath $marker)) {
                continue
            }
        }
        return $root
    }

    # Drive letter scan fallback (WinPE / limited hosts)
    foreach ($letter in @([char[]](67..90))) { # C-Z
        $root = '{0}:\' -f $letter
        if (-not (Test-Path -LiteralPath $root)) { continue }
        try {
            $drive = Get-PSDrive -Name ([string]$letter) -PSProvider FileSystem -ErrorAction SilentlyContinue
            if (-not $drive) { continue }
            $vol = Get-Volume -DriveLetter $letter -ErrorAction SilentlyContinue
            if ($vol -and [string]$vol.FileSystemLabel -and
                ([string]$vol.FileSystemLabel).Equals($VolumeLabel, [StringComparison]::OrdinalIgnoreCase)) {
                if ($RequireMediaMarker) {
                    $marker = Join-Path $root 'Baremetal\MEDIA_OK'
                    if (-not (Test-Path -LiteralPath $marker)) { continue }
                }
                return $root
            }
        }
        catch {
            continue
        }
    }

    return $null
}
