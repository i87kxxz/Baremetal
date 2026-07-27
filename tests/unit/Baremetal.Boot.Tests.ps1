# Boot stage unit tests (synthetic markers vs windows BCDBoot).
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }

BeforeAll {
    $repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    Import-Module (Join-Path $repoRoot 'engine\Baremetal.psd1') -Force
    $script:DemoProfile = Join-Path $repoRoot 'profiles\demo.yaml'
}

Describe 'Invoke-BaremetalBootConfigure synthetic' {
    It 'skips BCDBoot and writes markers' {
        $win = Join-Path $TestDrive 'syn-win'
        $efi = Join-Path $TestDrive 'syn-efi'
        New-Item -ItemType Directory -Force -Path $win, $efi | Out-Null

        $boot = Invoke-BaremetalBootConfigure -ImageKind 'synthetic' -WindowsRoot $win -EfiRoot $efi
        $boot.Method | Should -Be 'markers'
        $boot.WhatIf | Should -BeFalse
        Test-Path -LiteralPath (Join-Path $efi 'EFI\Baremetal\BOOT_MARKERS') | Should -BeTrue
        Test-Path -LiteralPath (Join-Path $win 'Baremetal\BOOT_CONFIGURED') | Should -BeTrue
        (Get-Content -LiteralPath (Join-Path $efi 'EFI\Baremetal\BOOT_MARKERS') -Raw) | Should -Match 'no-bcdboot'
    }

    It 'Boot stage returns Method=markers for synthetic' {
        $profile = Resolve-BaremetalProfile -Path $script:DemoProfile
        $plan = New-BaremetalProvisionPlan -Profile $profile -ExpectedDiskSerial 'BMTEST001'
        $plan.Image.Kind = 'synthetic'

        $win = Join-Path $TestDrive 'stage-win'
        $efi = Join-Path $TestDrive 'stage-efi'
        New-Item -ItemType Directory -Force -Path $win, $efi | Out-Null

        $result = Invoke-BaremetalBootStage -Plan $plan -WindowsRoot $win -EfiRoot $efi
        $result.Status | Should -Be 'Succeeded'
        $result.Details.Method | Should -Be 'markers'
        $result.Details.Kind | Should -Be 'synthetic'
    }
}

Describe 'Invoke-BaremetalBootConfigure windows' {
    It 'does not attempt BCDBoot when Windows\ is missing' {
        $win = Join-Path $TestDrive 'win-missing'
        $efi = Join-Path $TestDrive 'efi-missing'
        New-Item -ItemType Directory -Force -Path $win, $efi | Out-Null

        { Invoke-BaremetalBootConfigure -ImageKind 'windows' -WindowsRoot $win -EfiRoot $efi } |
            Should -Throw -ExpectedMessage '*Windows*'
    }

    It 'attempts BCDBoot when Windows\ exists (fake bcdboot)' {
        $win = Join-Path $TestDrive 'win-ok'
        $efi = Join-Path $TestDrive 'efi-ok'
        New-Item -ItemType Directory -Force -Path (Join-Path $win 'Windows\System32'), $efi | Out-Null

        $fakeBcd = Join-Path $TestDrive 'fake-bcdboot.cmd'
        Set-Content -LiteralPath $fakeBcd -Value "@echo off`r`nexit /b 0" -Encoding ASCII

        $boot = Invoke-BaremetalBootConfigure -ImageKind 'windows' -WindowsRoot $win -EfiRoot $efi -BcdBootPath $fakeBcd
        $boot.Method | Should -Be 'bcdboot'
        $boot.WhatIf | Should -BeFalse
        Test-Path -LiteralPath (Join-Path $efi 'EFI\Baremetal\BOOT_MARKERS') | Should -BeTrue
        (Get-Content -LiteralPath (Join-Path $efi 'EFI\Baremetal\BOOT_MARKERS') -Raw) | Should -Match 'windows-bcdboot'
    }

    It 'Boot stage fails for windows when Windows\ missing' {
        $profile = Resolve-BaremetalProfile -Path $script:DemoProfile
        $plan = New-BaremetalProvisionPlan -Profile $profile -ExpectedDiskSerial 'BMTEST001'
        $plan.Image.Kind = 'windows'

        $win = Join-Path $TestDrive 'stage-win-missing'
        New-Item -ItemType Directory -Force -Path $win | Out-Null

        $result = Invoke-BaremetalBootStage -Plan $plan -WindowsRoot $win -EfiRoot $win
        $result.Status | Should -Be 'Failed'
        $result.Message | Should -Match 'Windows'
    }
}
