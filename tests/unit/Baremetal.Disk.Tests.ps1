# Wave 2 Disk stage unit tests — safety gates + efi-single dry paths.
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }

BeforeAll {
    $repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    Import-Module (Join-Path $repoRoot 'engine\Baremetal.psd1') -Force
    $script:DemoProfile = Join-Path $repoRoot 'profiles\demo.yaml'

    function New-TestDisk {
        param(
            [int]$Number = 1,
            [string]$SerialNumber = 'BMTEST001',
            [string]$BusType = 'FileBackedVirtual',
            [double]$SizeGib = 32,
            [bool]$IsRemovable = $false,
            [bool]$IsWinPeMedia = $false,
            [bool]$IsBoot = $false,
            [bool]$IsSystem = $false,
            [string]$Model = 'TestDisk'
        )
        [pscustomobject]@{
            Number         = $Number
            SerialNumber   = $SerialNumber
            BusType        = $BusType
            SizeBytes      = [uint64]([math]::Round($SizeGib * 1GB))
            SizeGib        = $SizeGib
            FriendlyName   = $Model
            Model          = $Model
            PartitionStyle = 'RAW'
            IsOffline      = $false
            IsBoot         = $IsBoot
            IsSystem       = $IsSystem
            IsRemovable    = $IsRemovable
            IsWinPeMedia   = $IsWinPeMedia
        }
    }

    function New-TestDiskPlan {
        param(
            [string]$BusType = 'virtio',
            [double]$MinimumSizeGib = 8,
            [bool]$ExcludeRemovable = $true,
            [bool]$ExcludeWinPeMedia = $true,
            [string]$ExpectedSerial = 'BMTEST001',
            [switch]$NonInteractive,
            [switch]$AllowDestructive
        )
        [pscustomobject]@{
            PSTypeName        = 'Baremetal.DiskPlan'
            BusType           = $BusType
            MinimumSizeGib    = $MinimumSizeGib
            ExcludeRemovable  = $ExcludeRemovable
            ExcludeWinPeMedia = $ExcludeWinPeMedia
            Layout            = 'efi-single'
            ExpectedSerial    = $ExpectedSerial
            AllowDestructive  = [bool]$AllowDestructive
            NonInteractive    = [bool]$NonInteractive
            Operations        = @()
        }
    }

    $script:IsAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
        [Security.Principal.WindowsBuiltInRole]::Administrator
    )
    $script:HasNewVhd = $null -ne (Get-Command New-VHD -ErrorAction SilentlyContinue)
}

Describe 'Get-BaremetalDiskInventory InventoryOverride' {
    It 'returns override disks without calling live Get-Disk' {
        $fake = New-TestDisk -Number 99 -SerialNumber 'OVERRIDE1'
        $inv = Get-BaremetalDiskInventory -InventoryOverride @($fake)
        @($inv).Count | Should -Be 1
        $inv[0].SerialNumber | Should -Be 'OVERRIDE1'
        $inv[0].Number | Should -Be 99
    }
}

