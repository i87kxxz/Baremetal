function Test-BaremetalProfileSchema {
    <#
    .SYNOPSIS
      Validates a profile object against schemas/profile.schema.json rules in code.
      The schema file remains the source of truth for documentation and future tooling.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [object]$ProfileObject,

        [string]$SchemaPath
    )

    $errors = [System.Collections.Generic.List[string]]::new()

    function Add-Err([string]$Message) { $errors.Add($Message) }

    function Get-Prop($Object, [string]$Name) {
        if ($null -eq $Object) { return $null }
        if ($Object -is [hashtable] -or $Object -is [System.Collections.IDictionary]) {
            if ($Object.ContainsKey($Name)) { return $Object[$Name] }
            return $null
        }
        $prop = $Object.PSObject.Properties[$Name]
        if ($prop) { return $prop.Value }
        return $null
    }

    if ($null -eq $ProfileObject) {
        Add-Err 'Profile is null.'
        return [pscustomobject]@{ IsValid = $false; Errors = @($errors) }
    }

    $name = Get-Prop $ProfileObject 'name'
    if ([string]::IsNullOrWhiteSpace([string]$name)) {
        Add-Err "Required property 'name' is missing or empty."
    }

    $disk = Get-Prop $ProfileObject 'disk'
    if ($null -eq $disk) {
        Add-Err "Required property 'disk' is missing."
    }
    else {
        $selector = Get-Prop $disk 'selector'
        if ($null -eq $selector) {
            Add-Err "Required property 'disk.selector' is missing."
        }
        else {
            $bus = Get-Prop $selector 'bus_type'
            if ([string]::IsNullOrWhiteSpace([string]$bus)) {
                Add-Err "Required property 'disk.selector.bus_type' is missing or empty."
            }
            elseif ([string]$bus -notin @('nvme', 'scsi', 'virtio', 'sata', 'any')) {
                Add-Err "Property 'disk.selector.bus_type' must be one of: nvme, scsi, virtio, sata, any."
            }

            $minSize = Get-Prop $selector 'minimum_size_gib'
            if ($null -eq $minSize -or [string]$minSize -eq '') {
                Add-Err "Required property 'disk.selector.minimum_size_gib' is missing."
            }
            else {
                try {
                    if ([double]$minSize -le 0) {
                        Add-Err "'disk.selector.minimum_size_gib' must be greater than 0."
                    }
                }
                catch {
                    Add-Err "'disk.selector.minimum_size_gib' must be a number."
                }
            }
        }

        $layout = Get-Prop $disk 'layout'
        if ([string]::IsNullOrWhiteSpace([string]$layout)) {
            Add-Err "Required property 'disk.layout' is missing."
        }
        elseif ([string]$layout -notin @('efi-single')) {
            Add-Err "Property 'disk.layout' must be one of: efi-single."
        }
    }

    $image = Get-Prop $ProfileObject 'image'
    if ($null -eq $image) {
        Add-Err "Required property 'image' is missing."
    }
    else {
        $kind = Get-Prop $image 'kind'
        if ([string]::IsNullOrWhiteSpace([string]$kind)) {
            Add-Err "Required property 'image.kind' is missing."
        }
        elseif ([string]$kind -notin @('synthetic', 'windows')) {
            Add-Err "Property 'image.kind' must be one of: synthetic, windows."
        }

        $type = Get-Prop $image 'type'
        if ($null -ne $type -and [string]$type -ne '' -and [string]$type -notin @('wim')) {
            Add-Err "Property 'image.type' must be one of: wim."
        }

        $path = Get-Prop $image 'path'
        if ([string]::IsNullOrWhiteSpace([string]$path)) {
            Add-Err "Required property 'image.path' is missing or empty."
        }
        else {
            # type:wim + .iso is invalid — Studio must resolve ISO → install.wim|esd first.
            $pathTrim = ([string]$path).Trim().TrimEnd('\', '/')
            if ($pathTrim -match '(?i)\.iso$') {
                Add-Err "Property 'image.path' must not end with .iso (got '$pathTrim'). Resolve the ISO to sources\install.wim or sources\install.esd (or a volume:BAREMETAL_DATA\... media path) before plan/apply."
            }
        }

        $index = Get-Prop $image 'index'
        if ($null -ne $index -and [string]$index -ne '') {
            try {
                if ([int]$index -lt 1) {
                    Add-Err "'image.index' must be an integer >= 1."
                }
            }
            catch {
                Add-Err "'image.index' must be an integer >= 1."
            }
        }
    }

    $users = Get-Prop $ProfileObject 'users'
    if ($null -ne $users) {
        # PowerShell may unwrap a one-element YAML sequence into a single object.
        $userList = @($users)
        if ($users -is [string]) {
            Add-Err "Property 'users' must be an array."
        }
        else {
            $i = 0
            foreach ($user in $userList) {
                if ($user -is [string] -or $null -eq $user) {
                    Add-Err "users[$i] must be an object."
                    $i++
                    continue
                }
                $uname = Get-Prop $user 'name'
                if ([string]::IsNullOrWhiteSpace([string]$uname)) {
                    Add-Err "users[$i].name is required."
                }
                $password = Get-Prop $user 'password'
                if ($null -eq $password) {
                    Add-Err "users[$i].password is required."
                }
                else {
                    foreach ($forbidden in @('value', 'plaintext', 'password', 'clearText', 'cleartext')) {
                        if ($null -ne (Get-Prop $password $forbidden)) {
                            Add-Err "users[$i].password.$forbidden is not allowed (no plaintext password fields)."
                        }
                    }
                    $mode = Get-Prop $password 'mode'
                    if ([string]$mode -notin @('prompt', 'generated')) {
                        Add-Err "users[$i].password.mode must be prompt|generated."
                    }
                    $output = Get-Prop $password 'output'
                    if ([string]$mode -eq 'generated') {
                        if ([string]$output -notin @('console', 'file')) {
                            Add-Err "users[$i].password.output must be console|file when mode=generated."
                        }
                        if ([string]$output -eq 'file') {
                            $dest = Get-Prop $password 'destination'
                            if ([string]::IsNullOrWhiteSpace([string]$dest)) {
                                Add-Err "users[$i].password.destination is required when output=file."
                            }
                        }
                    }
                    elseif ($null -ne $output -and [string]$output -ne '' -and [string]$output -notin @('console', 'file')) {
                        Add-Err "users[$i].password.output must be console|file."
                    }
                }
                $i++
            }
        }
    }

    [pscustomobject]@{
        IsValid    = ($errors.Count -eq 0)
        Errors     = @($errors)
        SchemaPath = $SchemaPath
    }
}

function Assert-BaremetalProfileSchema {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [object]$ProfileObject,

        [string]$SchemaPath
    )

    $result = Test-BaremetalProfileSchema -ProfileObject $ProfileObject -SchemaPath $SchemaPath
    if (-not $result.IsValid) {
        $joined = ($result.Errors -join '; ')
        throw "Profile schema validation failed: $joined"
    }
    return $result
}
