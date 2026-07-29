function New-BaremetalProvisionPlan {
    <#
    .SYNOPSIS
      Build an ordered ProvisionPlan from a resolved profile (no destructive work).
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [object]$Profile,

        [string]$ExpectedDiskSerial,

        [switch]$NonInteractive,

        [switch]$AllowDestructive,

        [object]$HardwareHints
    )

    $null = Assert-BaremetalNonInteractivePasswordRules -Profile $Profile -NonInteractive:$NonInteractive

    $serialHint = $null
    if ($HardwareHints) {
        if ($HardwareHints -is [hashtable] -or $HardwareHints -is [System.Collections.IDictionary]) {
            $serialHint = $HardwareHints['Serial']
        }
        else {
            $serialHint = Get-BaremetalProp $HardwareHints 'Serial'
        }
    }

    $bus = Get-BaremetalProp (Get-BaremetalProp $Profile.Disk 'selector') 'bus_type'
    if (-not $bus) { $bus = $Profile.Disk.selector.bus_type }

    $hints = Get-BaremetalHardwareHints -SerialOverride $ExpectedDiskSerial -BusTypeHint $bus

    $profileSerial = Get-BaremetalProp (Get-BaremetalProp $Profile.Disk 'selector') 'serial'
    $serial = if ($ExpectedDiskSerial) {
        $ExpectedDiskSerial
    }
    elseif ($serialHint) {
        [string]$serialHint
    }
    elseif ($profileSerial) {
        [string]$profileSerial
    }
    else {
        $hints.Serial
    }

    $hostnameTemplate = if ($Profile.Hostname) { $Profile.Hostname } else { Get-BaremetalProp $Profile 'hostname' }
    $hostname = Expand-BaremetalTemplate -Template $hostnameTemplate -Tokens @{ serial = $serial }

    $layout = if ($Profile.Disk.layout) { $Profile.Disk.layout } else { $Profile.Disk.Layout }
    $imageKind = if ($Profile.Image.kind) { $Profile.Image.kind } else { $Profile.Image.Kind }
    $imagePath = if ($Profile.Image.path) { $Profile.Image.path } else { $Profile.Image.Path }
    $imageType = if ($Profile.Image.type) { $Profile.Image.type } else { $Profile.Image.Type }
    $imageIndex = if ($null -ne $Profile.Image.index) { $Profile.Image.index } else { $Profile.Image.Index }

    # Defense-in-depth: never emit PlanOut Image.Path pointing at a raw ISO.
    $imagePathTrim = ([string]$imagePath).Trim().TrimEnd('\', '/')
    if ($imagePathTrim -match '(?i)\.iso$') {
        throw "image.path must not end with .iso (got '$imagePathTrim'). Resolve the ISO to sources\install.wim or sources\install.esd before building a provision plan."
    }

    $secretRefs = @()
    $accountPlans = @()
    foreach ($user in @($Profile.Users)) {
        $uname = if ($user.name) { $user.name } else { $user.Name }
        $pw = if ($user.password) { $user.password } else { $null }
        $mode = if ($pw) { $pw.mode } else { $user.PasswordMode }
        $output = if ($pw) { $pw.output } else { $user.PasswordOutput }
        $dest = if ($pw) { $pw.destination } else { $user.PasswordDestination }
        $groups = if ($null -ne $user.groups) { @($user.groups) } elseif ($null -ne $user.Groups) { @($user.Groups) } else { @() }

        $refId = "acct:$uname`:password"
        $ref = New-BaremetalRuntimeSecretRef -Id $refId -Kind $mode -Destination $dest
        $secretRefs += $ref
        $accountPlans += [pscustomobject]@{
            PSTypeName          = 'Baremetal.AccountPlan'
            Name                = [string]$uname
            Groups              = $groups
            PasswordMode        = [string]$mode
            PasswordOutput      = [string]$output
            PasswordDestination = [string]$dest
            PasswordReference   = $ref
        }
    }

    $minSize = Get-BaremetalProp (Get-BaremetalProp $Profile.Disk 'selector') 'minimum_size_gib'
    $diskPlan = [pscustomobject]@{
        PSTypeName        = 'Baremetal.DiskPlan'
        BusType           = [string]$bus
        MinimumSizeGib    = [double]$minSize
        ExcludeRemovable  = ConvertTo-BaremetalBool (Get-BaremetalProp (Get-BaremetalProp $Profile.Disk 'selector') 'exclude_removable') $true
        ExcludeWinPeMedia = ConvertTo-BaremetalBool (Get-BaremetalProp (Get-BaremetalProp $Profile.Disk 'selector') 'exclude_winpe_media') $true
        Layout            = [string]$layout
        ExpectedSerial    = $serial
        AllowDestructive  = [bool]$AllowDestructive
        NonInteractive    = [bool]$NonInteractive
        Operations        = @(
            "select disk bus_type=$bus serial=$serial"
            "confirm erase (interactive ERASE-$serial or -AllowDestructive + -ExpectedDiskSerial)"
            "apply layout $layout (GPT EFI + MSR + Windows)"
        )
    }

    $imagePlan = [pscustomobject]@{
        PSTypeName = 'Baremetal.ImagePlan'
        Type       = [string]$imageType
        Path       = [string]$imagePath
        Index      = [int]$imageIndex
        Kind       = [string]$imageKind
        Operations = @(
            "apply $imageType index=$imageIndex kind=$imageKind"
            "source=$imagePath"
        )
    }

    $security = if ($Profile.Security) { $Profile.Security } else {
        [pscustomobject]@{ cleanup_unattend_secrets = $true; CleanupUnattendSecrets = $true }
    }
    # Normalize cleanup flag for plan consumers
    $cleanup = ConvertTo-BaremetalBool (
        $(if ($null -ne $security.cleanup_unattend_secrets) { $security.cleanup_unattend_secrets } else { $security.CleanupUnattendSecrets })
    ) $true

    $operations = @(
        [pscustomobject]@{ Stage = 'PRECHECK'; Action = 'validate profile + disk selector'; Destructive = $false }
        [pscustomobject]@{ Stage = 'DISK'; Action = 'partition efi-single'; Destructive = $true }
        [pscustomobject]@{ Stage = 'IMAGE'; Action = "apply image kind=$imageKind"; Destructive = $false }
        [pscustomobject]@{ Stage = 'UNATTEND'; Action = 'generate unattend + secret sink'; Destructive = $false }
        [pscustomobject]@{ Stage = 'BOOT'; Action = $(if ($imageKind -eq 'windows') { 'BCDBoot' } else { 'synthetic markers (no BCDBoot)' }); Destructive = $false }
        [pscustomobject]@{ Stage = 'CLEANUP'; Action = 'cleanup_unattend_secrets policy'; Destructive = $false }
    )

    $plan = [pscustomobject]@{
        PSTypeName       = 'Baremetal.ProvisionPlan'
        EngineVersion    = $script:BaremetalEngineVersion
        SchemaVersion    = $script:BaremetalStateSchemaVersion
        ProfileName      = $Profile.Name
        ProfileHash      = (Get-BaremetalProfileHash -Profile $Profile)
        ProfilePath      = $Profile.SourcePath
        Hostname         = $hostname
        TargetDiskSerial = $serial
        Disk             = $diskPlan
        Image            = $imagePlan
        Accounts         = @($accountPlans)
        SecretRefs       = @($secretRefs)
        Security         = [pscustomobject]@{
            CleanupUnattendSecrets   = $cleanup
            cleanup_unattend_secrets = $cleanup
        }
        Oobe             = $Profile.Oobe
        Operations       = $operations
        NonInteractive   = [bool]$NonInteractive
        AllowDestructive = [bool]$AllowDestructive
        WhatIf           = $false
        CreatedAtUtc     = (Get-Date).ToUniversalTime().ToString('o')
    }

    return , $plan
}

function Assert-BaremetalNonInteractivePasswordRules {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [object]$Profile,

        [switch]$NonInteractive
    )

    if (-not $NonInteractive) { return }

    foreach ($user in @($Profile.Users)) {
        $uname = if ($user.name) { $user.name } else { $user.Name }
        $pw = $user.password
        $output = if ($pw) { $pw.output } else { $user.PasswordOutput }
        $mode = if ($pw) { $pw.mode } else { $user.PasswordMode }
        $dest = if ($pw) { $pw.destination } else { $user.PasswordDestination }

        if ([string]$output -eq 'console') {
            throw "NonInteractive forbids password.output=console for user '$uname'. Use output=file with a logical destination (e.g. provisioning-media)."
        }
        if ([string]$mode -eq 'generated' -and [string]$output -eq 'file') {
            if ([string]::IsNullOrWhiteSpace([string]$dest)) {
                throw "NonInteractive requires password.destination when output=file for user '$uname'."
            }
        }
        if ([string]$mode -eq 'prompt') {
            throw "NonInteractive forbids password.mode=prompt for user '$uname'."
        }
    }
}
