#Requires -Version 5.1
<#
.SYNOPSIS
  baremetal engine module — Wave 1 contracts.
#>

Set-StrictMode -Version Latest
$script:BaremetalModuleRoot = $PSScriptRoot
$script:BaremetalEngineVersion = '0.1.0'
$script:BaremetalStateSchemaVersion = 1
$script:BaremetalYamlDotNetLoaded = $false

# Dot-source library + private helpers (order matters for helpers that call each other)
. (Join-Path $PSScriptRoot 'lib\yaml\ConvertFrom-BaremetalYaml.ps1')

$privateRoots = @(
    'Private\Types'
    'Private\Validation'
    'Private\Templating'
    'Private\Logging'
    'Private\Events'
    'Private\Hardware'
    'Private\State'
    'Private\Secrets'
    'Private\Disk'
    'Private\Image'
    'Private\Boot'
    'Private\Unattend'
    'Private\PostProvision'
    'Private\Cleanup'
)

foreach ($rel in $privateRoots) {
    $dir = Join-Path $PSScriptRoot $rel
    if (-not (Test-Path -LiteralPath $dir)) { continue }
    Get-ChildItem -LiteralPath $dir -Filter '*.ps1' -File -ErrorAction SilentlyContinue |
        Sort-Object Name |
        ForEach-Object { . $_.FullName }
}

Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Public') -Filter '*.ps1' -File -ErrorAction SilentlyContinue |
    Sort-Object Name |
    ForEach-Object { . $_.FullName }

# Public surface
Export-ModuleMember -Function @(
    'Resolve-BaremetalProfile'
    'New-BaremetalProvisionPlan'
    'Invoke-BaremetalDiskStage'
    'Invoke-BaremetalImageStage'
    'Invoke-BaremetalUnattendStage'
    'Invoke-BaremetalPostProvisionHandoff'
    'Invoke-BaremetalBootStage'
    'Invoke-BaremetalCleanupStage'
    'Invoke-BaremetalProvision'
    'Get-BaremetalStatePaths'
    'New-BaremetalStateObject'
    'Save-BaremetalState'
    'Load-BaremetalState'
    'Write-BaremetalSecretSink'
    'Test-BaremetalProfileSchema'
    'ConvertFrom-BaremetalYaml'
    'New-BaremetalTestVhd'
    'Remove-BaremetalTestVhd'
    'New-BaremetalFixtureWimContent'
    'New-BaremetalCaptureFixtureWim'
    'Invoke-BaremetalImageApply'
    'Resolve-BaremetalVolumePath'
    'Find-BaremetalVolumeRoot'
    'Invoke-BaremetalBootConfigure'
    'New-BaremetalUnattendXml'
    'Invoke-BaremetalUnattendGenerate'
    'Select-BaremetalTargetDisk'
    'Confirm-BaremetalDiskErase'
    'Get-BaremetalDiskInventory'
    'Invoke-BaremetalEfiSingleLayout'
    'New-BaremetalEfiSingleDiskpartScript'
    'Invoke-BaremetalApplyImage'
)
