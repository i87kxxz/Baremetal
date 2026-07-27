function New-BaremetalStageResult {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Stage,

        [Parameter(Mandatory)]
        [ValidateSet('Succeeded', 'Skipped', 'NotImplemented', 'Failed', 'WhatIf')]
        [string]$Status,

        [string]$Message = '',

        [hashtable]$Details = @{}
    )

    [pscustomobject]@{
        PSTypeName = 'Baremetal.StageResult'
        Stage      = $Stage
        Status     = $Status
        Message    = $Message
        Details    = $Details
        Timestamp  = (Get-Date).ToUniversalTime().ToString('o')
    }
}

function New-BaremetalRuntimeSecretRef {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Id,

        [ValidateSet('generated', 'prompt', 'none')]
        [string]$Kind = 'generated',

        [string]$Destination = '',

        [string]$Path = ''
    )

    [pscustomobject]@{
        PSTypeName  = 'Baremetal.RuntimeSecretRef'
        Id          = $Id
        Kind        = $Kind
        Destination = $Destination
        Path        = $Path
    }
}
