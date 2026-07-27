# YamlDotNet-backed YAML loader for baremetal profiles.
# Assembly: YamlDotNet.dll (MIT) — see LICENSE.txt and ../../../THIRD_PARTY_NOTICES.md

function Initialize-BaremetalYamlDotNet {
    [CmdletBinding()]
    param()

    if ($script:BaremetalYamlDotNetLoaded) { return }

    $dll = Join-Path $PSScriptRoot 'YamlDotNet.dll'
    if (-not (Test-Path -LiteralPath $dll)) {
        throw "YamlDotNet.dll not found at $dll. Restore engine/lib/yaml from the repository."
    }

    Add-Type -Path $dll
    $script:BaremetalYamlDotNetLoaded = $true
}

function ConvertFrom-BaremetalYaml {
    <#
    .SYNOPSIS
      Parses YAML text (or a file) into PowerShell objects using vendored YamlDotNet.
    #>
    [CmdletBinding(DefaultParameterSetName = 'Text')]
    [OutputType([object])]
    param(
        [Parameter(Mandatory, Position = 0, ValueFromPipeline, ParameterSetName = 'Text')]
        [AllowEmptyString()]
        [string]$InputObject,

        [Parameter(Mandatory, ParameterSetName = 'Path')]
        [string]$Path
    )

    Initialize-BaremetalYamlDotNet

    if ($PSCmdlet.ParameterSetName -eq 'Path') {
        if (-not (Test-Path -LiteralPath $Path)) {
            throw "YAML file not found: $Path"
        }
        $InputObject = Get-Content -LiteralPath $Path -Raw -Encoding UTF8
    }

    if ([string]::IsNullOrWhiteSpace($InputObject)) {
        return $null
    }

    $deserializer = [YamlDotNet.Serialization.DeserializerBuilder]::new().Build()
    $raw = $deserializer.Deserialize($InputObject)
    # Leading comma prevents PowerShell from enumerating the returned object.
    return , (ConvertTo-BaremetalPsObject -InputObject $raw)
}

function ConvertTo-BaremetalPsObject {
    param([object]$InputObject)

    if ($null -eq $InputObject) { return $null }

    if ($InputObject -is [string] -or $InputObject -is [bool] -or $InputObject -is [int] -or
        $InputObject -is [long] -or $InputObject -is [double] -or $InputObject -is [decimal] -or
        $InputObject -is [datetime]) {
        return $InputObject
    }

    if ($InputObject -is [System.Collections.IDictionary]) {
        $map = [ordered]@{}
        foreach ($key in @($InputObject.Keys)) {
            $map[[string]$key] = ConvertTo-BaremetalPsObject -InputObject $InputObject[$key]
        }
        return [pscustomobject]$map
    }

    # Use ArrayList so single-element sequences are not unwrapped when stored on PSCustomObject.
    if ($InputObject -is [System.Collections.IList] -and $InputObject -isnot [string]) {
        $list = [System.Collections.ArrayList]::new()
        foreach ($item in $InputObject) {
            [void]$list.Add((ConvertTo-BaremetalPsObject -InputObject $item))
        }
        return $list
    }

    return $InputObject
}
