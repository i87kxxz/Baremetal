function Invoke-BaremetalImageApply {
    <#
    .SYNOPSIS
      Apply a WIM via DISM, or copy a synthetic directory tree for kind=synthetic.
    #>
    [CmdletBinding(SupportsShouldProcess = $true)]
    param(
        [Parameter(Mandatory)]
        [object]$ImagePlan,

        [Parameter(Mandatory)]
        [string]$WindowsRoot,

        [string]$DismPath
    )

    if (-not (Test-Path -LiteralPath $WindowsRoot)) {
        New-Item -ItemType Directory -Force -Path $WindowsRoot | Out-Null
    }

    $path = [string]$ImagePlan.Path
    $kind = [string]$ImagePlan.Kind
    $index = [int]$ImagePlan.Index
    if ($index -lt 1) { $index = 1 }

    if ([string]::IsNullOrWhiteSpace($path)) {
        throw 'Image path is required.'
    }

    $pathTrim = $path.Trim().TrimEnd('\', '/')
    if ($pathTrim -match '(?i)\.iso$') {
        throw "image.path must not end with .iso (got '$pathTrim'). Resolve the ISO to sources\install.wim or sources\install.esd before apply."
    }

    # Label-relative media paths (volume:BAREMETAL_DATA\...) — never hardcode WinPE X:\Baremetal\...
    if ($path -match '^(?i)volume:') {
        $path = Resolve-BaremetalVolumePath -Path $path -RequireMediaMarker
    }

    if (-not (Test-Path -LiteralPath $path)) {
        throw "Image path not found: $path"
    }

    $method = 'dism'
    $item = Get-Item -LiteralPath $path

    if (-not $PSCmdlet.ShouldProcess($WindowsRoot, "Apply image kind=$kind path=$path")) {
        return [pscustomobject]@{
            Path        = $path
            Index       = $index
            Kind        = $kind
            Method      = $(if ($item.PSIsContainer) { 'copy' } else { 'dism' })
            WindowsRoot = $WindowsRoot
            MarkerFiles = @()
            Applied     = $false
            WhatIf      = $true
        }
    }

    if ($item.PSIsContainer) {
        $method = 'copy'
        Write-BaremetalLog -Level INFO -Message 'Synthetic/dir apply: copying tree into WindowsRoot'
        Copy-Item -Path (Join-Path $path '*') -Destination $WindowsRoot -Recurse -Force
    }
    else {
        $method = 'dism'
        if (-not $DismPath) {
            $dismCmd = Get-Command dism.exe -ErrorAction SilentlyContinue
            $DismPath = if ($dismCmd) { $dismCmd.Source } else { Join-Path $env:SystemRoot 'System32\dism.exe' }
        }
        $applyArgs = @('/Apply-Image', "/ImageFile:$path", "/Index:$index", "/ApplyDir:$WindowsRoot")
        Write-BaremetalLog -Level INFO -Message "DISM Apply-Image kind=$kind index=$index"
        $output = & $DismPath @applyArgs 2>&1
        if ($LASTEXITCODE -ne 0) {
            throw "DISM Apply-Image failed ($LASTEXITCODE): $output"
        }
    }

    $markerDir = Join-Path $WindowsRoot 'Baremetal'
    New-Item -ItemType Directory -Force -Path $markerDir | Out-Null
    $appliedMarker = Join-Path $markerDir 'IMAGE_APPLIED'
    Set-Content -LiteralPath $appliedMarker -Value ("kind={0}`nutc={1}" -f $kind, (Get-Date).ToUniversalTime().ToString('o')) -Encoding UTF8

    $markerFiles = [System.Collections.Generic.List[string]]::new()
    $fixtureMarker = Join-Path $markerDir 'FIXTURE'
    if (Test-Path -LiteralPath $fixtureMarker) {
        $markerFiles.Add($fixtureMarker)
    }
    $markerFiles.Add($appliedMarker)

    return [pscustomobject]@{
        Path        = $path
        Index       = $index
        Kind        = $kind
        Method      = $method
        WindowsRoot = $WindowsRoot
        MarkerFiles = @($markerFiles)
        Applied     = $true
        WhatIf      = $false
    }
}

function New-BaremetalFixtureWimContent {
    <#
    .SYNOPSIS
      Build a tiny folder suitable for DISM /Capture-Image (synthetic fixture).
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Root
    )

    if (Test-Path -LiteralPath $Root) {
        Remove-Item -LiteralPath $Root -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $Root | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $Root 'Baremetal') | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $Root 'Windows\System32') | Out-Null
    Set-Content -LiteralPath (Join-Path $Root 'Baremetal\FIXTURE') -Value 'baremetal-synthetic-fixture' -Encoding UTF8
    Set-Content -LiteralPath (Join-Path $Root 'Baremetal\SYNTHETIC_IMAGE_OK') -Value 'synthetic-image-ok fixture' -Encoding UTF8
    Set-Content -LiteralPath (Join-Path $Root 'Windows\System32\marker.txt') -Value 'synthetic' -Encoding UTF8
    return $Root
}

