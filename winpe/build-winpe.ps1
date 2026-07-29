#Requires -Version 5.1
<#
.SYNOPSIS
  Build out/baremetal-winpe.iso from ADK WinPE (copype + optional components + overlay).

.DESCRIPTION
  Reads absolute tool paths from .baremetal/toolchain.json (never PATH).
  Stages a working tree at out/winpe-working via copype, injects WinPE optional
  components into boot.wim with DISM, overlays engine/profiles/schemas/startnet,
  then finalizes with MakeWinPEMedia /ISO.

.NOTES
  Rebuild (elevated PowerShell recommended; script self-elevates when possible):

    # 1) Ensure ADK + WinPE add-on paths are discovered
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\bootstrap-deps.ps1

    # 2) Build ISO (DISM mount requires Administrator)
    powershell -NoProfile -ExecutionPolicy Bypass -File .\winpe\build-winpe.ps1

  Output:
    out\baremetal-winpe.iso
    out\winpe-working\   (working media; safe to delete; under gitignored out/)

  Do not commit WIMs or the ISO.
#>
[CmdletBinding()]
param(
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path,
    [string]$WorkRoot,
    [string]$IsoPath,
    [ValidateSet('amd64', 'x86', 'arm64')]
    [string]$Arch = 'amd64',
    [switch]$SkipElevate
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Write-WinPeInfo([string]$Message) {
    Write-Host "[winpe] $Message"
}

function Test-IsAdministrator {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    $p = New-Object Security.Principal.WindowsPrincipal($id)
    return $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Request-Elevation {
    param([string]$ScriptPath, [string[]]$ForwardArgs)
    Write-WinPeInfo 'Not elevated; re-launching with Administrator privileges (UAC)...'
    $argList = @(
        '-NoProfile'
        '-ExecutionPolicy', 'Bypass'
        '-File', $ScriptPath
        '-SkipElevate'
    ) + $ForwardArgs
    $p = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') `
        -Verb RunAs `
        -ArgumentList $argList `
        -Wait `
        -PassThru
    if ($null -eq $p) {
        throw 'Elevation was cancelled or failed. Re-run build-winpe.ps1 from an elevated PowerShell.'
    }
    exit $p.ExitCode
}

function Get-Toolchain {
    param([string]$Root)
    $path = Join-Path $Root '.baremetal\toolchain.json'
    if (-not (Test-Path -LiteralPath $path)) {
        $bootstrap = Join-Path $Root 'scripts\bootstrap-deps.ps1'
        if (-not (Test-Path -LiteralPath $bootstrap)) {
            throw "Missing $path and bootstrap script $bootstrap."
        }
        Write-WinPeInfo 'toolchain.json missing; running scripts/bootstrap-deps.ps1'
        & $bootstrap
        if (-not (Test-Path -LiteralPath $path)) {
            throw "bootstrap-deps.ps1 did not produce $path"
        }
    }
    return (Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json)
}

function Invoke-CmdScript {
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [Parameter(Mandatory)][string[]]$Arguments,
        [string]$WorkingDirectory,
        [string]$AdkRoot,
        [string]$OscdimgPath
    )
    if (-not (Test-Path -LiteralPath $FilePath)) {
        throw "Tool not found: $FilePath"
    }
    # MakeWinPEMedia/copype need ADK env (oscdimg on PATH). Load DandISetEnv, then call with quoted full paths.
    $quotedTool = '"' + $FilePath + '"'
    $quotedArgs = foreach ($a in $Arguments) { '"' + $a + '"' }
    $parts = New-Object System.Collections.Generic.List[string]
    if ($AdkRoot) {
        $setEnv = Join-Path $AdkRoot 'Deployment Tools\DandISetEnv.bat'
        if (Test-Path -LiteralPath $setEnv) {
            [void]$parts.Add('call "' + $setEnv + '"')
        }
    }
    if ($OscdimgPath -and (Test-Path -LiteralPath $OscdimgPath)) {
        $oscDir = Split-Path -Parent $OscdimgPath
        [void]$parts.Add('set "PATH=' + $oscDir + ';%PATH%"')
    }
    [void]$parts.Add("call $quotedTool $($quotedArgs -join ' ')")
    $line = ($parts -join ' & ') + ' & exit /b %ERRORLEVEL%'
    $psi = @{
        FilePath     = (Join-Path $env:SystemRoot 'System32\cmd.exe')
        ArgumentList = @('/d', '/c', $line)
        Wait         = $true
        PassThru     = $true
        NoNewWindow  = $true
    }
    if ($WorkingDirectory) { $psi['WorkingDirectory'] = $WorkingDirectory }
    $p = Start-Process @psi
    return [int]$p.ExitCode
}

function Invoke-Dism {
    param(
        [Parameter(Mandatory)][string]$DismPath,
        [Parameter(Mandatory)][string[]]$DismArgs
    )
    Write-WinPeInfo ("DISM " + ($DismArgs -join ' '))
    & $DismPath @DismArgs
    if ($LASTEXITCODE -ne 0) {
        throw "DISM failed (exit $LASTEXITCODE): $($DismArgs -join ' ')"
    }
}

function Find-WinPeOcFolder {
    param(
        [Parameter(Mandatory)][string]$AdkRoot,
        [Parameter(Mandatory)][string]$Architecture
    )
    $candidates = @(
        (Join-Path $AdkRoot "Windows Preinstallation Environment\$Architecture\WinPE_OCs")
        (Join-Path $AdkRoot "Windows Preinstallation Environment\WinPE_OCs\$Architecture")
    )
    foreach ($c in $candidates) {
        if (Test-Path -LiteralPath $c) { return (Resolve-Path -LiteralPath $c).Path }
    }
    throw "WinPE optional component folder not found under ADK root: $AdkRoot (arch=$Architecture)"
}

function Add-WinPeOptionalComponents {
    param(
        [Parameter(Mandatory)][string]$DismPath,
        [Parameter(Mandatory)][string]$MountDir,
        [Parameter(Mandatory)][string]$OcFolder
    )
    $packageNames = @(
        'WinPE-WMI'
        'WinPE-NetFx'
        'WinPE-Scripting'
        'WinPE-PowerShell'
        'WinPE-StorageWMI'
        'WinPE-DismCmdlets'
    )
    $injected = New-Object System.Collections.Generic.List[string]
    foreach ($name in $packageNames) {
        $cab = Join-Path $OcFolder "$name.cab"
        if (-not (Test-Path -LiteralPath $cab)) {
            throw "Required WinPE OC missing: $cab"
        }
        Invoke-Dism -DismPath $DismPath -DismArgs @(
            ('/Image:{0}' -f $MountDir)
            '/Add-Package'
            ('/PackagePath:{0}' -f $cab)
        )
        [void]$injected.Add($name)

        $lang = Join-Path $OcFolder ("en-us\{0}_en-us.cab" -f $name)
        if (Test-Path -LiteralPath $lang) {
            Invoke-Dism -DismPath $DismPath -DismArgs @(
                ('/Image:{0}' -f $MountDir)
                '/Add-Package'
                ('/PackagePath:{0}' -f $lang)
            )
            [void]$injected.Add("${name}_en-us")
        }
    }
    return @($injected)
}

function Copy-BaremetalOverlay {
    param(
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$DestBaremetal,
        [Parameter(Mandatory)][string]$MountDir
    )
    New-Item -ItemType Directory -Force -Path $DestBaremetal | Out-Null

    $engineSrc = Join-Path $Root 'engine'
    $engineDst = Join-Path $DestBaremetal 'engine'
    if (Test-Path -LiteralPath $engineDst) { Remove-Item -LiteralPath $engineDst -Recurse -Force }
    Copy-Item -LiteralPath $engineSrc -Destination $engineDst -Recurse -Force

    $schemaDir = Join-Path $DestBaremetal 'schemas'
    New-Item -ItemType Directory -Force -Path $schemaDir | Out-Null
    Copy-Item -LiteralPath (Join-Path $Root 'schemas\profile.schema.json') -Destination (Join-Path $schemaDir 'profile.schema.json') -Force

    $profilesDst = Join-Path $DestBaremetal 'profiles'
    New-Item -ItemType Directory -Force -Path $profilesDst | Out-Null
    Get-ChildItem -LiteralPath (Join-Path $Root 'profiles') -Filter '*.yaml' -File -ErrorAction SilentlyContinue |
        ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $profilesDst $_.Name) -Force }

    $notices = Join-Path $Root 'THIRD_PARTY_NOTICES.md'
    if (Test-Path -LiteralPath $notices) {
        Copy-Item -LiteralPath $notices -Destination (Join-Path $DestBaremetal 'THIRD_PARTY_NOTICES.md') -Force
    }

    $overlayRoot = Join-Path $Root 'winpe\overlay'
    if (Test-Path -LiteralPath $overlayRoot) {
        Get-ChildItem -LiteralPath $overlayRoot -Force | Where-Object { $_.Name -ne '.gitkeep' } | ForEach-Object {
            $dst = Join-Path $DestBaremetal $_.Name
            if ($_.PSIsContainer -and (Test-Path -LiteralPath $dst)) {
                # Merge into existing directory (avoid nested profiles/profiles)
                Get-ChildItem -LiteralPath $_.FullName -Force | ForEach-Object {
                    Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $dst $_.Name) -Recurse -Force
                }
            }
            else {
                Copy-Item -LiteralPath $_.FullName -Destination $dst -Recurse -Force
            }
        }
    }

    # Prefer synthetic WIM (out/images/demo.wim) when present; else overlay synthetic-root.
    $imagesDir = Join-Path $DestBaremetal 'images'
    New-Item -ItemType Directory -Force -Path $imagesDir | Out-Null
    $demoWimHost = Join-Path $Root 'out\images\demo.wim'
    $demoWimGuest = Join-Path $imagesDir 'demo.wim'
    $imageGuestPath = 'X:\Baremetal\images\synthetic-root'
    if (-not (Test-Path -LiteralPath $demoWimHost)) {
        $fx = Join-Path $Root 'tests\qemu\create-fixture-wim.ps1'
        if (Test-Path -LiteralPath $fx) {
            Write-WinPeInfo 'Creating synthetic fixture WIM (DISM Capture-Image; may need elevation)...'
            try { & $fx -OutputPath $demoWimHost } catch {
                Write-WinPeInfo ("Fixture WIM capture skipped: " + $_)
            }
        }
    }
    if (Test-Path -LiteralPath $demoWimHost) {
        Copy-Item -LiteralPath $demoWimHost -Destination $demoWimGuest -Force
        $imageGuestPath = 'X:\Baremetal\images\demo.wim'
        Write-WinPeInfo "Baked synthetic WIM -> $demoWimGuest"
    }
    elseif (-not (Test-Path -LiteralPath (Join-Path $imagesDir 'synthetic-root'))) {
        $synth = Join-Path $Root 'tests\fixtures\synthetic-root'
        if (Test-Path -LiteralPath $synth) {
            Copy-Item -LiteralPath $synth -Destination (Join-Path $imagesDir 'synthetic-root') -Recurse -Force
        }
    }
    $qemuSmoke = Join-Path $DestBaremetal 'profiles\qemu-smoke.yaml'
    if (Test-Path -LiteralPath $qemuSmoke) {
        $yaml = Get-Content -LiteralPath $qemuSmoke -Raw -Encoding UTF8
        $yaml = [regex]::Replace($yaml, '(?m)^(\s*path:\s*).+$', ('${1}' + $imageGuestPath))
        Set-Content -LiteralPath $qemuSmoke -Value $yaml.TrimEnd() -Encoding UTF8
        Write-WinPeInfo "qemu-smoke image path: $imageGuestPath"
        # Opt-in COM1 for QEMU -serial capture (real hardware must not probe COM1).
        Set-Content -LiteralPath (Join-Path $DestBaremetal 'ENABLE_COM1') -Value 'qemu-serial' -Encoding ASCII
        Write-WinPeInfo 'Wrote X:\Baremetal\ENABLE_COM1 for QEMU serial logging'
    }

    $entry = Join-Path $DestBaremetal 'run-baremetal.ps1'
    if (-not (Test-Path -LiteralPath $entry)) {
        throw "Missing WinPE entry script after overlay copy: $entry (expected winpe/overlay/run-baremetal.ps1)"
    }

    $startnetSrc = Join-Path $Root 'winpe\startnet.cmd'
    if (-not (Test-Path -LiteralPath $startnetSrc)) {
        throw "Missing $startnetSrc"
    }
    $startnetDst = Join-Path $MountDir 'Windows\System32\startnet.cmd'
    Copy-Item -LiteralPath $startnetSrc -Destination $startnetDst -Force
}

# --- main ---

$forward = @()
if ($PSBoundParameters.ContainsKey('RepoRoot')) { $forward += @('-RepoRoot', $RepoRoot) }
if ($PSBoundParameters.ContainsKey('WorkRoot') -and $WorkRoot) { $forward += @('-WorkRoot', $WorkRoot) }
if ($PSBoundParameters.ContainsKey('IsoPath') -and $IsoPath) { $forward += @('-IsoPath', $IsoPath) }
if ($PSBoundParameters.ContainsKey('Arch')) { $forward += @('-Arch', $Arch) }

if (-not $SkipElevate -and -not (Test-IsAdministrator)) {
    Request-Elevation -ScriptPath $PSCommandPath -ForwardArgs $forward
}

if (-not (Test-IsAdministrator)) {
    throw 'Administrator elevation is required for DISM image mount. Open an elevated PowerShell and re-run winpe\build-winpe.ps1.'
}

$RepoRoot = (Resolve-Path -LiteralPath $RepoRoot).Path
$tc = Get-Toolchain -Root $RepoRoot

$copype = [string]$tc.paths.copype
$makeMedia = [string]$tc.paths.MakeWinPEMedia
$dism = [string]$tc.paths.dism
$oscdimg = [string]$tc.paths.oscdimg
if ([string]::IsNullOrWhiteSpace($dism)) {
    $dism = Join-Path $env:SystemRoot 'System32\dism.exe'
}
$adkRoot = [string]$tc.adkRoot

foreach ($tool in @(@{n='copype';p=$copype}, @{n='MakeWinPEMedia';p=$makeMedia}, @{n='dism';p=$dism})) {
    if (-not (Test-Path -LiteralPath $tool.p)) {
        throw ("toolchain path missing for {0}: {1} - run scripts/bootstrap-deps.ps1" -f $tool.n, $tool.p)
    }
}

if (-not $WorkRoot) { $WorkRoot = Join-Path $RepoRoot 'out\winpe-working' }
if (-not $IsoPath) { $IsoPath = Join-Path $RepoRoot 'out\baremetal-winpe.iso' }

$outDir = Split-Path -Parent $IsoPath
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

if (Test-Path -LiteralPath $WorkRoot) {
    Write-WinPeInfo "Cleaning $WorkRoot"
    $staleMount = Join-Path $WorkRoot 'mount'
    if (Test-Path -LiteralPath $staleMount) {
        try { & $dism /Unmount-Image /MountDir:$staleMount /Discard 2>&1 | Out-Null } catch { }
    }
    Remove-Item -LiteralPath $WorkRoot -Recurse -Force -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $WorkRoot) {
        throw "Could not remove working directory: $WorkRoot (close handles / unmount and retry)"
    }
}

Write-WinPeInfo "copype $Arch -> $WorkRoot"
$copypeExit = Invoke-CmdScript -FilePath $copype -Arguments @($Arch, $WorkRoot) -AdkRoot $adkRoot -OscdimgPath $oscdimg
if ($copypeExit -ne 0) {
    throw "copype failed with exit $copypeExit (path=$copype)"
}

$mount = Join-Path $WorkRoot 'mount'
$bootWim = Join-Path $WorkRoot 'media\sources\boot.wim'
if (-not (Test-Path -LiteralPath $bootWim)) {
    throw "boot.wim missing after copype: $bootWim"
}
New-Item -ItemType Directory -Force -Path $mount | Out-Null

$ocFolder = Find-WinPeOcFolder -AdkRoot $adkRoot -Architecture $Arch
Write-WinPeInfo "WinPE OC folder: $ocFolder"

$injected = @()
try {
    Write-WinPeInfo 'Mounting boot.wim'
    Invoke-Dism -DismPath $dism -DismArgs @(
        '/Mount-Image'
        "/ImageFile:$bootWim"
        '/Index:1'
        "/MountDir:$mount"
    )

    $injected = Add-WinPeOptionalComponents -DismPath $dism -MountDir $mount -OcFolder $ocFolder
    Write-WinPeInfo ("Injected: " + ($injected -join ', '))

    $payload = Join-Path $mount 'Baremetal'
    Copy-BaremetalOverlay -Root $RepoRoot -DestBaremetal $payload -MountDir $mount

    $mediaBaremetal = Join-Path $WorkRoot 'media\Baremetal'
    if (Test-Path -LiteralPath $mediaBaremetal) { Remove-Item -LiteralPath $mediaBaremetal -Recurse -Force }
    Copy-Item -LiteralPath $payload -Destination $mediaBaremetal -Recurse -Force

    Write-WinPeInfo 'Committing boot.wim'
    Invoke-Dism -DismPath $dism -DismArgs @(
        '/Unmount-Image'
        "/MountDir:$mount"
        '/Commit'
    )
}
catch {
    Write-WinPeInfo 'Error during customization; discarding mount'
    try { & $dism /Unmount-Image /MountDir:$mount /Discard 2>&1 | Out-Null } catch { }
    throw
}

$isoStaging = Join-Path $outDir ('baremetal-winpe.staging-{0}.iso' -f [guid]::NewGuid().ToString('N').Substring(0, 8))
Write-WinPeInfo "MakeWinPEMedia /ISO -> $isoStaging (then publish to $IsoPath)"
# Argument order for force: MakeWinPEMedia /ISO /f <workdir> <iso>
$makeExit = Invoke-CmdScript -FilePath $makeMedia -Arguments @('/ISO', '/f', $WorkRoot, $isoStaging) -AdkRoot $adkRoot -OscdimgPath $oscdimg
if ($makeExit -ne 0 -or -not (Test-Path -LiteralPath $isoStaging)) {
    throw "MakeWinPEMedia failed (exit $makeExit) or staging ISO missing: $isoStaging"
}

# Publish: replace destination; if locked (e.g. QEMU), keep staging path and fail clearly after copy attempt.
try {
    if (Test-Path -LiteralPath $IsoPath) {
        Remove-Item -LiteralPath $IsoPath -Force -ErrorAction Stop
    }
    Move-Item -LiteralPath $isoStaging -Destination $IsoPath -Force
}
catch {
    Write-WinPeInfo ("Could not replace locked ISO at {0}: {1}" -f $IsoPath, $_.Exception.Message)
    Write-WinPeInfo ("Staging ISO left at: $isoStaging")
    # Prefer succeeding with a usable ISO path for callers
    $IsoPath = $isoStaging
}

$isoItem = Get-Item -LiteralPath $IsoPath
if ($isoItem.Length -lt 10MB) {
    throw ("ISO looks too small ({0} bytes): {1}" -f $isoItem.Length, $IsoPath)
}

Write-WinPeInfo "OK: $($isoItem.FullName)"
Write-WinPeInfo (("Size: {0:N0} bytes ({1:N2} MiB)" -f $isoItem.Length, ($isoItem.Length / 1MB)))
Write-WinPeInfo ("Components: " + ($injected -join ', '))

$summary = [ordered]@{
    isoPath    = $isoItem.FullName
    sizeBytes  = $isoItem.Length
    arch       = $Arch
    components = @($injected)
    workRoot   = $WorkRoot
    builtAtUtc = (Get-Date).ToUniversalTime().ToString('o')
}
$summaryPath = Join-Path $outDir 'baremetal-winpe.build.json'
($summary | ConvertTo-Json -Depth 5) | Set-Content -LiteralPath $summaryPath -Encoding UTF8
Write-WinPeInfo "Summary: $summaryPath"