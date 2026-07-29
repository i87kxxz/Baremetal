# Volume path resolve + USB media verify unit tests (no physical USB / no retail ISO).
#Requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }

BeforeAll {
    $repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    Import-Module (Join-Path $repoRoot 'engine\Baremetal.psd1') -Force
    $script:RepoRoot = $repoRoot
    . (Join-Path $repoRoot 'scripts\UsbMediaBootVerify.ps1')
}

Describe 'Resolve-BaremetalVolumePath' {
    It 'exports Resolve-BaremetalVolumePath and Find-BaremetalVolumeRoot' {
        Get-Command Resolve-BaremetalVolumePath -ErrorAction Stop | Should -Not -BeNullOrEmpty
        Get-Command Find-BaremetalVolumeRoot -ErrorAction Stop | Should -Not -BeNullOrEmpty
    }

    It 'passes through normal filesystem paths' {
        $file = Join-Path $TestDrive 'payload.wim'
        Set-Content -LiteralPath $file -Value 'stub' -Encoding UTF8
        $resolved = Resolve-BaremetalVolumePath -Path $file
        $resolved | Should -Be (Resolve-Path -LiteralPath $file).Path
    }

    It 'rejects malformed volume tokens' {
        { Resolve-BaremetalVolumePath -Path 'volume:ONLYLABEL' } | Should -Throw
    }
}

Describe 'USB media script safety surface' {
    It 'invoke-usb-media.ps1 exists and mentions fixed labels' {
        $script = Join-Path $script:RepoRoot 'scripts\invoke-usb-media.ps1'
        Test-Path -LiteralPath $script | Should -BeTrue
        $text = Get-Content -LiteralPath $script -Raw
        $text | Should -Match 'BM_BOOT'
        $text | Should -Match 'BAREMETAL_DATA'
        $text | Should -Match 'ERASE-'
        $text | Should -Match 'MEDIA_OK'
    }

    It 'creates BM_BOOT as ESP GPT type (not Basic Data)' {
        $script = Join-Path $script:RepoRoot 'scripts\invoke-usb-media.ps1'
        $text = Get-Content -LiteralPath $script -Raw
        $text | Should -Match 'c12a7328-f81f-11d2-ba4b-00a0c93ec93b'
        $text | Should -Match 'GptType \$EspGptType'
        $text | Should -Match 'Remove-PartitionDriveLetterEnsured'
        $text | Should -Match 'band 1'
        $text | Should -Match 'UsbMediaBootVerify'
        # Must not claim Basic Data is the long-term boot type.
        $text | Should -Not -Match 'NOT ESP'
        $text | Should -Not -Match 'Do NOT use ESP'
        $text | Should -Not -Match 'Basic Data — NOT ESP'
    }

    It 'UsbMediaBootVerify asserts ESP GUID constant' {
        $helper = Join-Path $script:RepoRoot 'scripts\UsbMediaBootVerify.ps1'
        $text = Get-Content -LiteralPath $helper -Raw
        $text | Should -Match 'c12a7328-f81f-11d2-ba4b-00a0c93ec93b'
        $text | Should -Match 'FAT32'
        $text | Should -Match 'install\.wim'
        $text | Should -Match 'install\.esd'
    }
}

Describe 'Test-BaremetalUsbBootFiles' {
    BeforeEach {
        $script:Boot = Join-Path $TestDrive ('boot-' + [guid]::NewGuid().ToString('N'))
        $script:Data = Join-Path $TestDrive ('data-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path (Join-Path $script:Boot 'EFI\Boot') -Force | Out-Null
        New-Item -ItemType Directory -Path (Join-Path $script:Boot 'sources') -Force | Out-Null
        New-Item -ItemType Directory -Path (Join-Path $script:Data 'Baremetal\profiles') -Force | Out-Null
        New-Item -ItemType Directory -Path (Join-Path $script:Data 'Baremetal\images') -Force | Out-Null
    }

    It 'fails when boot partition is empty (no bootx64 / boot.wim)' {
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\MEDIA_OK') -Value 'ok'
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\profiles\demo.yaml') -Value 'name: demo'
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\images\install.esd') -Value ('x' * 2048)

        $err = Test-BaremetalUsbBootFiles -BootRoot $script:Boot -DataRoot $script:Data
        $err | Should -Not -BeNullOrEmpty
        $err | Should -Match 'missing'
    }

    It 'fails when bootx64 exists but boot.wim is missing' {
        # Large enough to pass size floor if present
        [IO.File]::WriteAllBytes((Join-Path $script:Boot 'EFI\Boot\bootx64.efi'), (New-Object byte[] 2048))
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\MEDIA_OK') -Value 'ok'
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\profiles\demo.yaml') -Value 'name: demo'
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\images\install.esd') -Value ('x' * 2048)

        $err = Test-BaremetalUsbBootFiles -BootRoot $script:Boot -DataRoot $script:Data
        $err | Should -Match 'boot\.wim'
    }

    It 'fails when boot.wim is too small' {
        [IO.File]::WriteAllBytes((Join-Path $script:Boot 'EFI\Boot\bootx64.efi'), (New-Object byte[] 2048))
        [IO.File]::WriteAllBytes((Join-Path $script:Boot 'sources\boot.wim'), (New-Object byte[] 64))
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\MEDIA_OK') -Value 'ok'
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\profiles\demo.yaml') -Value 'name: demo'
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\images\install.esd') -Value ('x' * 2048)

        $err = Test-BaremetalUsbBootFiles -BootRoot $script:Boot -DataRoot $script:Data
        $err | Should -Match 'boot\.wim too small'
    }

    It 'fails when install.wim|esd is missing even if other files exist' {
        [IO.File]::WriteAllBytes((Join-Path $script:Boot 'EFI\Boot\bootx64.efi'), (New-Object byte[] 2048))
        [IO.File]::WriteAllBytes((Join-Path $script:Boot 'sources\boot.wim'), (New-Object byte[] (1MB + 16)))
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\MEDIA_OK') -Value 'ok'
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\profiles\demo.yaml') -Value 'name: demo'
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\images\readme.txt') -Value 'not an image'

        $err = Test-BaremetalUsbBootFiles -BootRoot $script:Boot -DataRoot $script:Data
        $err | Should -Match 'install\.wim or install\.esd'
    }

    It 'passes when boot + data layout is complete' {
        [IO.File]::WriteAllBytes((Join-Path $script:Boot 'EFI\Boot\bootx64.efi'), (New-Object byte[] 2048))
        [IO.File]::WriteAllBytes((Join-Path $script:Boot 'sources\boot.wim'), (New-Object byte[] (1MB + 16)))
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\MEDIA_OK') -Value 'ok'
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\profiles\demo.yaml') -Value 'name: demo'
        Set-Content -LiteralPath (Join-Path $script:Data 'Baremetal\images\install.esd') -Value ('x' * 2048)

        $err = Test-BaremetalUsbBootFiles -BootRoot $script:Boot -DataRoot $script:Data
        $err | Should -BeNullOrEmpty
    }
}
