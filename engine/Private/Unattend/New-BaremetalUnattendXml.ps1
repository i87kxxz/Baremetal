function New-BaremetalGeneratedPassword {
    <#
    .SYNOPSIS
      Generate a random password as SecureString. Never logs the value.
    #>
    [CmdletBinding()]
    param(
        [ValidateRange(12, 128)]
        [int]$Length = 24
    )

    $alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%*-_+'
    $chars = New-Object char[] $Length
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $bytes = New-Object byte[] $Length
        $rng.GetBytes($bytes)
        for ($i = 0; $i -lt $Length; $i++) {
            $chars[$i] = $alphabet[$bytes[$i] % $alphabet.Length]
        }
    }
    finally {
        $rng.Dispose()
    }

    $plain = -join $chars
    $secure = ConvertTo-SecureString -String $plain -AsPlainText -Force
    # Clear plain from local ASAP — caller receives SecureString only via return of both for encoding needs.
    # We return a bag: Secure + one-time plain for unattend Base64 encoding, wiped by caller.
    return [pscustomobject]@{
        Secure = $secure
        Plain  = $plain
    }
}

function ConvertTo-BaremetalUnattendPassword {
    <#
    .SYNOPSIS
      Encode a password for Microsoft-Windows-Shell-Setup LocalAccounts (Base64 Unicode + "Password" validation suffix).
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$PlainPassword
    )

    if ([string]::IsNullOrEmpty($PlainPassword)) {
        throw 'Empty passwords are not allowed for unattend LocalAccounts.'
    }

    # Per Microsoft: password is Unicode base64 of (password + "Password").
    $payload = $PlainPassword + 'Password'
    $bytes = [System.Text.Encoding]::Unicode.GetBytes($payload)
    return [Convert]::ToBase64String($bytes)
}