Describe 'Select-BaremetalTargetDisk safety gates' {
    It 'excludes removable disks when exclude_removable is true' {
        $plan = New-TestDiskPlan
        $inv = @(
            (New-TestDisk -Number 1 -SerialNumber 'REMOVABLE1' -BusType 'FileBackedVirtual' -IsRemovable $true),
            (New-TestDisk -Number 2 -SerialNumber 'BMTEST001' -BusType 'FileBackedVirtual' -IsRemovable $false)
        )
        $target = Select-BaremetalTargetDisk -DiskPlan $plan -Inventory $inv -ExpectedDiskSerial 'BMTEST001'
        $target.SerialNumber | Should -Be 'BMTEST001'
        $target.Number | Should -Be 2
    }

    It 'refuses when only removable candidates remain' {
        $plan = New-TestDiskPlan -ExpectedSerial ''
        $inv = @(
            (New-TestDisk -Number 1 -SerialNumber 'USB1' -BusType 'FileBackedVirtual' -IsRemovable $true)
        )
        {
            Select-BaremetalTargetDisk -DiskPlan $plan -Inventory $inv
        } | Should -Throw -ExpectedMessage '*No disks matched*'
    }

    It 'excludes WinPE / boot / system media when exclude_winpe_media is true' {
        $plan = New-TestDiskPlan
        $inv = @(
            (New-TestDisk -Number 0 -SerialNumber 'WINPE' -IsWinPeMedia $true),
            (New-TestDisk -Number 1 -SerialNumber 'BOOTDISK' -IsBoot $true),
            (New-TestDisk -Number 2 -SerialNumber 'BMTEST001')
        )
        $target = Select-BaremetalTargetDisk -DiskPlan $plan -Inventory $inv -ExpectedDiskSerial 'BMTEST001'
        $target.SerialNumber | Should -Be 'BMTEST001'
    }

    It 'refuses multi-match when two disks satisfy the selector' {
        $plan = New-TestDiskPlan -ExpectedSerial ''
        $inv = @(
            (New-TestDisk -Number 1 -SerialNumber 'A'),
            (New-TestDisk -Number 2 -SerialNumber 'B')
        )
        {
            Select-BaremetalTargetDisk -DiskPlan $plan -Inventory $inv
        } | Should -Throw -ExpectedMessage '*multi-match*'
    }

    It 'NonInteractive without AllowDestructive fails' {
        $plan = New-TestDiskPlan -NonInteractive
        $inv = @(New-TestDisk -SerialNumber 'BMTEST001')
        {
            Select-BaremetalTargetDisk -DiskPlan $plan -Inventory $inv -ExpectedDiskSerial 'BMTEST001'
        } | Should -Throw -ExpectedMessage '*AllowDestructive*'
    }

    It 'ExpectedDiskSerial mismatch fails under NonInteractive' {
        $plan = New-TestDiskPlan -NonInteractive -AllowDestructive
        $inv = @(New-TestDisk -SerialNumber 'OTHERSERIAL')
        {
            Select-BaremetalTargetDisk -DiskPlan $plan -Inventory $inv -ExpectedDiskSerial 'BMTEST001'
        } | Should -Throw -ExpectedMessage '*ExpectedDiskSerial*'
    }

    It 'selects the single matching serial under NonInteractive + AllowDestructive' {
        $plan = New-TestDiskPlan -NonInteractive -AllowDestructive
        $inv = @(
            (New-TestDisk -Number 1 -SerialNumber 'NOPE'),
            (New-TestDisk -Number 2 -SerialNumber 'BMTEST001')
        )
        $target = Select-BaremetalTargetDisk -DiskPlan $plan -Inventory $inv -ExpectedDiskSerial 'BMTEST001'
        $target.Number | Should -Be 2
    }
}

Describe 'Confirm-BaremetalDiskErase' {
    BeforeAll {
        $script:Target = New-TestDisk -SerialNumber 'BMTEST001'
    }

    It 'accepts ConfirmResponse matching ERASE-serial phrase' {
        $ok = Confirm-BaremetalDiskErase -TargetDisk $script:Target -ConfirmResponse 'ERASE-BMTEST001'
        $ok | Should -BeTrue
    }

    It 'rejects wrong ConfirmResponse' {
        {
            Confirm-BaremetalDiskErase -TargetDisk $script:Target -ConfirmResponse 'ERASE-WRONG'
        } | Should -Throw -ExpectedMessage '*confirmation failed*'
    }

    It 'NonInteractive without AllowDestructive fails' {
        {
            Confirm-BaremetalDiskErase -TargetDisk $script:Target -NonInteractive
        } | Should -Throw -ExpectedMessage '*AllowDestructive*'
    }

    It 'NonInteractive with mismatched ExpectedDiskSerial fails' {
        {
            Confirm-BaremetalDiskErase `
                -TargetDisk $script:Target `
                -NonInteractive `
                -AllowDestructive `
                -ExpectedDiskSerial 'OTHER'
        } | Should -Throw -ExpectedMessage '*ExpectedDiskSerial*'
    }

    It 'NonInteractive with AllowDestructive + matching serial succeeds' {
        $ok = Confirm-BaremetalDiskErase `
            -TargetDisk $script:Target `
            -NonInteractive `
            -AllowDestructive `
            -ExpectedDiskSerial 'BMTEST001'
        $ok | Should -BeTrue
    }
}

