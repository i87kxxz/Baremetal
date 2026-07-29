#Requires -Version 5.1
<#
.SYNOPSIS
  Studio / host wrapper for Invoke-BaremetalProvision with optional JSONL events.

.DESCRIPTION
  Imports the engine module and forwards safe parameters only.
  NEVER accepts a password (or other secret) as a CLI argument.

.PARAMETER Profile
  Path to a profile YAML file.

.PARAMETER WhatIf
  Dry-run via common -WhatIf (SupportsShouldProcess); ordered operations only.

.PARAMETER PlanOut
  Optional path to write plan JSON.

.PARAMETER EmitJsonEvents
  Emit JSON Lines progress events to stdout (schemaVersion=1).

.PARAMETER ExpectedDiskSerial
  Optional expected target disk serial.

.PARAMETER NonInteractive
  Non-interactive mode (valid for WhatIf / Studio dry-runs).
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory)]
    [string]$Profile,

    # -WhatIf comes from SupportsShouldProcess / $WhatIfPreference (do not redeclare).

    [string]$PlanOut,

    [switch]$EmitJsonEvents,

    [string]$ExpectedDiskSerial,

    [switch]$NonInteractive
)

$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $RepoRoot 'engine\Baremetal.psd1') -Force

$provisionParams = @{
    Profile = $Profile
}

if ($WhatIfPreference) {
    $provisionParams['WhatIf'] = $true
}
if (-not [string]::IsNullOrWhiteSpace($PlanOut)) {
    $provisionParams['PlanOut'] = $PlanOut
}
if ($EmitJsonEvents) {
    $provisionParams['EmitJsonEvents'] = $true
}
if (-not [string]::IsNullOrWhiteSpace($ExpectedDiskSerial)) {
    $provisionParams['ExpectedDiskSerial'] = $ExpectedDiskSerial
}
if ($NonInteractive) {
    $provisionParams['NonInteractive'] = $true
}

$result = Invoke-BaremetalProvision @provisionParams

if ($result -and $result.PSObject.Properties['Success'] -and -not $result.Success) {
    exit 1
}

exit 0
