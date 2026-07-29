# JSONL event emission for Baremetal Studio host↔engine bridge.
# Opt-in via Invoke-BaremetalProvision -EmitJsonEvents (or script flag).
# NEVER include passwords/secrets in event payloads.

$script:BaremetalEmitJsonEvents = $false

function Set-BaremetalJsonEventEmission {
    param([bool]$Enabled)
    $script:BaremetalEmitJsonEvents = [bool]$Enabled
}

function Write-BaremetalJsonEvent {
    <#
    .SYNOPSIS
      Write one JSON Lines event object to process stdout when emission is enabled.
    .NOTES
      Fields: schemaVersion, event, stage, percent, message, timestampUtc.
      Messages are redacted via Protect-BaremetalLogMessage. No password/secret fields.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [ValidateNotNullOrEmpty()]
        [string]$Event,

        [string]$Stage,

        [double]$Percent,

        [string]$Message
    )

    if (-not $script:BaremetalEmitJsonEvents) {
        return
    }

    $safeMessage = $null
    if ($PSBoundParameters.ContainsKey('Message') -and $null -ne $Message) {
        $safeMessage = Protect-BaremetalLogMessage -Message $Message
    }

    $percentValue = $null
    if ($PSBoundParameters.ContainsKey('Percent')) {
        if ($Percent -lt 0) { $Percent = 0 }
        if ($Percent -gt 100) { $Percent = 100 }
        $percentValue = [double]$Percent
    }

    $stageValue = $null
    if (-not [string]::IsNullOrWhiteSpace($Stage)) {
        $stageValue = $Stage
    }

    $payload = [ordered]@{
        schemaVersion = 1
        event         = $Event
        stage         = $stageValue
        percent       = $percentValue
        message       = $safeMessage
        timestampUtc  = (Get-Date).ToUniversalTime().ToString('o')
    }

    $line = ($payload | ConvertTo-Json -Compress -Depth 4)
    # Dedicated stdout write so Studio process hosts can parse JSONL alongside console logs.
    [Console]::Out.WriteLine($line)
}
