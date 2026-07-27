# Wave 2 Unattend / secret-sink / cleanup tests (English).
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }

BeforeAll {
    $repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    Import-Module (Join-Path $repoRoot 'engine\Baremetal.psd1') -Force

    $script:RepoRoot = $repoRoot
    $script:DemoProfile = Join-Path $repoRoot 'profiles\demo.yaml'
    $script:ConsoleProfile = Join-Path $repoRoot 'tests\fixtures\console-password.yaml'
    $script:GoldenUnattend = Join-Path $repoRoot 'tests\fixtures\unattend.golden.xml'
    $script:SessionRoot = Join-Path $TestDrive 'session'
    $script:PersistentRoot = Join-Path $TestDrive 'persistent'
    $script:SecretSinkRoot = Join-Path $TestDrive 'secrets'
    $script:LogPath = Join-Path $TestDrive 'logs\provision.log'
    New-Item -ItemType Directory -Force -Path $script:SessionRoot, $script:PersistentRoot, $script:SecretSinkRoot | Out-Null
    New-Item -ItemType Directory -Force -Path (Split-Path $script:LogPath) | Out-Null

    function script:New-TestPlan {
        param([switch]$NonInteractive, [string]$ProfilePath = $script:DemoProfile)
        $profile = Resolve-BaremetalProfile -Path $ProfilePath
        return New-BaremetalProvisionPlan -Profile $profile -ExpectedDiskSerial 'BMTEST001' -NonInteractive:$NonInteractive
    }

    function script:Get-StructuralUnattendShape {
        param([xml]$Doc)
        $ns = @{ u = 'urn:schemas-microsoft-com:unattend'; wcm = 'http://schemas.microsoft.com/WMIConfig/2002/State' }
        [pscustomobject]@{
            ComputerName          = (Select-Xml -Xml $Doc -XPath '//u:ComputerName' -Namespace $ns).Node.InnerText
            HasOobe               = $null -ne (Select-Xml -Xml $Doc -XPath '//u:OOBE' -Namespace $ns)
            HideLocalAccountScreen = (Select-Xml -Xml $Doc -XPath '//u:HideLocalAccountScreen' -Namespace $ns).Node.InnerText
            LocalAccountNames     = @(Select-Xml -Xml $Doc -XPath '//u:LocalAccount/u:Name' -Namespace $ns | ForEach-Object { $_.Node.InnerText })
            LocalAccountGroups    = @(Select-Xml -Xml $Doc -XPath '//u:LocalAccount/u:Group' -Namespace $ns | ForEach-Object { $_.Node.InnerText })
            PlainTextFlags        = @(Select-Xml -Xml $Doc -XPath '//u:Password/u:PlainText' -Namespace $ns | ForEach-Object { $_.Node.InnerText })
            HasPasswordValues     = @(Select-Xml -Xml $Doc -XPath '//u:Password/u:Value' -Namespace $ns).Count -gt 0
        }
    }
}

Describe 'AccountPlan durable object' {
    It 'stores RuntimeSecretRef only — no long-lived plaintext Password' {
        $plan = script:New-TestPlan
        $acct = $plan.Accounts[0]
        $acct.Name | Should -Be 'BMAdmin'
        $acct.PasswordMode | Should -Be 'generated'
        $acct.PasswordOutput | Should -Be 'file'
        $acct.PasswordDestination | Should -Be 'provisioning-media'
        $acct.PasswordReference.Id | Should -Match 'BMAdmin'
        $acct.PSObject.Properties.Name | Should -Not -Contain 'Password'
        $acct.PSObject.Properties.Name | Should -Not -Contain 'Plain'
        $acct.PSObject.Properties.Name | Should -Not -Contain 'Plaintext'
        ($plan | ConvertTo-Json -Depth 8) | Should -Not -Match '(?i)"Password"\s*:\s*"[^"]{8,}"'
    }
}

