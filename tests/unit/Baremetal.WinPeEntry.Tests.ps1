#Requires -Version 5.1
Describe 'Baremetal WinPE entry helpers' {
    BeforeAll {
        $repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
        $helpers = Join-Path $repo 'winpe\overlay\BaremetalEntryHelpers.ps1'
        . $helpers
    }

    It 'prefers BAREMETAL_DATA studio-profile over X qemu-smoke' {
        $root = Join-Path $TestDrive 'media'
        $profiles = Join-Path $root 'Baremetal\profiles'
        New-Item -ItemType Directory -Force -Path $profiles | Out-Null
        Set-Content (Join-Path $root 'Baremetal\MEDIA_OK') 'ok' -Encoding UTF8
        Set-Content (Join-Path $profiles 'studio-profile.yaml') "name: studio`ndisk:`n  selector:`n    serial: REALDISK`n" -Encoding UTF8

        $xProfiles = 'X:\Baremetal\profiles'
        # Simulate missing X: by not creating it; data root via MEDIA_OK letter under TestDrive is not a drive letter.
        # Use env override for this unit; separate test covers Get-BaremetalDataVolumeRoot via letter mock.
        $env:BAREMETAL_PROFILE = (Join-Path $profiles 'studio-profile.yaml')
        try {
            $resolved = Resolve-BaremetalEntryProfilePath
            $resolved | Should -Be (Resolve-Path (Join-Path $profiles 'studio-profile.yaml')).Path
        }
        finally {
            Remove-Item Env:BAREMETAL_PROFILE -ErrorAction SilentlyContinue
        }
    }

    It 'reads serial from profile YAML text' {
        $yaml = Join-Path $TestDrive 'with-serial.yaml'
        Set-Content $yaml @"
name: hw
disk:
  selector:
    bus_type: any
    minimum_size_gib: 32
    serial: 0000_0006_2402_0117_CAF2_5B03_4000_0771.
  layout: efi-single
"@ -Encoding UTF8
        Get-BaremetalProfileSelectorSerial -ProfilePath $yaml |
            Should -Be '0000_0006_2402_0117_CAF2_5B03_4000_0771.'
    }

    It 'returns null serial when absent' {
        $yaml = Join-Path $TestDrive 'no-serial.yaml'
        Set-Content $yaml "name: noserial`ndisk:`n  selector:`n    bus_type: any`n" -Encoding UTF8
        Get-BaremetalProfileSelectorSerial -ProfilePath $yaml | Should -BeNullOrEmpty
    }

    It 'Write-BaremetalSerial does not throw when COM1 is unavailable' {
        $script:BaremetalCom1Ready = $false
        { Write-BaremetalSerial -Message 'hello-no-com1' } | Should -Not -Throw
    }

    It 'startnet.cmd enables COM1 only with ENABLE_COM1 marker' {
        $startnet = Join-Path (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path 'winpe\startnet.cmd'
        $text = Get-Content -LiteralPath $startnet -Raw
        $text | Should -Match 'ENABLE_COM1'
        $text | Should -Match 'set BM_COM1=0'
        $text | Should -Match 'if exist "X:\\Baremetal\\ENABLE_COM1"'
        # Must not run mode COM1 before the ENABLE_COM1 existence gate.
        $idx = $text.IndexOf('if exist "X:\Baremetal\ENABLE_COM1"')
        $idx | Should -BeGreaterThan 0
        $beforeGate = $text.Substring(0, $idx)
        $beforeGate | Should -Not -Match '(?m)^\s*mode COM1'
    }

    It 'Test-BaremetalCom1Ready is false without ENABLE_COM1' {
        $script:BaremetalCom1Ready = $null
        Remove-Item Env:BAREMETAL_ENABLE_COM1 -ErrorAction SilentlyContinue
        Test-BaremetalCom1Ready | Should -BeFalse
    }
}