Describe 'efi-single diskpart script / WhatIf dry path' {
    It 'New-BaremetalEfiSingleDiskpartScript emits EFI + MSR + Windows steps' {
        $script = New-BaremetalEfiSingleDiskpartScript -DiskNumber 3 -EfiSizeMb 260 -MsrSizeMb 16
        $script | Should -Match 'select disk 3'
        $script | Should -Match 'clean'
        $script | Should -Match 'convert gpt'
        $script | Should -Match 'create partition efi size=260'
        $script | Should -Match 'format fs=fat32 label=EFI quick'
        $script | Should -Match 'create partition msr size=16'
        $script | Should -Match 'create partition primary'
        $script | Should -Match 'format fs=ntfs label=Windows quick'
    }

    It 'rejects EFI size outside 100-260 MB' {
        { New-BaremetalEfiSingleDiskpartScript -DiskNumber 1 -EfiSizeMb 50 } | Should -Throw
        { Invoke-BaremetalEfiSingleLayout -DiskNumber 1 -DiskSerial 'X' -EfiSizeMb 300 -WhatIfPass } | Should -Throw -ExpectedMessage '*EFI size*'
    }

    It 'WhatIfPass returns layout metadata and DiskpartScript without touching disks' {
        $result = Invoke-BaremetalEfiSingleLayout -DiskNumber 7 -DiskSerial 'BMTEST001' -WhatIfPass `
            -EfiMountPath 'C:\mount\efi' -WindowsMountPath 'C:\mount\windows'
        $result.WhatIf | Should -BeTrue
        $result.Layout | Should -Be 'efi-single'
        $result.EfiSizeMb | Should -Be 260
        $result.MsrSizeMb | Should -Be 16
        $result.DiskpartScript | Should -Match 'create partition efi'
        $result.DiskpartScript | Should -Match 'create partition msr'
    }
}

Describe 'Invoke-BaremetalDiskStage with InventoryOverride' {
    BeforeAll {
        $profile = Resolve-BaremetalProfile -Path $script:DemoProfile
        $script:PlanNi = New-BaremetalProvisionPlan `
            -Profile $profile `
            -ExpectedDiskSerial 'BMTEST001' `
            -NonInteractive `
            -AllowDestructive
        $script:PlanNiNoAllow = New-BaremetalProvisionPlan `
            -Profile $profile `
            -ExpectedDiskSerial 'BMTEST001' `
            -NonInteractive
        $script:PlanInteractive = New-BaremetalProvisionPlan `
            -Profile $profile `
            -ExpectedDiskSerial 'BMTEST001'
    }

    It 'WhatIfPass succeeds with override inventory and never wipes' {
        $inv = @(New-TestDisk -SerialNumber 'BMTEST001')
        $r = Invoke-BaremetalDiskStage -Plan $script:PlanInteractive -WhatIfPass -InventoryOverride $inv
        $r.Status | Should -Be 'WhatIf'
        $r.Details.Serial | Should -Be 'BMTEST001'
        $r.Details.Layout | Should -Be 'efi-single'
    }

    It 'NonInteractive without AllowDestructive returns Failed' {
        $inv = @(New-TestDisk -SerialNumber 'BMTEST001')
        $r = Invoke-BaremetalDiskStage -Plan $script:PlanNiNoAllow -InventoryOverride $inv
        $r.Status | Should -Be 'Failed'
        $r.Message | Should -Match 'AllowDestructive'
    }

    It 'ExpectedDiskSerial mismatch returns Failed' {
        $inv = @(New-TestDisk -SerialNumber 'WRONG')
        $r = Invoke-BaremetalDiskStage -Plan $script:PlanNi -InventoryOverride $inv
        $r.Status | Should -Be 'Failed'
        $r.Message | Should -Match 'ExpectedDiskSerial'
    }

    It 'multi-match returns Failed' {
        $plan = New-BaremetalProvisionPlan -Profile (Resolve-BaremetalProfile -Path $script:DemoProfile) -ExpectedDiskSerial ''
        # Clear expected so both virtio-matching disks remain candidates
        $plan.Disk.ExpectedSerial = ''
        $plan.TargetDiskSerial = ''
        $inv = @(
            (New-TestDisk -Number 1 -SerialNumber 'A'),
            (New-TestDisk -Number 2 -SerialNumber 'B')
        )
        $r = Invoke-BaremetalDiskStage -Plan $plan -InventoryOverride $inv -ConfirmResponse 'nope'
        $r.Status | Should -Be 'Failed'
        $r.Message | Should -Match 'multi-match'
    }

    It 'wrong ConfirmResponse returns Failed (interactive ERASE path)' {
        $inv = @(New-TestDisk -SerialNumber 'BMTEST001')
        $r = Invoke-BaremetalDiskStage `
            -Plan $script:PlanInteractive `
            -InventoryOverride $inv `
            -ConfirmResponse 'ERASE-WRONG'
        $r.Status | Should -Be 'Failed'
        $r.Message | Should -Match 'confirmation failed'
    }
}

Describe 'efi-single VHDx integration' -Skip:(-not ($script:IsAdmin -and $script:HasNewVhd)) {
    It 'applies EFI + MSR + Windows on a temporary VHDx' {
        $vhdPath = Join-Path $TestDrive 'baremetal-disk-test.vhdx'
        $efiMount = Join-Path $TestDrive 'mnt-efi'
        $winMount = Join-Path $TestDrive 'mnt-windows'
        New-Item -ItemType Directory -Force -Path $efiMount, $winMount | Out-Null

        $vhd = $null
        try {
            $vhd = New-BaremetalTestVhd -Path $vhdPath -SizeBytes 8GB -SerialNumber 'BMVHD001'
            $layout = Invoke-BaremetalEfiSingleLayout `
                -DiskNumber $vhd.DiskNumber `
                -DiskSerial $vhd.SerialNumber `
                -EfiMountPath $efiMount `
                -WindowsMountPath $winMount `
                -Confirm:$false

            $layout.Layout | Should -Be 'efi-single'
            $parts = @(Get-Partition -DiskNumber $vhd.DiskNumber)
            $parts.Count | Should -BeGreaterOrEqual 3
            $gptTypes = @($parts | ForEach-Object { [string]$_.GptType })
            # EFI, MSR, Basic data
            ($gptTypes -contains '{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}') | Should -BeTrue
            ($gptTypes -contains '{e3c9e316-0b5c-4db8-817d-f92df00215ae}') | Should -BeTrue
            ($gptTypes -contains '{ebd0a0a2-b9e5-4433-87c0-68b6b72699c7}') | Should -BeTrue
            Test-Path -LiteralPath (Join-Path $efiMount 'EFI\Baremetal') | Should -BeTrue
        }
        finally {
            if ($vhdPath) { Remove-BaremetalTestVhd -Path $vhdPath }
        }
    }
}

Describe 'Wave1 Disk exports preserved' {
    It 'exports Select-BaremetalTargetDisk and Invoke-BaremetalDiskStage' {
        Get-Command Select-BaremetalTargetDisk -Module Baremetal | Should -Not -BeNullOrEmpty
        Get-Command Invoke-BaremetalDiskStage -Module Baremetal | Should -Not -BeNullOrEmpty
        Get-Command New-BaremetalEfiSingleDiskpartScript -Module Baremetal | Should -Not -BeNullOrEmpty
        Get-Command Confirm-BaremetalDiskErase -Module Baremetal | Should -Not -BeNullOrEmpty
    }
}
