# Session state: temporary for current WinPE boot (often RAM disk on X:).
# Persistent state: written to EFI after partitioning for resume across reboot.
# Optional external: writable USB data partition — never assumed.

$script:BaremetalEngineVersion = '0.1.0'
$script:BaremetalStateSchemaVersion = 1

function Get-BaremetalStatePaths {
    [CmdletBinding()]
    param(
        [string]$SessionRoot,
        [string]$PersistentRoot,
        [string]$ExternalRoot
    )

    $session = if ($SessionRoot) { $SessionRoot } else { 'X:\baremetal-state' }
    $persistent = if ($PersistentRoot) { $PersistentRoot } else { 'S:\EFI\Baremetal' }
    $external = if ($ExternalRoot) { $ExternalRoot } else { $null }

    # Use Path.Combine so hypothetical WinPE drives (X:, S:) do not need to exist yet.
    [pscustomobject]@{
        SessionPath     = [System.IO.Path]::Combine($session, 'state.json')
        PersistentPath  = [System.IO.Path]::Combine($persistent, 'state.json')
        ExternalPath    = if ($external) { [System.IO.Path]::Combine($external, 'Baremetal', 'state.json') } else { $null }
        SessionRoot     = $session
        PersistentRoot  = $persistent
        ExternalRoot    = $external
    }
}

function New-BaremetalStateObject {
    [CmdletBinding()]
    param(
        [string]$ProfileHash = '',
        [string]$DiskSerial = '',
        [string]$CurrentStage = 'PRECHECK_OK',
        [string[]]$CompletedStages = @(),
        [string]$EngineVersion = $script:BaremetalEngineVersion,
        [int]$SchemaVersion = $script:BaremetalStateSchemaVersion
    )

    [pscustomobject]@{
        PSTypeName      = 'Baremetal.State'
        schemaVersion   = $SchemaVersion
        engineVersion   = $EngineVersion
        profileHash     = $ProfileHash
        diskSerial      = $DiskSerial
        currentStage    = $CurrentStage
        completedStages = @($CompletedStages)
        updatedAtUtc    = (Get-Date).ToUniversalTime().ToString('o')
    }
}

function Save-BaremetalStateInternal {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [object]$State,

        [Parameter(Mandatory)]
        [ValidateSet('Session', 'Persistent', 'External')]
        [string]$Store,

        [hashtable]$PathOverrides = @{}
    )

    if ($null -eq $State.schemaVersion) {
        throw 'State object missing schemaVersion.'
    }
    if ([int]$State.schemaVersion -ne $script:BaremetalStateSchemaVersion) {
        throw "Unsupported state schemaVersion '$($State.schemaVersion)'; expected $script:BaremetalStateSchemaVersion."
    }

    $paths = Get-BaremetalStatePaths @PathOverrides
    $target = switch ($Store) {
        'Session'    { $paths.SessionPath }
        'Persistent' { $paths.PersistentPath }
        'External'   { $paths.ExternalPath }
    }

    if ([string]::IsNullOrWhiteSpace($target)) {
        throw "Store '$Store' path is not configured."
    }

    $dir = [System.IO.Path]::GetDirectoryName($target)
    if ($dir -and -not [System.IO.Directory]::Exists($dir)) {
        [void][System.IO.Directory]::CreateDirectory($dir)
    }

    $State.updatedAtUtc = (Get-Date).ToUniversalTime().ToString('o')
    $json = $State | ConvertTo-Json -Depth 8
    [System.IO.File]::WriteAllText($target, $json + [Environment]::NewLine, [System.Text.UTF8Encoding]::new($false))
    return $target
}

function Load-BaremetalStateInternal {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [ValidateSet('Session', 'Persistent', 'External')]
        [string]$Store,

        [string]$ExpectedDiskSerial,

        [hashtable]$PathOverrides = @{}
    )

    $paths = Get-BaremetalStatePaths @PathOverrides
    $target = switch ($Store) {
        'Session'    { $paths.SessionPath }
        'Persistent' { $paths.PersistentPath }
        'External'   { $paths.ExternalPath }
    }

    if ([string]::IsNullOrWhiteSpace($target) -or -not (Test-Path -LiteralPath $target)) {
        return $null
    }

    $raw = Get-Content -LiteralPath $target -Raw -Encoding UTF8
    $state = $raw | ConvertFrom-Json

    if ([int]$state.schemaVersion -ne $script:BaremetalStateSchemaVersion) {
        throw "Unsupported state schemaVersion '$($state.schemaVersion)' in $target."
    }

    if ($ExpectedDiskSerial -and $state.diskSerial -and ($state.diskSerial -ne $ExpectedDiskSerial)) {
        throw "State diskSerial mismatch: state='$($state.diskSerial)' expected='$ExpectedDiskSerial'."
    }

    return $state
}