function New-BaremetalUnattendXml {
    <#
    .SYNOPSIS
      Build unattend.xml for local admin accounts from AccountPlan + resolved secrets.
      Does not log password values. Honors oobe.create_local_accounts and hide_supported_pages.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [object]$Plan,

        [Parameter(Mandatory)]
        [hashtable]$ResolvedPasswords
    )

    $hostname = [string]$Plan.Hostname
    if ([string]::IsNullOrWhiteSpace($hostname)) { $hostname = 'BAREMETAL-PC' }
    # NetBIOS limit
    if ($hostname.Length -gt 15) { $hostname = $hostname.Substring(0, 15) }

    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine('<?xml version="1.0" encoding="utf-8"?>')
    [void]$sb.AppendLine('<unattend xmlns="urn:schemas-microsoft-com:unattend">')
    [void]$sb.AppendLine('  <settings pass="specialize">')
    [void]$sb.AppendLine('    <component name="Microsoft-Windows-Shell-Setup" processorArchitecture="amd64" publicKeyToken="31bf3856ad364e35" language="neutral" versionScope="nonSxS" xmlns:wcm="http://schemas.microsoft.com/WMIConfig/2002/State" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">')
    [void]$sb.AppendLine("      <ComputerName>$([System.Security.SecurityElement]::Escape($hostname))</ComputerName>")
    [void]$sb.AppendLine('    </component>')
    [void]$sb.AppendLine('  </settings>')
    [void]$sb.AppendLine('  <settings pass="oobeSystem">')
    [void]$sb.AppendLine('    <component name="Microsoft-Windows-Shell-Setup" processorArchitecture="amd64" publicKeyToken="31bf3856ad364e35" language="neutral" versionScope="nonSxS" xmlns:wcm="http://schemas.microsoft.com/WMIConfig/2002/State" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">')

    $hide = $false
    if ($Plan.Oobe) {
        $hide = ConvertTo-BaremetalBool (Get-BaremetalProp $Plan.Oobe 'hide_supported_pages') $false
        if (-not $hide) {
            $hide = ConvertTo-BaremetalBool (Get-BaremetalProp $Plan.Oobe 'HideSupportedPages') $false
        }
    }
    if ($hide) {
        [void]$sb.AppendLine('      <OOBE>')
        [void]$sb.AppendLine('        <HideEULAPage>true</HideEULAPage>')
        [void]$sb.AppendLine('        <HideLocalAccountScreen>true</HideLocalAccountScreen>')
        [void]$sb.AppendLine('        <HideOEMRegistrationScreen>true</HideOEMRegistrationScreen>')
        [void]$sb.AppendLine('        <HideOnlineAccountScreens>true</HideOnlineAccountScreens>')
        [void]$sb.AppendLine('        <HideWirelessSetupInOOBE>true</HideWirelessSetupInOOBE>')
        [void]$sb.AppendLine('        <ProtectYourPC>3</ProtectYourPC>')
        [void]$sb.AppendLine('      </OOBE>')
    }

    $createAccounts = $true
    if ($Plan.Oobe) {
        $v = Get-BaremetalProp $Plan.Oobe 'create_local_accounts'
        if ($null -eq $v) { $v = Get-BaremetalProp $Plan.Oobe 'CreateLocalAccounts' }
        if ($null -ne $v) { $createAccounts = ConvertTo-BaremetalBool $v $true }
    }

    $accounts = @($Plan.Accounts)
    if ($createAccounts -and $accounts.Count -gt 0) {
        [void]$sb.AppendLine('      <UserAccounts>')
        [void]$sb.AppendLine('        <LocalAccounts>')
        foreach ($acct in $accounts) {
            $name = [string]$acct.Name
            if ([string]::IsNullOrWhiteSpace($name)) {
                throw 'AccountPlan entry is missing Name.'
            }
            if (-not $ResolvedPasswords.ContainsKey($name)) {
                throw "No resolved password for account '$name' (RuntimeSecretRef missing)."
            }
            $plain = [string]$ResolvedPasswords[$name]
            if ([string]::IsNullOrEmpty($plain)) {
                throw "Empty resolved password for account '$name' is not allowed."
            }
            $encoded = ConvertTo-BaremetalUnattendPassword -PlainPassword $plain
            $groups = @($acct.Groups)
            if ($groups.Count -eq 0) { $groups = @('Users') }
            $groupStr = ($groups -join ';')

            [void]$sb.AppendLine("          <LocalAccount wcm:action=`"add`">")
            [void]$sb.AppendLine('            <Password>')
            [void]$sb.AppendLine("              <Value>$encoded</Value>")
            [void]$sb.AppendLine('              <PlainText>false</PlainText>')
            [void]$sb.AppendLine('            </Password>')
            [void]$sb.AppendLine("            <Description>Baremetal provisioned account</Description>")
            [void]$sb.AppendLine("            <DisplayName>$([System.Security.SecurityElement]::Escape($name))</DisplayName>")
            [void]$sb.AppendLine("            <Group>$([System.Security.SecurityElement]::Escape($groupStr))</Group>")
            [void]$sb.AppendLine("            <Name>$([System.Security.SecurityElement]::Escape($name))</Name>")
            [void]$sb.AppendLine('          </LocalAccount>')
        }
        [void]$sb.AppendLine('        </LocalAccounts>')
        [void]$sb.AppendLine('      </UserAccounts>')
    }

    [void]$sb.AppendLine('    </component>')
    [void]$sb.AppendLine('  </settings>')
    [void]$sb.AppendLine('</unattend>')

    return $sb.ToString()
}

function Assert-BaremetalUnattendPasswordRules {
    <#
    .SYNOPSIS
      Defense-in-depth: forbid console password delivery under NonInteractive at unattend stage.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [object]$Plan
    )

    $nonInteractive = $false
    if ($null -ne $Plan.PSObject.Properties['NonInteractive']) {
        $nonInteractive = [bool]$Plan.NonInteractive
    }
    if (-not $nonInteractive) { return }

    foreach ($acct in @($Plan.Accounts)) {
        $name = [string]$acct.Name
        $output = [string]$acct.PasswordOutput
        $mode = [string]$acct.PasswordMode
        $dest = [string]$acct.PasswordDestination

        if ($output -eq 'console') {
            throw "NonInteractive forbids password.output=console for user '$name'. Use output=file with a logical destination (e.g. provisioning-media)."
        }
        if ($mode -eq 'generated' -and ($output -eq 'file' -or [string]::IsNullOrWhiteSpace($output))) {
            if ([string]::IsNullOrWhiteSpace($dest)) {
                throw "NonInteractive requires password.destination when output=file for user '$name'."
            }
        }
        if ($mode -eq 'prompt') {
            throw "NonInteractive forbids password.mode=prompt for user '$name'."
        }
    }
}

function Invoke-BaremetalUnattendGenerate {
    <#
    .SYNOPSIS
      Generate passwords (RuntimeSecretRef), write secret sink, emit unattend.xml.
      Never logs password values. Marks secret/unattend paths for cleanup.
      AccountPlan keeps only RuntimeSecretRef — no long-lived plaintext on the durable plan.
    #>
    [CmdletBinding(SupportsShouldProcess = $true)]
    param(
        [Parameter(Mandatory)]
        [object]$Plan,

        [string]$WindowsRoot,

        [string]$SecretSinkRoot,

        [string]$UnattendOutputPath,

        [System.Collections.IList]$CleanupPaths,

        [switch]$WhatIfPass
    )

    $whatIf = $WhatIfPreference -or $WhatIfPass
    $accounts = @($Plan.Accounts)

    # Defense-in-depth (also enforced in New-BaremetalProvisionPlan).
    Assert-BaremetalUnattendPasswordRules -Plan $Plan

    if ($whatIf) {
        Write-BaremetalLog -Level INFO -Message ("WhatIf: would generate unattend for {0} account(s); secrets via sink (values not logged)." -f $accounts.Count)
        return [pscustomobject]@{
            AccountCount     = $accounts.Count
            UnattendPath     = $UnattendOutputPath
            SecretPaths      = @()
            SkippedPasswords = ($Plan.Image.Kind -eq 'synthetic')
            WhatIf           = $true
        }
    }

    $resolved = @{}
    $secretPaths = @()
    $imageKind = [string]$Plan.Image.Kind
    $cleanupEnabled = $true
    if ($Plan.Security) {
        $cleanupEnabled = ConvertTo-BaremetalBool (
            $(if ($null -ne $Plan.Security.CleanupUnattendSecrets) { $Plan.Security.CleanupUnattendSecrets } else { $Plan.Security.cleanup_unattend_secrets })
        ) $true
    }

    foreach ($acct in $accounts) {
        $name = [string]$acct.Name
        $mode = [string]$acct.PasswordMode
        $output = [string]$acct.PasswordOutput
        $dest = [string]$acct.PasswordDestination
        if ([string]::IsNullOrWhiteSpace($dest)) { $dest = 'provisioning-media' }
        $refId = if ($acct.PasswordReference) { [string]$acct.PasswordReference.Id } else { "acct:$name`:password" }

        if ($mode -eq 'prompt') {
            throw "password.mode=prompt is not supported in this engine path for '$name' (use generated)."
        }

        # Durable AccountPlan must never gain a plaintext Password property.
        if ($acct.PSObject.Properties['Password']) {
            throw "AccountPlan for '$name' must not store long-lived plaintext Password; use PasswordReference only."
        }

        $bag = New-BaremetalGeneratedPassword
        $resolved[$name] = $bag.Plain

        if ($output -eq 'console') {
            # Still forbidden under NonInteractive (validated earlier). Interactive: write host without logging.
            Write-Host "Generated password for '$name' delivered to console (not written to provision.log)."
            Write-Host $bag.Plain
        }
        elseif ($output -eq 'file' -or [string]::IsNullOrWhiteSpace($output)) {
            $sink = Write-BaremetalSecretSinkInternal -Name $refId -Secret $bag.Secure -Destination $dest -SinkRoot $SecretSinkRoot
            $secretPaths += $sink.Path
            # Empty IList is falsy in PowerShell — test $null explicitly.
            if ($null -ne $CleanupPaths -and $cleanupEnabled) {
                [void]$CleanupPaths.Add($sink.Path)
            }
            if ($acct.PasswordReference) {
                $acct.PasswordReference.Path = $sink.Path
                $acct.PasswordReference.Destination = $dest
            }
            Write-BaremetalLog -Level INFO -Message "Secret sink reference written for '$refId' (value not logged)."
        }

        # Wipe plain from bag reference after encoding prep — kept in $resolved until XML written.
        if ($bag.Secure) { $bag.Secure.Dispose() }
        $bag = $null
    }

    $xml = New-BaremetalUnattendXml -Plan $Plan -ResolvedPasswords $resolved

    # Clear resolved plaintext map after XML encoding (short-lived runtime only).
    foreach ($k in @($resolved.Keys)) { $resolved[$k] = $null }
    $resolved.Clear()

    $outPath = $UnattendOutputPath
    if (-not $outPath) {
        if ($WindowsRoot) {
            $panther = Join-Path $WindowsRoot 'Windows\Panther'
            New-Item -ItemType Directory -Force -Path $panther | Out-Null
            $outPath = Join-Path $panther 'unattend.xml'
        }
        else {
            $tmp = Join-Path ([System.IO.Path]::GetTempPath()) 'baremetal-unattend'
            New-Item -ItemType Directory -Force -Path $tmp | Out-Null
            $outPath = Join-Path $tmp 'unattend.xml'
        }
    }
    else {
        $dir = Split-Path -Parent $outPath
        if ($dir -and -not (Test-Path -LiteralPath $dir)) {
            New-Item -ItemType Directory -Force -Path $dir | Out-Null
        }
    }

    if (-not $PSCmdlet.ShouldProcess($outPath, 'Write unattend.xml')) {
        throw 'Unattend write cancelled by ShouldProcess.'
    }

    # Write UTF-8 without BOM
    [System.IO.File]::WriteAllText($outPath, $xml, [System.Text.UTF8Encoding]::new($false))
    Write-BaremetalLog -Level INFO -Message "Wrote unattend.xml to $outPath (passwords encoded, not logged)."

    if ($null -ne $CleanupPaths -and $cleanupEnabled) {
        [void]$CleanupPaths.Add($outPath)
        # Mark common Panther / Autounattend copies when WindowsRoot was used (real Windows path).
        # On a real install, SetupComplete.cmd / first-logon scripts can also delete residual Panther
        # credential copies after Windows Setup consumes unattend (see docs/PROFILES.md).
        if ($WindowsRoot) {
            $copies = @(
                (Join-Path $WindowsRoot 'Windows\Panther\unattend.xml')
                (Join-Path $WindowsRoot 'Windows\Panther\unattend-original.xml')
                (Join-Path $WindowsRoot 'Windows\Panther\Unattend.xml')
                (Join-Path $WindowsRoot 'Autounattend.xml')
            )
            foreach ($c in $copies) {
                if ($c -ne $outPath) { [void]$CleanupPaths.Add($c) }
            }
        }
    }

    return [pscustomobject]@{
        AccountCount     = $accounts.Count
        UnattendPath     = $outPath
        SecretPaths      = @($secretPaths)
        ImageKind        = $imageKind
        SkippedPasswords = $false
        WhatIf           = $false
    }
}
