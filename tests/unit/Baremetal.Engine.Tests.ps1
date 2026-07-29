# Wave 1 engine contract tests (English).
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }

BeforeAll {
    $repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    Import-Module (Join-Path $repoRoot 'engine\Baremetal.psd1') -Force

    $script:DemoProfile = Join-Path $repoRoot 'profiles\demo.yaml'
    $script:BadProfile = Join-Path $repoRoot 'tests\fixtures\bad-profile.yaml'
    $script:ConsoleProfile = Join-Path $repoRoot 'tests\fixtures\console-password.yaml'
    $script:SessionRoot = Join-Path $TestDrive 'session'
    $script:PersistentRoot = Join-Path $TestDrive 'persistent'
    New-Item -ItemType Directory -Force -Path $script:SessionRoot, $script:PersistentRoot | Out-Null
}

Describe 'Resolve-BaremetalProfile' {
    It 'loads demo.yaml and validates schema' {
        $p = Resolve-BaremetalProfile -Path $script:DemoProfile
        $p.Name | Should -Be 'demo-local'
        $p.Disk.layout | Should -Be 'efi-single'
        $p.Disk.selector.bus_type | Should -Be 'virtio'
        $p.Image.kind | Should -Be 'synthetic'
        @($p.Users).Count | Should -Be 1
        $p.Users[0].name | Should -Be 'BMAdmin'
        $p.Users[0].password.mode | Should -Be 'generated'
        $p.Users[0].password.output | Should -Be 'file'
        $p.Security.cleanup_unattend_secrets | Should -BeTrue
    }

    It 'rejects a bad profile that violates schema rules' {
        { Resolve-BaremetalProfile -Path $script:BadProfile } |
            Should -Throw -ExpectedMessage '*schema validation failed*'
    }

    It 'rejects type:wim with an .iso image.path' {
        $isoProfile = Join-Path $TestDrive 'wim-iso-path.yaml'
        @'
name: wim-iso-bad
disk:
  selector:
    bus_type: any
    minimum_size_gib: 32
  layout: efi-single
image:
  kind: windows
  type: wim
  path: C:\Downloads\windows-10.iso
  index: 1
'@ | Set-Content -LiteralPath $isoProfile -Encoding UTF8

        { Resolve-BaremetalProfile -Path $isoProfile } |
            Should -Throw -ExpectedMessage '*.iso*'
    }
}

Describe 'New-BaremetalProvisionPlan image.path contract' {
    It 'rejects PlanOut build when image.path ends with .iso' {
        $profile = [pscustomobject]@{
            Name     = 'iso-plan'
            Hostname = 'BM-{{ serial }}'
            Disk     = [pscustomobject]@{
                layout   = 'efi-single'
                selector = [pscustomobject]@{
                    bus_type          = 'any'
                    minimum_size_gib  = 32
                    exclude_removable = $true
                    exclude_winpe_media = $true
                    serial            = $null
                }
            }
            Image    = [pscustomobject]@{
                kind  = 'windows'
                type  = 'wim'
                path  = 'C:\Users\Arsha\Downloads\windows-10.iso'
                index = 1
            }
            Users    = @()
            Security = [pscustomobject]@{ cleanup_unattend_secrets = $true }
            Oobe     = $null
            SourcePath = $null
        }

        { New-BaremetalProvisionPlan -Profile $profile -ExpectedDiskSerial 'BMTEST001' } |
            Should -Throw -ExpectedMessage '*.iso*'
    }
}

Describe 'Templating and AccountPlan' {
    It 'expands {{ serial }} and keeps password as reference (not plaintext)' {
        $profile = Resolve-BaremetalProfile -Path $script:DemoProfile
        $plan = New-BaremetalProvisionPlan -Profile $profile -ExpectedDiskSerial 'BMTEST001'
        $plan.Hostname | Should -Be 'BM-BMTEST001'
        $plan.TargetDiskSerial | Should -Be 'BMTEST001'
        $plan.Accounts[0].PasswordMode | Should -Be 'generated'
        $plan.Accounts[0].PasswordOutput | Should -Be 'file'
        $plan.Accounts[0].PasswordDestination | Should -Be 'provisioning-media'
        $plan.Accounts[0].PasswordReference.Id | Should -Match 'BMAdmin'
        $plan.Accounts[0].PSObject.Properties.Name | Should -Not -Contain 'Password'
        ($plan | ConvertTo-Json -Depth 8) | Should -Not -Match '(?i)"Password"\s*:\s*"[^"]{8,}"'
    }
}

Describe 'Invoke-BaremetalProvision WhatIf and NonInteractive' {
    It 'WhatIf writes PlanOut JSON and claims no destructive work' {
        $planPath = Join-Path $TestDrive 'plan.json'
        $result = Invoke-BaremetalProvision `
            -Profile $script:DemoProfile `
            -WhatIf `
            -PlanOut $planPath `
            -ExpectedDiskSerial 'BMTEST001' `
            -SessionRoot $script:SessionRoot `
            -PersistentRoot $script:PersistentRoot

        $result.WhatIf | Should -BeTrue
        $result.Success | Should -BeTrue
        Test-Path -LiteralPath $planPath | Should -BeTrue
        $json = Get-Content -LiteralPath $planPath -Raw | ConvertFrom-Json
        $json.Hostname | Should -Be 'BM-BMTEST001'
        $json.TargetDiskSerial | Should -Be 'BMTEST001'
        @($json.Operations).Count | Should -BeGreaterThan 0
    }

    It 'hard-errors when NonInteractive and password.output=console' {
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
}

Describe 'Session state API' {
    It 'saves and loads session state with schemaVersion 1 and engineVersion 0.1.0' {
        $state = New-BaremetalStateObject -ProfileHash 'abc' -DiskSerial 'BMTEST001' -CurrentStage 'PRECHECK_OK' -CompletedStages @('precheck')
        $path = Save-BaremetalState -State $state -Store Session -SessionRoot $script:SessionRoot
        Test-Path -LiteralPath $path | Should -BeTrue
        $loaded = Load-BaremetalState -Store Session -SessionRoot $script:SessionRoot -ExpectedDiskSerial 'BMTEST001'
        $loaded.schemaVersion | Should -Be 1
        $loaded.engineVersion | Should -Be '0.1.0'
        $loaded.diskSerial | Should -Be 'BMTEST001'
        $loaded.currentStage | Should -Be 'PRECHECK_OK'
    }
}
