$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Import-Module (Join-Path $repoRoot 'engine\Baremetal.psd1') -Force

Describe 'PostProvision installed-Windows handoff' {
    It 'is a no-op when no source/configuration is supplied' {
        $root = Join-Path $TestDrive 'windows'
        New-Item -ItemType Directory -Force -Path $root | Out-Null
        $result = Invoke-BaremetalPostProvisionHandoff -WindowsRoot $root -SourceRoot '' -ConfigurationPath '' -Administrator 'BMAdmin'
        $result.Enabled | Should -BeFalse
        Test-Path (Join-Path $root 'ProgramData\Baremetal\PostProvision') | Should -BeFalse
    }

    It 'stages runner/config and writes an idempotent first-logon registration hook' {
        $root = Join-Path $TestDrive 'windows'
        $source = Join-Path $TestDrive 'runner'
        $config = Join-Path $TestDrive 'post-provision.json'
        New-Item -ItemType Directory -Force -Path $root, $source | Out-Null
        Set-Content -LiteralPath (Join-Path $source 'Baremetal.PostProvision.exe') -Value 'fixture'
        Set-Content -LiteralPath $config -Value '{"applicationIds":["git"]}'

        $result = Invoke-BaremetalPostProvisionHandoff -WindowsRoot $root -SourceRoot $source -ConfigurationPath $config -Administrator 'BMAdmin'
        $result.Succeeded | Should -BeTrue
        Test-Path (Join-Path $root 'ProgramData\Baremetal\PostProvision\Baremetal.PostProvision.exe') | Should -BeTrue
        Test-Path (Join-Path $root 'ProgramData\Baremetal\PostProvision\post-provision.json') | Should -BeTrue
        $setup = Get-Content (Join-Path $root 'Windows\Setup\Scripts\SetupComplete.cmd') -Raw
        $setup | Should -Match 'register-task.cmd'
        $registration = Get-Content $result.RegistrationScript -Raw
        $registration | Should -Match '/sc onlogon'
        $registration | Should -Match '/ru "\.\\BMAdmin"'

        $again = Invoke-BaremetalPostProvisionHandoff -WindowsRoot $root -SourceRoot $source -ConfigurationPath $config -Administrator 'BMAdmin'
        $again.Succeeded | Should -BeTrue
        ((Get-Content (Join-Path $root 'Windows\Setup\Scripts\SetupComplete.cmd') | Where-Object { $_ -match 'register-task.cmd' }).Count) | Should -Be 1
    }

    It 'does not fail the handoff when staging cannot proceed' {
        $root = Join-Path $TestDrive 'windows'
        New-Item -ItemType Directory -Force -Path $root | Out-Null
        $result = Invoke-BaremetalPostProvisionHandoff -WindowsRoot $root -SourceRoot (Join-Path $TestDrive 'missing') -ConfigurationPath (Join-Path $TestDrive 'missing.json') -Administrator 'BMAdmin'
        $result.Succeeded | Should -BeFalse
        $result.Error | Should -Not -BeNullOrEmpty
    }
}
