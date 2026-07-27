function Write-BaremetalLog {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)]
        [string]$Message,

        [ValidateSet('INFO', 'WARN', 'ERROR', 'DEBUG')]
        [string]$Level = 'INFO',

        [string]$LogPath
    )

    # Never accept or echo secrets: callers must redact before logging.
    $redacted = Protect-BaremetalLogMessage -Message $Message
    $line = '{0:o} [{1}] {2}' -f (Get-Date).ToUniversalTime(), $Level, $redacted

    Write-Verbose $line
    Write-Host $line

    if (-not $LogPath) {
        $repoLogs = Join-Path (Get-BaremetalRepoRoot) 'logs\provision.log'
        $LogPath = $repoLogs
    }

    try {
        # Bypass -WhatIf inheritance from SupportsShouldProcess callers.
        $dir = [System.IO.Path]::GetDirectoryName($LogPath)
        if ($dir -and -not [System.IO.Directory]::Exists($dir)) {
            [void][System.IO.Directory]::CreateDirectory($dir)
        }
        [System.IO.File]::AppendAllText($LogPath, $line + [Environment]::NewLine, [System.Text.UTF8Encoding]::new($false))
    }
    catch {
        # Logging must not break provisioning.
    }
}

function Protect-BaremetalLogMessage {
    param([string]$Message)

    if ([string]::IsNullOrEmpty($Message)) { return $Message }

    # Heuristic redaction for accidental password-like tokens.
    $patterns = @(
        '(?i)(password|passwd|secret|credential)\s*[=:]\s*\S+',
        '(?i)("password"\s*:\s*")[^"]+(")'
    )
    $out = $Message
    foreach ($p in $patterns) {
        $out = [regex]::Replace($out, $p, {
            param($m)
            if ($m.Groups.Count -ge 3 -and $m.Groups[2].Success) {
                return $m.Groups[1].Value + '***' + $m.Groups[2].Value
            }
            $parts = $m.Value -split '[=:]', 2
            if ($parts.Count -eq 2) {
                return $parts[0] + '=***'
            }
            return '***'
        })
    }
    return $out
}

function Get-BaremetalRepoRoot {
    if ($script:BaremetalModuleRoot) {
        return (Split-Path -Parent $script:BaremetalModuleRoot)
    }
    return (Get-Location).Path
}
