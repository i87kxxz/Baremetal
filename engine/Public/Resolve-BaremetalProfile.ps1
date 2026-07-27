function Get-BaremetalProp {
    param($Object, [string]$Name)
    if ($null -eq $Object) { return $null }
    if ($Object -is [hashtable] -or $Object -is [System.Collections.IDictionary]) {
        if ($Object.ContainsKey($Name)) { return $Object[$Name] }
        return $null
    }
    $prop = $Object.PSObject.Properties[$Name]
    if ($prop) { return $prop.Value }
    return $null
}

function ConvertTo-BaremetalBool {
    param($Value, [bool]$Default)
    # Booleans first: in PowerShell `$false -eq ''` is $true, so never compare bools to ''.
    if ($Value -is [bool]) { return $Value }
    if ($null -eq $Value -or $Value -eq '') { return $Default }
    switch -Regex ([string]$Value) {
        '^(?i)true|1|yes$'  { return $true }
        '^(?i)false|0|no$'  { return $false }
        default { return [bool]$Value }
    }
}

function Resolve-BaremetalProfile {
    <#
    .SYNOPSIS
      Load a YAML profile, validate against the v0.1 schema, return ProvisionProfile.
      Keeps YAML key names (snake_case) so callers mirror the profile document.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)]
        [string]$Path,

        [string]$SchemaPath
    )

    if (-not (Test-Path -LiteralPath $Path)) {
        throw "Profile not found: $Path"
    }

    $resolvedPath = (Resolve-Path -LiteralPath $Path).Path
    $raw = ConvertFrom-BaremetalYaml -Path $resolvedPath

    if (-not $SchemaPath) {
        $SchemaPath = Join-Path (Get-BaremetalRepoRoot) 'schemas\profile.schema.json'
    }

    $null = Assert-BaremetalProfileSchema -ProfileObject $raw -SchemaPath $SchemaPath

    # Normalize users/groups to arrays (YAML one-element sequences unwrap easily).
    $usersRaw = @(Get-BaremetalProp $raw 'users')
    $users = foreach ($u in $usersRaw) {
        if ($null -eq $u) { continue }
        $pw = Get-BaremetalProp $u 'password'
        $groups = @(Get-BaremetalProp $u 'groups')
        [pscustomobject]@{
            name     = [string](Get-BaremetalProp $u 'name')
            groups   = $groups
            password = [pscustomobject]@{
                mode        = [string](Get-BaremetalProp $pw 'mode')
                output      = [string](Get-BaremetalProp $pw 'output')
                destination = [string](Get-BaremetalProp $pw 'destination')
            }
        }
    }

    $disk = Get-BaremetalProp $raw 'disk'
    $selector = Get-BaremetalProp $disk 'selector'
    $image = Get-BaremetalProp $raw 'image'
    $oobe = Get-BaremetalProp $raw 'oobe'
    $security = Get-BaremetalProp $raw 'security'

    $imgType = Get-BaremetalProp $image 'type'
    if ([string]::IsNullOrWhiteSpace([string]$imgType)) { $imgType = 'wim' }
    $imgIndex = Get-BaremetalProp $image 'index'
    if ($null -eq $imgIndex -or [string]$imgIndex -eq '') { $imgIndex = 1 }

    $profile = [pscustomobject]@{
        PSTypeName = 'Baremetal.ProvisionProfile'
        Name       = [string](Get-BaremetalProp $raw 'name')
        SourcePath = $resolvedPath
        Disk       = [pscustomobject]@{
            layout   = [string](Get-BaremetalProp $disk 'layout')
            selector = [pscustomobject]@{
                bus_type            = [string](Get-BaremetalProp $selector 'bus_type')
                minimum_size_gib    = [double](Get-BaremetalProp $selector 'minimum_size_gib')
                exclude_removable   = ConvertTo-BaremetalBool (Get-BaremetalProp $selector 'exclude_removable') $true
                exclude_winpe_media = ConvertTo-BaremetalBool (Get-BaremetalProp $selector 'exclude_winpe_media') $true
                serial              = [string](Get-BaremetalProp $selector 'serial')
            }
        }
        Image = [pscustomobject]@{
            type  = [string]$imgType
            path  = [string](Get-BaremetalProp $image 'path')
            index = [int]$imgIndex
            kind  = [string](Get-BaremetalProp $image 'kind')
        }
        Users    = @($users)
        Hostname = [string](Get-BaremetalProp $raw 'hostname')
        Oobe     = [pscustomobject]@{
            create_local_accounts = ConvertTo-BaremetalBool (Get-BaremetalProp $oobe 'create_local_accounts') $false
            hide_supported_pages  = ConvertTo-BaremetalBool (Get-BaremetalProp $oobe 'hide_supported_pages') $false
        }
        Security = [pscustomobject]@{
            cleanup_unattend_secrets = ConvertTo-BaremetalBool (Get-BaremetalProp $security 'cleanup_unattend_secrets') $true
        }
    }

    return , $profile
}
