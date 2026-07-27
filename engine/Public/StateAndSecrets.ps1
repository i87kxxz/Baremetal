function Save-BaremetalState {
    <#
    .SYNOPSIS
      Persist provisioning state to Session (X:), Persistent (EFI), or External store.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [object]$State,

        [Parameter(Mandatory)]
        [ValidateSet('Session', 'Persistent', 'External')]
        [string]$Store,

        [hashtable]$PathOverrides = @{},

        [string]$SessionRoot,
        [string]$PersistentRoot,
        [string]$ExternalRoot
    )

    $overrides = @{}
    if ($PathOverrides) {
        foreach ($k in $PathOverrides.Keys) { $overrides[$k] = $PathOverrides[$k] }
    }
    if ($SessionRoot) { $overrides['SessionRoot'] = $SessionRoot }
    if ($PersistentRoot) { $overrides['PersistentRoot'] = $PersistentRoot }
    if ($ExternalRoot) { $overrides['ExternalRoot'] = $ExternalRoot }

    return Save-BaremetalStateInternal -State $State -Store $Store -PathOverrides $overrides
}

function Load-BaremetalState {
    <#
    .SYNOPSIS
      Load provisioning state from Session, Persistent, or External store.
      Refuses unsupported schemaVersion and optional diskSerial mismatch.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [ValidateSet('Session', 'Persistent', 'External')]
        [string]$Store,

        [string]$ExpectedDiskSerial,

        [hashtable]$PathOverrides = @{},

        [string]$SessionRoot,
        [string]$PersistentRoot,
        [string]$ExternalRoot
    )

    $overrides = @{}
    if ($PathOverrides) {
        foreach ($k in $PathOverrides.Keys) { $overrides[$k] = $PathOverrides[$k] }
    }
    if ($SessionRoot) { $overrides['SessionRoot'] = $SessionRoot }
    if ($PersistentRoot) { $overrides['PersistentRoot'] = $PersistentRoot }
    if ($ExternalRoot) { $overrides['ExternalRoot'] = $ExternalRoot }

    return Load-BaremetalStateInternal -Store $Store -ExpectedDiskSerial $ExpectedDiskSerial -PathOverrides $overrides
}

function Write-BaremetalSecretSink {
    <#
    .SYNOPSIS
      Write a secret to secrets/ sink (or -SinkRoot). Never logs the secret value.
      Destination is a logical name (prefer provisioning-media); drive letters are remapped.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Name,

        [Parameter(Mandatory)]
        [securestring]$Secret,

        [string]$Destination = 'provisioning-media',

        [string]$SinkRoot
    )

    return Write-BaremetalSecretSinkInternal -Name $Name -Secret $Secret -Destination $Destination -SinkRoot $SinkRoot
}
