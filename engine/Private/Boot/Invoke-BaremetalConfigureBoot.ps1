function Invoke-BaremetalBootConfigure {
    <#
    .SYNOPSIS
      Configure boot: synthetic markers only, or BCDBoot for Windows images when Windows\ exists.
    #>
    [CmdletBinding(SupportsShouldProcess = $true)]
    param(
        [Parameter(Mandatory)]
        [string]$ImageKind,

        [Parameter(Mandatory)]
        [string]$WindowsRoot,

        [string]$EfiRoot,

        [string]$BcdBootPath
    )

    $kind = [string]$ImageKind
    if ([string]::IsNullOrWhiteSpace($EfiRoot)) {
        $EfiRoot = $WindowsRoot
    }

    $efiBaremetal = Join-Path $EfiRoot 'EFI\Baremetal'
    New-Item -ItemType Directory -Force -Path $efiBaremetal | Out-Null

    if ($kind -eq 'synthetic') {
        if (-not $PSCmdlet.ShouldProcess($EfiRoot, 'Write synthetic boot markers (no BCDBoot)')) {
            return [pscustomobject]@{
                Kind       = $kind
                Method     = 'markers'
                WhatIf     = $true
                EfiRoot    = $EfiRoot
                MarkerPath = $null
            }
        }

        $efiMarker = Join-Path $efiBaremetal 'BOOT_MARKERS'
        Set-Content -LiteralPath $efiMarker -Value "synthetic`nno-bcdboot" -Encoding UTF8
        $winBm = Join-Path $WindowsRoot 'Baremetal'
        New-Item -ItemType Directory -Force -Path $winBm | Out-Null
        $marker = Join-Path $winBm 'BOOT_CONFIGURED'
        Set-Content -LiteralPath $marker -Value 'synthetic' -Encoding UTF8
        Write-BaremetalLog -Level INFO -Message 'Synthetic boot markers written (BCDBoot skipped).'
        return [pscustomobject]@{
            Kind       = $kind
            Method     = 'markers'
            WhatIf     = $false
            MarkerPath = $marker
            EfiRoot    = $EfiRoot
            MarkerFiles = @($efiMarker, $marker)
        }
    }

    # windows (and other non-synthetic): BCDBoot only when Windows\ exists
    $windowsDir = Join-Path $WindowsRoot 'Windows'
    if (-not (Test-Path -LiteralPath $windowsDir)) {
        throw "BCDBoot requires $windowsDir - image may be incomplete."
    }

    if (-not $BcdBootPath) {
        $cmd = Get-Command bcdboot.exe -ErrorAction SilentlyContinue
        $BcdBootPath = if ($cmd) { $cmd.Source } else { Join-Path $env:SystemRoot 'System32\bcdboot.exe' }
    }

    if (-not $PSCmdlet.ShouldProcess($EfiRoot, "BCDBoot $windowsDir")) {
        return [pscustomobject]@{
            Kind       = $kind
            Method     = 'bcdboot'
            WhatIf     = $true
            EfiRoot    = $EfiRoot
            MarkerPath = $null
        }
    }

    $efiLetter = $EfiRoot.Substring(0, 2)
    $bcdArgs = @($windowsDir, '/s', $efiLetter, '/f', 'UEFI')
    Write-BaremetalLog -Level INFO -Message "Running BCDBoot for Windows image onto $efiLetter"
    $output = & $BcdBootPath @bcdArgs 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "bcdboot failed ($LASTEXITCODE): $output"
    }

    $marker = Join-Path $efiBaremetal 'BOOT_MARKERS'
    Set-Content -LiteralPath $marker -Value 'windows-bcdboot' -Encoding UTF8
    return [pscustomobject]@{
        Kind        = $kind
        Method      = 'bcdboot'
        WhatIf      = $false
        MarkerPath  = $marker
        EfiRoot     = $EfiRoot
        MarkerFiles = @($marker)
    }
}
