# Wave 1 unit tests for baremetal engine contracts.
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }

BeforeAll {
    $repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    Import-Module (Join-Path $repoRoot 'engine\Baremetal.psd1') -Force
    $script:DemoProfile = Join-Path $repoRoot 'profiles\demo.yaml'
    $script:SessionRoot = Join-Path $TestDrive 'session'
    $script:PersistentRoot = Join-Path $TestDrive 'persistent'
    New-Item -ItemType Directory -Force -Path $script:SessionRoot, $script:PersistentRoot | Out-Null
}

Describe 'Stage WhatIf contracts' {
    It 'disk/image/unattend/boot return WhatIf status under -WhatIfPass' {
        $profile = Resolve-BaremetalProfile -Path $script:DemoProfile
        $plan = New-BaremetalProvisionPlan -Profile $profile -ExpectedDiskSerial 'BMTEST001'
        (Invoke-BaremetalDiskStage -Plan $plan -WhatIfPass).Status | Should -Be 'WhatIf'
        (Invoke-BaremetalImageStage -Plan $plan -WhatIfPass).Status | Should -Be 'WhatIf'
        (Invoke-BaremetalUnattendStage -Plan $plan -WhatIfPass).Status | Should -Be 'WhatIf'
        (Invoke-BaremetalBootStage -Plan $plan -WhatIfPass).Status | Should -Be 'WhatIf'
    }
}

Describe 'Persistent state safety' {
    It 'refuses resume on diskSerial mismatch' {
        $state = New-BaremetalStateObject -ProfileHash 'abc' -DiskSerial 'SERIAL-A' -CurrentStage 'DISK_APPLIED'
        $null = Save-BaremetalState -State $state -Store Persistent -PersistentRoot $script:PersistentRoot
        {
            Load-BaremetalState -Store Persistent -PersistentRoot $script:PersistentRoot -ExpectedDiskSerial 'SERIAL-B'
        } | Should -Throw -ExpectedMessage '*mismatch*'
    }

    It 'refuses unsupported schemaVersion' {
        $badPath = Join-Path $script:SessionRoot 'state.json'
        '{"schemaVersion":99,"engineVersion":"0.1.0","diskSerial":"X","currentStage":"PRECHECK_OK","completedStages":[]}' |
            Set-Content -LiteralPath $badPath -Encoding UTF8
        {
            Load-BaremetalState -Store Session -SessionRoot $script:SessionRoot
        } | Should -Throw -ExpectedMessage '*schemaVersion*'
    }
}

Describe 'ConvertFrom-BaremetalYaml (YamlDotNet)' {
    It 'parses nested maps and lists' {
        $obj = ConvertFrom-BaremetalYaml @'
name: t
items:
  - a
  - b
nested:
  k: 1
'@
        $obj.name | Should -Be 't'
        @($obj.items).Count | Should -Be 2
        $obj.nested.k | Should -Be 1
    }
}

Describe 'NonInteractive AllowDestructive guard' {
    It 'requires ExpectedDiskSerial when NonInteractive + AllowDestructive' {
        {
            Invoke-BaremetalProvision `
                -Profile $script:DemoProfile `
                -NonInteractive `
                -AllowDestructive
        } | Should -Throw -ExpectedMessage '*ExpectedDiskSerial*'
    }
}
