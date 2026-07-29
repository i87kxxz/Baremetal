# Wave 2 tests (stable)
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }

BeforeAll {
    $repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    Import-Module (Join-Path $repoRoot 'engine\Baremetal.psd1') -Force
    $script:RepoRoot = $repoRoot
    $script:DemoProfile = Join-Path $repoRoot 'profiles\demo.yaml'
    $script:SessionRoot = Join-Path $TestDrive 'session'
    $script:PersistentRoot = Join-Path $TestDrive 'persistent'
    $script:SinkRoot = Join-Path $TestDrive 'secrets'
    $script:SyntheticRoot = Join-Path $repoRoot 'tests\fixtures\synthetic-root'
    New-Item -ItemType Directory -Force -Path $script:SessionRoot, $script:PersistentRoot, $script:SinkRoot | Out-Null
    if (-not (Test-Path -LiteralPath (Join-Path $script:SyntheticRoot 'Baremetal\FIXTURE'))) {
        $null = New-BaremetalFixtureWimContent -Root $script:SyntheticRoot
    }
}

Describe 'Disk selector safety' {
    It 'refuses multi-match' {
        $profile = Resolve-BaremetalProfile -Path $script:DemoProfile
        $plan = New-BaremetalProvisionPlan -Profile $profile -ExpectedDiskSerial 'BMTEST001'
        $plan.Disk.ExpectedSerial = ''
        $d1 = [pscustomobject]@{
            Number = 42; SerialNumber = 'AAA'; BusType = 'FileBackedVirtual'; SizeBytes = [uint64](20GB); SizeGib = 20.0
            FriendlyName = 'A'; Model = 'A'; PartitionStyle = 'RAW'; IsOffline = $false; IsBoot = $false; IsSystem = $false; IsRemovable = $false; IsWinPeMedia = $false
        }
        $d2 = [pscustomobject]@{
            Number = 43; SerialNumber = 'BBB'; BusType = 'FileBackedVirtual'; SizeBytes = [uint64](20GB); SizeGib = 20.0
            FriendlyName = 'B'; Model = 'B'; PartitionStyle = 'RAW'; IsOffline = $false; IsBoot = $false; IsSystem = $false; IsRemovable = $false; IsWinPeMedia = $false
        }
        { Select-BaremetalTargetDisk -DiskPlan $plan.Disk -Inventory @($d1, $d2) -ExpectedDiskSerial '' } | Should -Throw -ExpectedMessage '*multi-match*'
    }

    It 'NonInteractive requires AllowDestructive' {
        $fake = [pscustomobject]@{ Number = 42; SerialNumber = 'BMTEST001'; FriendlyName = 'fake'; SizeGib = 20; Model = 'fake' }
        { Confirm-BaremetalDiskErase -TargetDisk $fake -NonInteractive -ExpectedDiskSerial 'BMTEST001' } |
            Should -Throw -ExpectedMessage '*AllowDestructive*'
    }

    It 'accepts interactive ERASE-serial via ConfirmResponse' {
        $fake = [pscustomobject]@{ Number = 42; SerialNumber = 'BMTEST001'; FriendlyName = 'fake'; SizeGib = 20; Model = 'fake' }
        $ok = Confirm-BaremetalDiskErase -TargetDisk $fake -ConfirmResponse 'ERASE-BMTEST001'
        $ok | Should -BeTrue
    }
}

Describe 'Unattend + cleanup' {
    It 'generates unattend XML with local account' {
        $profile = Resolve-BaremetalProfile -Path $script:DemoProfile
        $plan = New-BaremetalProvisionPlan -Profile $profile -ExpectedDiskSerial 'BMTEST001' -NonInteractive -AllowDestructive
        $xml = New-BaremetalUnattendXml -Plan $plan -ResolvedPasswords @{ BMAdmin = 'TestP@ssw0rd-NotReal' }
        $xml | Should -Match 'BMAdmin'
        $xml | Should -Match 'LocalAccounts'
        $null = [xml]$xml
    }

    It 'writes secret sink and cleanup removes unattend' {
        $profile = Resolve-BaremetalProfile -Path $script:DemoProfile
        $plan = New-BaremetalProvisionPlan -Profile $profile -ExpectedDiskSerial 'BMTEST001' -NonInteractive -AllowDestructive
        $winRoot = Join-Path $TestDrive 'winroot'
        New-Item -ItemType Directory -Force -Path (Join-Path $winRoot 'Windows\Panther') | Out-Null
        $cleanup = [System.Collections.Generic.List[string]]::new()
        $result = Invoke-BaremetalUnattendStage -Plan $plan -WindowsRoot $winRoot -SecretSinkRoot $script:SinkRoot -CleanupPaths $cleanup
        $result.Status | Should -Be 'Succeeded'
        $result.Details.PostProvision | Should -Be $null
        Test-Path -LiteralPath (Join-Path $winRoot 'ProgramData\Baremetal\PostProvision') | Should -BeFalse
        $unattend = [string]$result.Details.UnattendPath
        Test-Path -LiteralPath $unattend | Should -BeTrue
        @(Get-ChildItem -LiteralPath $script:SinkRoot -Filter '*.txt').Count | Should -BeGreaterThan 0
        $cleanup.Count | Should -BeGreaterThan 0

        $clean = Invoke-BaremetalCleanupStage -Plan $plan -CleanupPaths @($cleanup.ToArray())
        $clean.Status | Should -Be 'Succeeded'
        Test-Path -LiteralPath $unattend | Should -BeFalse
    }
}

Describe 'Synthetic image + boot' {
    It 'applies synthetic directory and writes boot markers without BCDBoot' {
        $profile = Resolve-BaremetalProfile -Path $script:DemoProfile
        $plan = New-BaremetalProvisionPlan -Profile $profile -ExpectedDiskSerial 'BMTEST001' -NonInteractive -AllowDestructive
        $plan.Image.Path = $script:SyntheticRoot
        $plan.Image.Kind = 'synthetic'

        $win = Join-Path $TestDrive 'apply-win'
        $efi = Join-Path $TestDrive 'apply-efi'
        New-Item -ItemType Directory -Force -Path $win, $efi | Out-Null

        $img = Invoke-BaremetalImageStage -Plan $plan -WindowsRoot $win
        $img.Status | Should -Be 'Succeeded'
        Test-Path -LiteralPath (Join-Path $win 'Baremetal\FIXTURE') | Should -BeTrue
        Test-Path -LiteralPath (Join-Path $win 'Baremetal\IMAGE_APPLIED') | Should -BeTrue

        $boot = Invoke-BaremetalBootStage -Plan $plan -WindowsRoot $win -EfiRoot $efi
        $boot.Status | Should -Be 'Succeeded'
        Test-Path -LiteralPath (Join-Path $efi 'EFI\Baremetal\BOOT_MARKERS') | Should -BeTrue
        $boot.Details.Method | Should -Be 'markers'
    }
}

Describe 'Fixture content helper' {
    It 'creates synthetic root markers' {
        $root = Join-Path $TestDrive 'fx'
        $null = New-BaremetalFixtureWimContent -Root $root
        Test-Path -LiteralPath (Join-Path $root 'Baremetal\FIXTURE') | Should -BeTrue
    }
}