Describe 'New-BaremetalUnattendXml LocalAccounts / OOBE' {
    BeforeAll {
        $script:KnownPlain = 'UnitTest-P@ssw0rd-DoNotLog'
        $script:Plan = script:New-TestPlan
        $script:XmlText = New-BaremetalUnattendXml -Plan $script:Plan -ResolvedPasswords @{ BMAdmin = $script:KnownPlain }
    }

    It 'produces well-formed XML' {
        { [xml]$script:XmlText } | Should -Not -Throw
        $script:XmlText | Should -Match 'urn:schemas-microsoft-com:unattend'
    }

    It 'includes LocalAccounts for BMAdmin when create_local_accounts is true' {
        $doc = [xml]$script:XmlText
        $shape = script:Get-StructuralUnattendShape -Doc $doc
        $shape.LocalAccountNames | Should -Contain 'BMAdmin'
        $shape.LocalAccountGroups | Should -Contain 'Administrators'
        $shape.PlainTextFlags | Should -Contain 'false'
        $shape.HasPasswordValues | Should -BeTrue
    }

    It 'includes OOBE hide pages when hide_supported_pages is true' {
        $doc = [xml]$script:XmlText
        $shape = script:Get-StructuralUnattendShape -Doc $doc
        $shape.HasOobe | Should -BeTrue
        $shape.HideLocalAccountScreen | Should -Be 'true'
        $script:XmlText | Should -Match 'HideEULAPage'
        $script:XmlText | Should -Match 'HideOnlineAccountScreens'
    }

    It 'does not embed plaintext password in XML (Base64 encoded Value)' {
        $script:XmlText | Should -Not -Match ([regex]::Escape($script:KnownPlain))
        $encoded = & {
            $payload = $script:KnownPlain + 'Password'
            [Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes($payload))
        }
        $script:XmlText | Should -Match ([regex]::Escape($encoded))
    }

    It 'omits LocalAccounts when create_local_accounts is false' {
        $plan = script:New-TestPlan
        $plan.Oobe.create_local_accounts = $false
        $xml = New-BaremetalUnattendXml -Plan $plan -ResolvedPasswords @{ BMAdmin = $script:KnownPlain }
        $xml | Should -Not -Match '<LocalAccounts>'
        $xml | Should -Not -Match '<Name>BMAdmin</Name>'
        $xml | Should -Match 'HideLocalAccountScreen'
    }

    It 'structurally matches golden fixture (LocalAccounts + OOBE + hostname)' {
        $golden = [xml](Get-Content -LiteralPath $script:GoldenUnattend -Raw)
        $actual = [xml]$script:XmlText
        $g = script:Get-StructuralUnattendShape -Doc $golden
        $a = script:Get-StructuralUnattendShape -Doc $actual
        $a.ComputerName | Should -Be $g.ComputerName
        $a.HasOobe | Should -Be $g.HasOobe
        $a.HideLocalAccountScreen | Should -Be $g.HideLocalAccountScreen
        $a.LocalAccountNames | Should -Be $g.LocalAccountNames
        $a.LocalAccountGroups | Should -Be $g.LocalAccountGroups
        $a.PlainTextFlags | Should -Be $g.PlainTextFlags
        $a.HasPasswordValues | Should -Be $g.HasPasswordValues
    }

    It 'rejects empty passwords' {
        $plan = script:New-TestPlan
        {
            New-BaremetalUnattendXml -Plan $plan -ResolvedPasswords @{ BMAdmin = '' }
        } | Should -Throw -ExpectedMessage '*Empty*'
    }
}

