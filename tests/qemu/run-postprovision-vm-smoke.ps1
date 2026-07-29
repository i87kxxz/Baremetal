#Requires -Version 5.1
<#
.SYNOPSIS
  Dedicated v0.4 first-sign-in VM smoke preparation and evidence verifier.

.DESCRIPTION
  This is intentionally separate from run-qemu-smoke.ps1. It requires a real,
  already-provisioned Windows VM disk mounted at -WindowsRoot and uses the mock
  provider, so it never installs real software. Interactive sign-in is manual:
  do not put a local-admin password or AutoLogon data into smoke fixtures.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$WindowsRoot,
    [string]$Administrator = 'BMAdmin',
    [switch]$VerifyOnly,
    [string]$RepoRoot
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $RepoRoot) { $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path }
Import-Module (Join-Path $RepoRoot 'engine\Baremetal.psd1') -Force

$outRoot = Join-Path $RepoRoot 'out\postprovision-vm-smoke'
New-Item -ItemType Directory -Force -Path $outRoot | Out-Null
$stageRoot = Join-Path $WindowsRoot 'ProgramData\Baremetal\PostProvision'
$marker = Join-Path $stageRoot 'POSTPROVISION_OK'
$state = Join-Path $stageRoot 'post-provision-state.json'
$log = Join-Path $stageRoot 'post-provision.log'
$taskFile = Join-Path $WindowsRoot 'Windows\System32\Tasks\Baremetal Post-Provision'

if ($VerifyOnly) {
    $ok = (Test-Path -LiteralPath $marker) -and (Test-Path -LiteralPath $state) -and (Test-Path -LiteralPath $log) -and -not (Test-Path -LiteralPath $taskFile)
    $result = [ordered]@{
        WinPeSmoke = 'Separate: require PROVISION_OK from run-qemu-smoke.ps1'
        ProvisionSmoke = 'Separate: BYO Windows VM must have completed setup'
        PostProvisionFirstSignInSmoke = if ($ok) { 'POSTPROVISION_OK' } else { 'INCOMPLETE' }
        Marker = $marker
        State = $state
        Log = $log
        ScheduledTaskRemoved = -not (Test-Path -LiteralPath $taskFile)
    }
    $result | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $outRoot 'result.json') -Encoding UTF8
    if (-not $ok) { throw "POSTPROVISION first-sign-in evidence is incomplete. See docs\POSTPROVISION_VM_SMOKE.md" }
    Write-Host 'POSTPROVISION_OK'
    exit 0
}

if (-not (Test-Path -LiteralPath $WindowsRoot -PathType Container)) { throw "WindowsRoot is not a mounted Windows installation: $WindowsRoot" }
$runnerOut = Join-Path $outRoot 'runner'
dotnet publish (Join-Path $RepoRoot 'src\Baremetal.PostProvision\Baremetal.PostProvision.csproj') --no-restore -o $runnerOut | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'PostProvision publish failed.' }

$config = [ordered]@{
    schemaVersion = 1
    providerId = 'mock'
    applicationIds = @('git')
    packageRetryCount = 0
    maxLaunches = 3
    statePath = 'C:\ProgramData\Baremetal\PostProvision\post-provision-state.json'
    logPath = 'C:\ProgramData\Baremetal\PostProvision\post-provision.log'
    completionMarkerPath = 'C:\ProgramData\Baremetal\PostProvision\POSTPROVISION_OK'
    taskName = 'Baremetal Post-Provision'
}
$configPath = Join-Path $outRoot 'post-provision.mock.json'
$config | ConvertTo-Json | Set-Content -LiteralPath $configPath -Encoding UTF8

$handoff = Invoke-BaremetalPostProvisionHandoff -WindowsRoot $WindowsRoot -SourceRoot $runnerOut -ConfigurationPath $configPath -Administrator $Administrator
if (-not $handoff.Succeeded) { throw "PostProvision staging failed: $($handoff.Error)" }
if (-not (Test-Path -LiteralPath (Join-Path $stageRoot 'Baremetal.PostProvision.exe'))) { throw 'Runner was not staged.' }
if (-not (Test-Path -LiteralPath (Join-Path $stageRoot 'post-provision.json'))) { throw 'Configuration was not staged.' }
if (-not (Test-Path -LiteralPath $handoff.RegistrationScript)) { throw 'One-time task registration helper was not staged.' }

[ordered]@{
    WinPeSmoke = 'Separate: PROVISION_OK is owned by run-qemu-smoke.ps1'
    ProvisionSmoke = 'Prepared Windows disk required'
    PostProvisionFirstSignInSmoke = 'PENDING_MANUAL_SIGNIN'
    Administrator = '.\' + $Administrator
    MockProvider = $true
    Runner = Join-Path $stageRoot 'Baremetal.PostProvision.exe'
    Configuration = Join-Path $stageRoot 'post-provision.json'
    ExpectedMarker = $marker
    RegistrationScript = $handoff.RegistrationScript
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $outRoot 'prepared.json') -Encoding UTF8
Write-Host 'POSTPROVISION_VM_PREPARED'
Write-Host 'Manual first-sign-in validation is required; see docs\POSTPROVISION_VM_SMOKE.md.'
