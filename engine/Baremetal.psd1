@{
    RootModule           = 'Baremetal.psm1'
    ModuleVersion        = '0.1.0'
    GUID                 = 'a7c3e9d1-4b2f-4e8a-9c1d-6f0e2b8a5d73'
    Author               = 'baremetal contributors'
    CompanyName          = 'baremetal'
    Copyright            = 'Copyright (c) 2026 baremetal contributors'
    Description          = 'Declarative WinPE bare-metal provisioning engine (v0.1).'
    PowerShellVersion    = '5.1'
    FunctionsToExport    = @(
        'Resolve-BaremetalProfile'
        'New-BaremetalProvisionPlan'
        'Invoke-BaremetalDiskStage'
        'Invoke-BaremetalImageStage'
        'Invoke-BaremetalUnattendStage'
        'Invoke-BaremetalPostProvisionHandoff'
        'Invoke-BaremetalBootStage'
        'Invoke-BaremetalCleanupStage'
        'Invoke-BaremetalProvision'
        'Get-BaremetalStatePaths'
        'New-BaremetalStateObject'
        'Save-BaremetalState'
        'Load-BaremetalState'
        'Write-BaremetalSecretSink'
        'Test-BaremetalProfileSchema'
        'ConvertFrom-BaremetalYaml'
        'New-BaremetalTestVhd'
        'Remove-BaremetalTestVhd'
        'New-BaremetalFixtureWimContent'
        'New-BaremetalCaptureFixtureWim'
        'Invoke-BaremetalImageApply'
        'Resolve-BaremetalVolumePath'
        'Find-BaremetalVolumeRoot'
        'Invoke-BaremetalBootConfigure'
        'New-BaremetalUnattendXml'
        'Invoke-BaremetalUnattendGenerate'
        'Select-BaremetalTargetDisk'
        'Confirm-BaremetalDiskErase'
        'Get-BaremetalDiskInventory'
        'Invoke-BaremetalEfiSingleLayout'
        'New-BaremetalEfiSingleDiskpartScript'
    )
    CmdletsToExport      = @()
    VariablesToExport    = @()
    AliasesToExport      = @()
    PrivateData          = @{
        PSData = @{
            Tags         = @('baremetal', 'WinPE', 'provisioning')
            LicenseUri   = ''
            ProjectUri   = ''
            ReleaseNotes = 'Wave 2: disk/image/unattend/boot/cleanup stages + synthetic fixture.'
        }
    }
}