Describe 'Secret sink and Unattend generate' {
    It 'writes generated passwords to SecretSinkRoot, never to provision logs' {
        $plan = script:New-TestPlan -NonInteractive
        $cleanup = [System.Collections.Generic.List[string]]::new()
        $unattendOut = Join-Path $TestDrive 'unattend\unattend.xml'
        $winRoot = Join-Path $TestDrive 'windows-root'
        New-Item -ItemType Directory -Force -Path (Split-Path $unattendOut), $winRoot | Out-Null

        # Isolate provision.log under TestDrive via repo-relative expectation: capture sink file + scan log after.
        $logBefore = if (Test-Path -LiteralPath (Join-Path $script:RepoRoot 'logs\provision.log')) {
            Get-Content -LiteralPath (Join-Path $script:RepoRoot 'logs\provision.log') -Raw -ErrorAction SilentlyContinue
        } else { '' }

        $gen = Invoke-BaremetalUnattendGenerate `
            -Plan $plan `
            -WindowsRoot $winRoot `
            -SecretSinkRoot $script:SecretSinkRoot `
            -UnattendOutputPath $unattendOut `
            -CleanupPaths $cleanup

        $gen.AccountCount | Should -Be 1
        Test-Path -LiteralPath $gen.UnattendPath | Should -BeTrue
        @($gen.SecretPaths).Count | Should -Be 1
        Test-Path -LiteralPath $gen.SecretPaths[0] | Should -BeTrue
        $gen.SecretPaths[0] | Should -Match ([regex]::Escape($script:SecretSinkRoot))

        $plain = (Get-Content -LiteralPath $gen.SecretPaths[0] -Raw).Trim()
        $plain.Length | Should -BeGreaterThan 11

        # Password must not appear in engine provision.log (repo logs/)
        $logPath = Join-Path $script:RepoRoot 'logs\provision.log'
        if (Test-Path -LiteralPath $logPath) {
            $logAfter = Get-Content -LiteralPath $logPath -Raw
            $newLog = if ($logBefore) { $logAfter.Substring([Math]::Min($logBefore.Length, $logAfter.Length)) } else { $logAfter }
            $newLog | Should -Not -Match ([regex]::Escape($plain))
            $newLog | Should -Match 'value not logged'
        }

        # XML must be well-formed with LocalAccounts; plaintext absent from XML
        $xmlText = Get-Content -LiteralPath $gen.UnattendPath -Raw
        { [xml]$xmlText } | Should -Not -Throw
        $xmlText | Should -Match 'LocalAccounts'
        $xmlText | Should -Match 'BMAdmin'
        $xmlText | Should -Not -Match ([regex]::Escape($plain))

        # Durable plan still has no plaintext Password
        $plan.Accounts[0].PSObject.Properties.Name | Should -Not -Contain 'Password'
        $plan.Accounts[0].PasswordReference.Path | Should -Be $gen.SecretPaths[0]

        # CleanupPaths includes unattend + sink
        @($cleanup) | Should -Contain $gen.UnattendPath
        @($cleanup) | Should -Contain $gen.SecretPaths[0]
    }

    It 'resolves provisioning-media to SecretSinkRoot (not a hard-coded drive letter)' {
        $sec = ConvertTo-SecureString -String 'NotARealPassword-12' -AsPlainText -Force
        $sink = Write-BaremetalSecretSink -Name 'acct:BMAdmin:password' -Secret $sec -Destination 'provisioning-media' -SinkRoot $script:SecretSinkRoot
        $sink.Destination | Should -Be 'provisioning-media'
        $sink.Path | Should -Match ([regex]::Escape($script:SecretSinkRoot))
        $sink.Path | Should -Not -Match '^[A-Za-z]:\\secrets\\acct'
        # Remap drive-letter destination
        $sink2 = Write-BaremetalSecretSink -Name 'acct:remap:password' -Secret $sec -Destination 'E:\passwords' -SinkRoot $script:SecretSinkRoot
        $sink2.Path | Should -Match ([regex]::Escape($script:SecretSinkRoot))
        $sink2.Path | Should -Not -Match '^E:\\'
    }
}

Describe 'NonInteractive forbids password.output=console (Unattend stage)' {
    It 'plan builder hard-errors (regression)' {
        {
            Invoke-BaremetalProvision `
                -Profile $script:ConsoleProfile `
                -NonInteractive `
                -WhatIf `
                -ExpectedDiskSerial 'BMTEST001' `
                -SessionRoot $script:SessionRoot `
                -PersistentRoot $script:PersistentRoot
        } | Should -Throw -ExpectedMessage '*console*'
    }

    It 'Unattend generate hard-errors when Plan.NonInteractive and output=console' {
        $profile = Resolve-BaremetalProfile -Path $script:ConsoleProfile
        # Build without NonInteractive so plan construction succeeds, then flip the flag.
        $plan = New-BaremetalProvisionPlan -Profile $profile -ExpectedDiskSerial 'BMTEST001'
        $plan.NonInteractive = $true
        $plan.Accounts[0].PasswordOutput | Should -Be 'console'

        {
            Invoke-BaremetalUnattendGenerate `
                -Plan $plan `
                -SecretSinkRoot $script:SecretSinkRoot `
                -UnattendOutputPath (Join-Path $TestDrive 'console-unattend.xml')
        } | Should -Throw -ExpectedMessage '*console*'
    }

    It 'Unattend stage returns Failed when NonInteractive plan has console output' {
        $profile = Resolve-BaremetalProfile -Path $script:ConsoleProfile
        $plan = New-BaremetalProvisionPlan -Profile $profile -ExpectedDiskSerial 'BMTEST001'
        $plan.NonInteractive = $true
        $result = Invoke-BaremetalUnattendStage `
            -Plan $plan `
            -SecretSinkRoot $script:SecretSinkRoot `
            -UnattendOutputPath (Join-Path $TestDrive 'stage-console-unattend.xml')
        $result.Status | Should -Be 'Failed'
        $result.Message | Should -Match 'console'
    }
}

Describe 'cleanup_unattend_secrets removes CleanupPaths' {
    It 'removes listed temp unattend and secret files when policy is true' {
        $plan = script:New-TestPlan
        $plan.Security.CleanupUnattendSecrets = $true
        $dir = Join-Path $TestDrive 'cleanup-paths'
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        $unattend = Join-Path $dir 'unattend.xml'
        $secret = Join-Path $dir 'acct_BMAdmin_password.txt'
        Set-Content -LiteralPath $unattend -Value '<unattend/>' -Encoding UTF8
        Set-Content -LiteralPath $secret -Value 'temporary-secret' -Encoding UTF8

        $result = Invoke-BaremetalCleanupStage -Plan $plan -CleanupPaths @($unattend, $secret)
        $result.Status | Should -Be 'Succeeded'
        $result.Details.RemovedCount | Should -Be 2
        Test-Path -LiteralPath $unattend | Should -BeFalse
        Test-Path -LiteralPath $secret | Should -BeFalse
    }

    It 'skips removal when cleanup_unattend_secrets is false' {
        $plan = script:New-TestPlan
        $plan.Security.CleanupUnattendSecrets = $false
        $plan.Security.cleanup_unattend_secrets = $false
        $path = Join-Path $TestDrive 'cleanup-skip\keep.xml'
        New-Item -ItemType Directory -Force -Path (Split-Path $path) | Out-Null
        Set-Content -LiteralPath $path -Value '<unattend/>' -Encoding UTF8

        $result = Invoke-BaremetalCleanupStage -Plan $plan -CleanupPaths @($path)
        $result.Status | Should -Be 'Succeeded'
        $result.Details.Enabled | Should -BeFalse
        Test-Path -LiteralPath $path | Should -BeTrue
    }

    It 'marks Panther copies under WindowsRoot for cleanup during generate' {
        $plan = script:New-TestPlan -NonInteractive
        $cleanup = [System.Collections.Generic.List[string]]::new()
        $winRoot = Join-Path $TestDrive 'panther-win'
        $null = Invoke-BaremetalUnattendGenerate `
            -Plan $plan `
            -WindowsRoot $winRoot `
            -SecretSinkRoot $script:SecretSinkRoot `
            -CleanupPaths $cleanup

        $joined = @($cleanup) -join '|'
        $joined | Should -Match 'Panther'
        $joined | Should -Match 'unattend'
        $joined | Should -Match 'Autounattend'
    }
}
