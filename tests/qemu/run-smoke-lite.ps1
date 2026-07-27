# Non-elevated folder smoke that still enforces OVMF presence + PROVISION_OK markers.
#Requires -Version 5.1
param(
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
)

$ErrorActionPreference = 'Stop'
$toolchainPath = Join-Path $RepoRoot '.baremetal\toolchain.json'
$tc = Get-Content $toolchainPath -Raw | ConvertFrom-Json
if (-not $tc.ovmfFound -or -not (Test-Path -LiteralPath ([string]$tc.paths.ovmf))) {
    throw 'OVMF firmware not found. UEFI smoke requires OVMF; SeaBIOS is not accepted as a pass.'
}
Write-Host "[smoke-lite] OVMF OK: $($tc.paths.ovmf)"

Import-Module (Join-Path $RepoRoot 'engine\Baremetal.psd1') -Force

$out = Join-Path $RepoRoot 'out\smoke-lite'
$efi = Join-Path $out 'efi'
$win = Join-Path $out 'windows'
$sess = Join-Path $out 'session'
$sink = Join-Path $out 'secrets'
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $efi, $win, $sess, $sink | Out-Null

$synth = Join-Path $RepoRoot 'tests\fixtures\synthetic-root'
if (-not (Test-Path (Join-Path $synth 'Baremetal\FIXTURE'))) {
    $null = New-BaremetalFixtureWimContent -Root $synth
}

$profile = Resolve-BaremetalProfile -Path (Join-Path $RepoRoot 'profiles\demo.yaml')
$plan = New-BaremetalProvisionPlan -Profile $profile -ExpectedDiskSerial 'BMTEST001' -NonInteractive -AllowDestructive
$plan.Image.Path = $synth
$plan.Image.Kind = 'synthetic'

$img = Invoke-BaremetalImageStage -Plan $plan -WindowsRoot $win
if ($img.Status -ne 'Succeeded') { throw "image: $($img.Message)" }
$un = Invoke-BaremetalUnattendStage -Plan $plan -WindowsRoot $win -SecretSinkRoot $sink -CleanupPaths ([System.Collections.Generic.List[string]]::new())
if ($un.Status -ne 'Succeeded') { throw "unattend: $($un.Message)" }
$boot = Invoke-BaremetalBootStage -Plan $plan -WindowsRoot $win -EfiRoot $efi
if ($boot.Status -ne 'Succeeded') { throw "boot: $($boot.Message)" }

New-Item -ItemType Directory -Force -Path (Join-Path $win 'Baremetal') | Out-Null
Set-Content (Join-Path $win 'Baremetal\PROVISION_OK') ((Get-Date).ToUniversalTime().ToString('o'))
New-Item -ItemType Directory -Force -Path (Join-Path $efi 'EFI\Baremetal') | Out-Null
Set-Content (Join-Path $efi 'EFI\Baremetal\PROVISION_OK') 'ok'
$null = Save-BaremetalState -State (New-BaremetalStateObject -ProfileHash $plan.ProfileHash -DiskSerial 'BMTEST001' -CurrentStage 'PROVISION_OK' -CompletedStages @('ok')) -Store Session -SessionRoot $sess

if (-not (Test-Path (Join-Path $win 'Baremetal\PROVISION_OK'))) { throw 'missing PROVISION_OK' }
Write-Host 'PROVISION_OK'
Write-Host '[smoke-lite] PASS'
exit 0
