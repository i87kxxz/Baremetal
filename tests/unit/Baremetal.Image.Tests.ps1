# Image stage + fixture WIM unit tests (no retail Windows install.wim required).
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }

BeforeAll {
    $repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    Import-Module (Join-Path $repoRoot 'engine\Baremetal.psd1') -Force
    $script:RepoRoot = $repoRoot
    $script:DemoProfile = Join-Path $repoRoot 'profiles\demo.yaml'
    $script:IsAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
        [Security.Principal.WindowsBuiltInRole]::Administrator
    )
}

Describe 'Invoke-BaremetalImageApply naming and return shape' {
    It 'exports Invoke-BaremetalImageApply (stage call name)' {
        Get-Command Invoke-BaremetalImageApply -ErrorAction Stop | Should -Not -BeNullOrEmpty
    }

    It 'applies synthetic directory and returns Path/Index/Kind/Method/WindowsRoot/MarkerFiles' {
        $src = Join-Path $TestDrive 'fx-src'
        $dst = Join-Path $TestDrive 'fx-dst'
        $null = New-BaremetalFixtureWimContent -Root $src
        New-Item -ItemType Directory -Force -Path $dst | Out-Null

        $plan = [pscustomobject]@{ Path = $src; Index = 1; Kind = 'synthetic' }
        $applied = Invoke-BaremetalImageApply -ImagePlan $plan -WindowsRoot $dst

        $applied.Path | Should -Be $src
        $applied.Index | Should -Be 1
        $applied.Kind | Should -Be 'synthetic'
        $applied.Method | Should -Be 'copy'
        $applied.WindowsRoot | Should -Be $dst
        @($applied.MarkerFiles).Count | Should -BeGreaterThan 0
        Test-Path -LiteralPath (Join-Path $dst 'Baremetal\FIXTURE') | Should -BeTrue
        Test-Path -LiteralPath (Join-Path $dst 'Baremetal\IMAGE_APPLIED') | Should -BeTrue
    }

    It 'Image stage wires Details from apply return shape' {
        $src = Join-Path $TestDrive 'stage-src'
        $dst = Join-Path $TestDrive 'stage-dst'
        $null = New-BaremetalFixtureWimContent -Root $src
        New-Item -ItemType Directory -Force -Path $dst | Out-Null

        $profile = Resolve-BaremetalProfile -Path $script:DemoProfile
        $plan = New-BaremetalProvisionPlan -Profile $profile -ExpectedDiskSerial 'BMTEST001'
        $plan.Image.Path = $src
        $plan.Image.Kind = 'synthetic'
        $plan.Image.Index = 1

        $result = Invoke-BaremetalImageStage -Plan $plan -WindowsRoot $dst
        $result.Status | Should -Be 'Succeeded'
        $result.Details.Path | Should -Be $src
        $result.Details.Index | Should -Be 1
        $result.Details.Kind | Should -Be 'synthetic'
        $result.Details.Method | Should -Be 'copy'
        $result.Details.WindowsRoot | Should -Be $dst
        @($result.Details.MarkerFiles).Count | Should -BeGreaterThan 0
    }
}

Describe 'Fixture WIM Capture + Apply' {
    It 'New-BaremetalCaptureFixtureWim captures via DISM when elevated or DISM allows' {
        $wim = Join-Path $TestDrive 'synthetic.wim'
        $src = Join-Path $TestDrive 'capture-src'
        $null = New-BaremetalFixtureWimContent -Root $src

        $captured = $false
        try {
            $null = New-BaremetalCaptureFixtureWim -OutputPath $wim -SourceRoot $src
            $captured = $true
        }
        catch {
            if (-not $script:IsAdmin) {
                Set-ItResult -Skipped -Because "DISM Capture-Image requires elevation: $($_.Exception.Message)"
                return
            }
            throw
        }

        $captured | Should -BeTrue
        Test-Path -LiteralPath $wim | Should -BeTrue
        (Get-Item -LiteralPath $wim).Length | Should -BeGreaterThan 0
    }

    It 'Capture + Apply folder roundtrip verifies FIXTURE and IMAGE_APPLIED' {
        $wim = Join-Path $TestDrive 'roundtrip.wim'
        $src = Join-Path $TestDrive 'rt-src'
        $applyDir = Join-Path $TestDrive 'rt-apply'
        $null = New-BaremetalFixtureWimContent -Root $src
        New-Item -ItemType Directory -Force -Path $applyDir | Out-Null

        try {
            $null = New-BaremetalCaptureFixtureWim -OutputPath $wim -SourceRoot $src
        }
        catch {
            if (-not $script:IsAdmin) {
                Set-ItResult -Skipped -Because "DISM Capture-Image requires elevation: $($_.Exception.Message)"
                return
            }
            throw
        }

        $plan = [pscustomobject]@{ Path = $wim; Index = 1; Kind = 'synthetic' }
        $applied = Invoke-BaremetalImageApply -ImagePlan $plan -WindowsRoot $applyDir
        $applied.Method | Should -Be 'dism'
        $applied.Path | Should -Be $wim
        Test-Path -LiteralPath (Join-Path $applyDir 'Baremetal\FIXTURE') | Should -BeTrue
        Test-Path -LiteralPath (Join-Path $applyDir 'Baremetal\IMAGE_APPLIED') | Should -BeTrue
        @($applied.MarkerFiles) | Should -Contain (Join-Path $applyDir 'Baremetal\IMAGE_APPLIED')
    }

    It 'optional VHDx layout + apply when admin' {
        if (-not $script:IsAdmin) {
            Set-ItResult -Skipped -Because 'VHDx creation requires elevation'
            return
        }

        $vhdPath = Join-Path $TestDrive 'bm-image-test.vhdx'
        $wim = Join-Path $TestDrive 'vhd.wim'
        $src = Join-Path $TestDrive 'vhd-src'
        $null = New-BaremetalFixtureWimContent -Root $src
        $null = New-BaremetalCaptureFixtureWim -OutputPath $wim -SourceRoot $src

        $vhd = $null
        try {
            $vhd = New-BaremetalTestVhd -Path $vhdPath -SizeBytes 4GB -SerialNumber 'BMIMG001'
            $efi = Join-Path $TestDrive 'vhd-efi'
            $win = Join-Path $TestDrive 'vhd-win'
            New-Item -ItemType Directory -Force -Path $efi, $win | Out-Null
            $layout = Invoke-BaremetalEfiSingleLayout -DiskNumber $vhd.DiskNumber -DiskSerial 'BMIMG001' -EfiMountPath $efi -WindowsMountPath $win
            $plan = [pscustomobject]@{ Path = $wim; Index = 1; Kind = 'synthetic' }
            $null = Invoke-BaremetalImageApply -ImagePlan $plan -WindowsRoot $layout.WindowsMountPath
            Test-Path -LiteralPath (Join-Path $layout.WindowsMountPath 'Baremetal\FIXTURE') | Should -BeTrue
            Test-Path -LiteralPath (Join-Path $layout.WindowsMountPath 'Baremetal\IMAGE_APPLIED') | Should -BeTrue
        }
        finally {
            if ($vhdPath) { Remove-BaremetalTestVhd -Path $vhdPath }
        }
    }
}
