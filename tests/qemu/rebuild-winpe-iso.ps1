#Requires -Version 5.1
<#
.SYNOPSIS
  Rebuild out/baremetal-winpe.iso from existing WinPE media using ADK oscdimg UEFI bootdata.

.DESCRIPTION
  Does not remount boot.wim. Uses:
    -bootdata:2#p0,e,betfsboot.com#pEF,e,befisys_noprompt.bin
  so the ISO is dual BIOS+UEFI El Torito (UEFI is what OVMF needs).
#>
[CmdletBinding()]
param(
    [string]$RepoRoot,
    [string]$MediaRoot,
    [string]$IsoPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $RepoRoot) {
    $here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
    $RepoRoot = (Resolve-Path (Join-Path $here '..\..')).Path
}

$tcPath = Join-Path $RepoRoot '.baremetal\toolchain.json'
if (-not (Test-Path -LiteralPath $tcPath)) { throw "Missing $tcPath" }
$tc = Get-Content -LiteralPath $tcPath -Raw -Encoding UTF8 | ConvertFrom-Json
$oscdimg = [string]$tc.paths.oscdimg
if (-not (Test-Path -LiteralPath $oscdimg)) { throw "oscdimg not found: $oscdimg" }

$oscDir = Split-Path -Parent $oscdimg
$etfs = Join-Path $oscDir 'etfsboot.com'
$efisys = Join-Path $oscDir 'efisys_noprompt.bin'
if (-not (Test-Path -LiteralPath $etfs)) { throw "Missing $etfs" }
if (-not (Test-Path -LiteralPath $efisys)) { throw "Missing $efisys" }

if (-not $MediaRoot) {
    foreach ($c in @(
            (Join-Path $RepoRoot 'out\winpe-working\media')
            (Join-Path $RepoRoot 'out\winpe-work\media')
        )) {
        if (Test-Path -LiteralPath (Join-Path $c 'sources\boot.wim')) { $MediaRoot = $c; break }
    }
}
if (-not $MediaRoot) { throw 'WinPE media root not found. Run winpe/build-winpe.ps1 first.' }
if (-not $IsoPath) { $IsoPath = Join-Path $RepoRoot 'out\baremetal-winpe.iso' }

$outDir = Split-Path -Parent $IsoPath
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$staging = Join-Path $outDir ('baremetal-winpe.oscdimg-{0}.iso' -f [guid]::NewGuid().ToString('N').Substring(0, 8))

# ADK dual-boot El Torito: BIOS (p0) + UEFI (pEF)
$bootdata = '2#p0,e,b"{0}"#pEF,e,b"{1}"' -f $etfs, $efisys
Write-Host "[oscdimg] Media=$MediaRoot"
Write-Host "[oscdimg] etfs=$etfs"
Write-Host "[oscdimg] efisys=$efisys"
Write-Host "[oscdimg] bootdata=$bootdata"
Write-Host "[oscdimg] Out=$staging"

& $oscdimg -m -o -u2 -udfver102 "-bootdata:$bootdata" $MediaRoot $staging
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $staging)) {
    throw "oscdimg failed (exit $LASTEXITCODE)"
}

try {
    if (Test-Path -LiteralPath $IsoPath) { Remove-Item -LiteralPath $IsoPath -Force }
    Move-Item -LiteralPath $staging -Destination $IsoPath -Force
}
catch {
    Write-Warning "Could not replace $IsoPath ($_); leaving staging at $staging"
    $IsoPath = $staging
}

$item = Get-Item -LiteralPath $IsoPath
Write-Host "[oscdimg] OK: $($item.FullName) ($([Math]::Round($item.Length/1MB,1)) MiB)"
