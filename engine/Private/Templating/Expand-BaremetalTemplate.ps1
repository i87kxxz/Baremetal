function Expand-BaremetalTemplate {
    [CmdletBinding()]
    param(
        [AllowNull()]
        [AllowEmptyString()]
        [string]$Template,

        [hashtable]$Tokens = @{}
    )

    if ($null -eq $Template -or $Template -eq '') {
        return $Template
    }

    $result = $Template
    foreach ($key in $Tokens.Keys) {
        $pattern = '{{' + '\s*' + [regex]::Escape([string]$key) + '\s*' + '}}'
        $value = [string]$Tokens[$key]
        $result = [regex]::Replace($result, $pattern, { param($m) $value })
    }
    return $result
}