function New-BaremetalCaptureFixtureWim {
    <#
    .SYNOPSIS
      Capture a synthetic fixture WIM via DISM /Capture-Image (no retail Windows WIM required).
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$OutputPath,

        [string]$SourceRoot,

        [string]$ImageName = 'baremetal-synthetic',

        [string]$DismPath
    )

    $ownsSource = $false
    if ([string]::IsNullOrWhiteSpace($SourceRoot)) {
        $SourceRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('bm-fx-' + [guid]::NewGuid().ToString('n'))
        $ownsSource = $true
    }

    if (-not (Test-Path -LiteralPath $SourceRoot)) {
        $null = New-BaremetalFixtureWimContent -Root $SourceRoot
    }
    elseif (-not (Test-Path -LiteralPath (Join-Path $SourceRoot 'Baremetal\FIXTURE'))) {
        # Ensure expected markers exist without wiping caller content wholesale when only marker missing
        New-Item -ItemType Directory -Force -Path (Join-Path $SourceRoot 'Baremetal') | Out-Null
        Set-Content -LiteralPath (Join-Path $SourceRoot 'Baremetal\FIXTURE') -Value 'baremetal-synthetic-fixture' -Encoding UTF8
    }

    if (-not $DismPath) {
        $dismCmd = Get-Command dism.exe -ErrorAction SilentlyContinue
        $DismPath = if ($dismCmd) { $dismCmd.Source } else { Join-Path $env:SystemRoot 'System32\dism.exe' }
    }
    if (-not (Test-Path -LiteralPath $DismPath)) {
        throw "DISM not found: $DismPath"
    }

    $outDir = Split-Path -Parent $OutputPath
    if ($outDir -and -not (Test-Path -LiteralPath $outDir)) {
        New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    }
    if (Test-Path -LiteralPath $OutputPath) {
        Remove-Item -LiteralPath $OutputPath -Force
    }

    Write-BaremetalLog -Level INFO -Message "DISM Capture-Image synthetic fixture -> $OutputPath"
    $captureArgs = @(
        '/Capture-Image'
        "/ImageFile:$OutputPath"
        "/CaptureDir:$SourceRoot"
        "/Name:$ImageName"
        '/Description:baremetal synthetic fixture (not Windows)'
        '/Compress:fast'
    )
    $output = & $DismPath @captureArgs 2>&1
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        if ($ownsSource -and (Test-Path -LiteralPath $SourceRoot)) {
            Remove-Item -LiteralPath $SourceRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
        throw "DISM Capture-Image failed ($code): $output"
    }

    if ($ownsSource -and (Test-Path -LiteralPath $SourceRoot)) {
        Remove-Item -LiteralPath $SourceRoot -Recurse -Force -ErrorAction SilentlyContinue
    }

    return [pscustomobject]@{
        Path       = $OutputPath
        SourceRoot = $SourceRoot
        ImageName  = $ImageName
        Index      = 1
        Kind       = 'synthetic'
    }
}

# Keep older name as wrapper for callers
function Invoke-BaremetalApplyImage {
    [CmdletBinding(SupportsShouldProcess = $true)]
    param(
        [Parameter(Mandatory)]
        [object]$ImagePlan,
        [Parameter(Mandatory)]
        [string]$WindowsRoot,
        [string]$DismPath
    )
    return Invoke-BaremetalImageApply @PSBoundParameters
}
