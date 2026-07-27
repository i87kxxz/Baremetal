#Requires -Version 5.1
# Surgical patch: set qemu-smoke bus_type to 'any' inside boot.wim (needs admin).
param(
    [string]$RepoRoot,
    [switch]$SkipElevate
)
$ErrorActionPreference = 'Stop'
if (-not $RepoRoot) {
    $here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
    $RepoRoot = (Resolve-Path (Join-Path $here '..\..')).Path
}
function Test-IsAdmin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    return ([Security.Principal.WindowsPrincipal]::new($id)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}
if (-not $SkipElevate -and -not (Test-IsAdmin)) {
    $p = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -Verb RunAs -Wait -PassThru -ArgumentList @(
        '-NoProfile','-ExecutionPolicy','Bypass','-File',$PSCommandPath,'-RepoRoot',$RepoRoot,'-SkipElevate'
    )
    if ($null -eq $p) { throw 'Elevation cancelled' }
    exit $p.ExitCode
}
if (-not (Test-IsAdmin)) { throw 'Admin required' }

$tc = Get-Content (Join-Path $RepoRoot '.baremetal\toolchain.json') -Raw | ConvertFrom-Json
$dism = [string]$tc.paths.dism
if (-not $dism) { $dism = "$env:SystemRoot\System32\dism.exe" }

$wim = Join-Path $RepoRoot 'out\winpe-working\media\sources\boot.wim'
if (-not (Test-Path $wim)) { $wim = Join-Path $RepoRoot 'out\winpe-work\media\sources\boot.wim' }
$mount = Join-Path $RepoRoot 'out\qemu-smoke\wim-mount'
New-Item -ItemType Directory -Force -Path $mount | Out-Null
try { & $dism /Unmount-Image /MountDir:$mount /Discard 2>$null | Out-Null } catch {}

Write-Host "[patch] Mounting $wim"
& $dism /Mount-Image /ImageFile:$wim /Index:1 /MountDir:$mount
if ($LASTEXITCODE -ne 0) { throw "Mount failed $LASTEXITCODE" }

try {
    $profile = Join-Path $mount 'Baremetal\profiles\qemu-smoke.yaml'
    if (-not (Test-Path $profile)) { throw "Missing $profile" }
    $yaml = Get-Content $profile -Raw -Encoding UTF8
    $yaml2 = [regex]::Replace($yaml, '(?m)^(\s*bus_type:\s*).+$', '${1}any')
    Set-Content -LiteralPath $profile -Value $yaml2.TrimEnd() -Encoding UTF8
    Write-Host "[patch] Updated bus_type in $profile"
    Write-Host (Get-Content $profile -Raw)

    # Also refresh startnet COM1 echoes if present
    $startnetSrc = Join-Path $RepoRoot 'winpe\startnet.cmd'
    if (Test-Path $startnetSrc) {
        Copy-Item $startnetSrc (Join-Path $mount 'Windows\System32\startnet.cmd') -Force
    }
    $runSrc = Join-Path $RepoRoot 'winpe\overlay\run-baremetal.ps1'
    if (Test-Path $runSrc) {
        Copy-Item $runSrc (Join-Path $mount 'Baremetal\run-baremetal.ps1') -Force
    }

    Write-Host '[patch] Committing WIM'
    & $dism /Unmount-Image /MountDir:$mount /Commit
    if ($LASTEXITCODE -ne 0) { throw "Commit failed $LASTEXITCODE" }
}
catch {
    try { & $dism /Unmount-Image /MountDir:$mount /Discard | Out-Null } catch {}
    throw
}
Write-Host '[patch] OK'
exit 0
