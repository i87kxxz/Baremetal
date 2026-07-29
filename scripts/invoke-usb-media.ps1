#Requires -Version 5.1
<#
.SYNOPSIS
  Elevated helper to write Baremetal bootable USB media from a staging tree.

.DESCRIPTION
  WhatIf: describes GPT layout, volume labels, and copy/verify steps — never wipes.
  Apply: requires ConfirmPhrase ERASE-<serial>, GPT dual-partition with
  BM_BOOT (FAT32 ESP, ≤11-char label) + BAREMETAL_DATA (NTFS Basic Data), copies staging, verifies files.

  Boot partition is a true EFI System Partition (ESP GUID). A temporary drive letter is
  assigned only while elevated copy/verify runs, then removed before success. Explorer may
  hide BM_BOOT afterward — that is expected; validation is writer/elevated verify only.

  CI must use MockUsbMediaWriter — do not pass real disk numbers in automated tests.

.PARAMETER StagingRoot
  Path to staging root with boot\ and data\ (from IProvisioningMediaBuilder).

.PARAMETER DiskNumber
  Target physical disk number.

.PARAMETER DiskSerial
  Expected serial (used for ConfirmPhrase).

.PARAMETER ConfirmPhrase
  Must equal ERASE-<serial>. This is the sole destructive authorization gate
  (Studio invokes the script -NonInteractive, so ShouldProcess prompts are not used).

.PARAMETER SourcePath
  Optional source ISO/WIM/ESD path for same-disk preflight.

.PARAMETER WhatIf
  From SupportsShouldProcess — no wipe when set.
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [Parameter(Mandatory)]
    [string]$StagingRoot,

    [Parameter(Mandatory)]
    [int]$DiskNumber,

    [Parameter(Mandatory)]
    [string]$DiskSerial,

    [Parameter(Mandatory)]
    [string]$ConfirmPhrase,

    [string]$SourcePath,

    [long]$RequiredBytes = 0,

    [string]$ResultJsonPath
)

$ErrorActionPreference = 'Stop'

$BootLabel = 'BM_BOOT'
$DataLabel = 'BAREMETAL_DATA'
# EFI System Partition (UEFI ESP) — required for firmware compatibility.
$EspGptType = '{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}'
$expectedConfirm = "ERASE-$DiskSerial"

$verifyHelper = Join-Path $PSScriptRoot 'UsbMediaBootVerify.ps1'
if (-not (Test-Path -LiteralPath $verifyHelper)) {
    throw "Missing USB verify helper: $verifyHelper"
}
. $verifyHelper

function Write-UsbJson {
    param([hashtable]$Object)
    $json = $Object | ConvertTo-Json -Compress -Depth 6
    if (-not [string]::IsNullOrWhiteSpace($ResultJsonPath)) {
        $dir = Split-Path -Parent $ResultJsonPath
        if ($dir -and -not (Test-Path -LiteralPath $dir)) {
            New-Item -ItemType Directory -Path $dir -Force | Out-Null
        }
        # UTF-8 without BOM for ProcessUsbMediaWriter / elevated ResultJsonPath consumers.
        [System.IO.File]::WriteAllText($ResultJsonPath, $json, [System.Text.UTF8Encoding]::new($false))
    }
    else {
        Write-Output $json
    }
}

function Get-FreeDriveLetter {
    $used = @{}
    foreach ($p in @(Get-Partition -ErrorAction SilentlyContinue | Where-Object { $_.DriveLetter })) {
        $used[[char]$p.DriveLetter] = $true
    }
    foreach ($code in 68..90) { # D..Z
        $ch = [char]$code
        if (-not $used.ContainsKey($ch)) {
            return $ch
        }
    }
    throw 'No free drive letter available for USB partitions.'
}

function Set-PartitionDriveLetterEnsured {
    param(
        [Parameter(Mandatory)][Microsoft.Management.Infrastructure.CimInstance]$Partition,
        [Parameter(Mandatory)][int]$DiskNumber,
        [Parameter(Mandatory)][int]$PartitionNumber
    )
    $part = Get-Partition -DiskNumber $DiskNumber -PartitionNumber $PartitionNumber -ErrorAction Stop
    if ($part.DriveLetter) {
        return [char]$part.DriveLetter
    }
    $letter = Get-FreeDriveLetter
    Set-Partition -DiskNumber $DiskNumber -PartitionNumber $PartitionNumber -NewDriveLetter $letter
    $part = Get-Partition -DiskNumber $DiskNumber -PartitionNumber $PartitionNumber -ErrorAction Stop
    if (-not $part.DriveLetter) {
        throw "Failed to assign drive letter to disk $DiskNumber partition $PartitionNumber."
    }
    return [char]$part.DriveLetter
}

function Remove-PartitionDriveLetterEnsured {
    param(
        [Parameter(Mandatory)][int]$DiskNumber,
        [Parameter(Mandatory)][int]$PartitionNumber
    )
    $part = Get-Partition -DiskNumber $DiskNumber -PartitionNumber $PartitionNumber -ErrorAction Stop
    if (-not $part.DriveLetter) {
        return
    }
    $accessPath = '{0}:\' -f [char]$part.DriveLetter
    Remove-PartitionAccessPath -DiskNumber $DiskNumber -PartitionNumber $PartitionNumber -AccessPath $accessPath -ErrorAction Stop
    try {
        Set-Partition -DiskNumber $DiskNumber -PartitionNumber $PartitionNumber -NoDefaultDriveLetter $true -ErrorAction SilentlyContinue
    }
    catch {
        # Best-effort: letter removal is the hard requirement.
    }
    $after = Get-Partition -DiskNumber $DiskNumber -PartitionNumber $PartitionNumber -ErrorAction Stop
    if ($after.DriveLetter) {
        throw "Failed to remove drive letter from disk $DiskNumber partition $PartitionNumber (still $([char]$after.DriveLetter):)."
    }
}

function Invoke-BaremetalRobocopyTree {
    param(
        [Parameter(Mandatory)][string]$Source,
        [Parameter(Mandatory)][string]$Destination,
        [Parameter(Mandatory)][string]$Label
    )
    if (-not (Test-Path -LiteralPath $Source)) {
        throw "$Label copy failed: source missing: $Source"
    }
    $srcFiles = @(Get-ChildItem -LiteralPath $Source -Recurse -File -ErrorAction SilentlyContinue)
    if ($srcFiles.Count -lt 1) {
        throw "$Label copy failed: source tree has no files: $Source"
    }

    $dest = $Destination.TrimEnd('\')
    if (-not (Test-Path -LiteralPath $dest)) {
        throw "$Label copy failed: destination not mounted: $Destination"
    }

    $rc = Start-Process -FilePath robocopy.exe -ArgumentList @(
        $Source, $dest, '/E', '/COPY:DAT', '/DCOPY:DA', '/NFL', '/NDL', '/NJH', '/NJS', '/NP', '/R:2', '/W:2'
    ) -Wait -PassThru -NoNewWindow
    $code = [int]$rc.ExitCode
    # robocopy: bit0=copied, bit1=extra, bit2=mismatched, bit3+=failure (>=8)
    if ($code -ge 8) {
        throw "$Label copy failed (robocopy exit $code)."
    }
    # Exit 0 means nothing was copied. With a non-empty source that is always a failure
    # (wrong dest, inaccessible volume, or identical empty mistake).
    if (($code -band 1) -ne 1) {
        throw "$Label copy failed: robocopy exit $code (no files copied from non-empty source)."
    }
    return $code
}

if ($ConfirmPhrase -cne $expectedConfirm) {
    Write-UsbJson @{
        succeeded = $false
        error     = "Confirm phrase mismatch. Type $expectedConfirm exactly."
        whatIf    = [bool]$WhatIfPreference
    }
    exit 2
}

$staging = (Resolve-Path -LiteralPath $StagingRoot).Path
$bootRoot = Join-Path $staging 'boot'
$dataRoot = Join-Path $staging 'data'
foreach ($required in @(
        (Join-Path $bootRoot 'EFI\Boot\bootx64.efi'),
        (Join-Path $bootRoot 'sources\boot.wim'),
        (Join-Path $dataRoot 'Baremetal\MEDIA_OK')
    )) {
    if (-not (Test-Path -LiteralPath $required)) {
        Write-UsbJson @{
            succeeded = $false
            error     = "Staging incomplete: missing $required"
            whatIf    = [bool]$WhatIfPreference
        }
        exit 3
    }
}

Import-Module Storage -ErrorAction Stop
$disk = Get-Disk -Number $DiskNumber -ErrorAction Stop
if ($disk.IsSystem -or $disk.IsBoot) {
    Write-UsbJson @{
        succeeded = $false
        error     = "Refusing System/Boot disk $DiskNumber."
        whatIf    = [bool]$WhatIfPreference
    }
    exit 4
}

$bus = [string]$disk.BusType
$isUsb = $bus -eq 'USB'
$removable = $isUsb -or ($bus -eq 'SD')
if (-not ($isUsb -or $removable)) {
    Write-UsbJson @{
        succeeded = $false
        error     = "Disk $DiskNumber bus '$bus' is not USB/removable."
        whatIf    = [bool]$WhatIfPreference
    }
    exit 5
}

if ($RequiredBytes -gt 0 -and [uint64]$disk.Size -gt 0 -and [uint64]$RequiredBytes -gt [uint64]$disk.Size) {
    Write-UsbJson @{
        succeeded = $false
        error     = "USB capacity too small for required payload."
        whatIf    = [bool]$WhatIfPreference
    }
    exit 6
}

# Same-disk reject: source path on a partition of the target disk
if (-not [string]::IsNullOrWhiteSpace($SourcePath)) {
    try {
        $srcFull = [System.IO.Path]::GetFullPath($SourcePath)
        $srcRoot = [System.IO.Path]::GetPathRoot($srcFull)
        if ($srcRoot) {
            $letter = $srcRoot.TrimEnd('\', ':').TrimEnd(':')
            if ($letter.Length -eq 1) {
                $part = Get-Partition -DriveLetter $letter[0] -ErrorAction SilentlyContinue
                if ($part -and [int]$part.DiskNumber -eq $DiskNumber) {
                    Write-UsbJson @{
                        succeeded = $false
                        error     = 'Source image resides on the same USB disk being written.'
                        whatIf    = [bool]$WhatIfPreference
                    }
                    exit 7
                }
            }
        }
    }
    catch {
        # Non-fatal if path cannot be mapped; Apply still requires confirm phrase.
    }
}

$ops = @(
    "select disk $DiskNumber serial=$DiskSerial"
    'GPT initialize'
    "create boot FAT32 ESP (GPT $EspGptType) label=$BootLabel first partition; temp letter for copy/verify then remove"
    "create data NTFS Basic Data label=$DataLabel (letter kept for host access)"
    "copy staging boot -> $BootLabel"
    "copy staging data -> $DataLabel"
    'verify ESP+FAT32, bootx64.efi, boot.wim, profile, install.wim|esd, MEDIA_OK (fail if missing/empty)'
    "remove $BootLabel drive letter (ESP may be hidden in Explorer; expected)"
)

$warnings = @()
if (-not $disk.IsOffline -and -not $removable -and $isUsb) {
    $warnings += 'Selected disk appears as Fixed (USB-as-fixed). Double-check before erase.'
}
$warnings += 'BM_BOOT is a true ESP; Explorer may hide it after the temporary letter is removed. Validation is elevated verify only.'

if ($WhatIfPreference) {
    Write-UsbJson @{
        succeeded     = $true
        whatIf        = $true
        operations    = $ops
        warnings      = $warnings
        verifiedFiles = @()
    }
    exit 0
}

# ConfirmPhrase already validated above — that is the destructive authorization gate.
# Do NOT call ShouldProcess: Studio/ProcessUsbMediaWriter runs -NonInteractive and cannot prompt.

try {
# --- Destructive apply (elevated hosts only) ---
Clear-Disk -Number $DiskNumber -RemoveData -RemoveOEM -Confirm:$false
$diskAfterClear = Get-Disk -Number $DiskNumber -ErrorAction Stop
# Clear-Disk often leaves PartitionStyle=GPT (not RAW). Only Initialize when RAW.
if ($diskAfterClear.PartitionStyle -eq 'RAW') {
    Initialize-Disk -Number $DiskNumber -PartitionStyle GPT
}
elseif ($diskAfterClear.PartitionStyle -ne 'GPT') {
    # MBR or unknown empty disk — convert via initialize after forcing clear.
    Clear-Disk -Number $DiskNumber -RemoveData -RemoveOEM -Confirm:$false
    $again = Get-Disk -Number $DiskNumber
    if ($again.PartitionStyle -eq 'RAW') {
        Initialize-Disk -Number $DiskNumber -PartitionStyle GPT
    }
    else {
        throw "Unable to prepare disk $DiskNumber as GPT (style=$($again.PartitionStyle))."
    }
}

# Boot partition sized to fit staged WinPE boot tree (+ slack). Fixed 1GiB is too small for ~1GiB WinPE.
$bootBytes = 0L
Get-ChildItem -LiteralPath $bootRoot -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object { $bootBytes += $_.Length }
$espSlack = 256MB
$espMin = 1536MB
$diskSize = [uint64]$disk.Size
$espSize = [math]::Max([long]$espMin, [long]($bootBytes + $espSlack))
# Leave at least 4GiB for data partition when possible.
$maxEsp = [long]($diskSize - 4GB)
if ($maxEsp -gt 1GB -and $espSize -gt $maxEsp) {
    $espSize = $maxEsp
}
if ($espSize -le 0 -or [uint64]$espSize -ge $diskSize) {
    throw "Boot partition size $espSize invalid for disk size $diskSize (bootBytes=$bootBytes)."
}

# First partition: true ESP (FAT32). Temporary letter assigned after format for copy/verify only.
$bootPart = New-Partition -DiskNumber $DiskNumber -Size $espSize -GptType $EspGptType
Format-Volume -Partition $bootPart -FileSystem FAT32 -NewFileSystemLabel $BootLabel -Confirm:$false | Out-Null

# Remainder NTFS Basic Data (host-visible letter kept for profile/image access).
$dataPart = New-Partition -DiskNumber $DiskNumber -UseMaximumSize -AssignDriveLetter
Format-Volume -Partition $dataPart -FileSystem NTFS -NewFileSystemLabel $DataLabel -Confirm:$false | Out-Null

# Re-query letters after format (AssignDriveLetter can be stale / cleared; ESP needs explicit letter).
$bootLetterChar = Set-PartitionDriveLetterEnsured -Partition $bootPart -DiskNumber $DiskNumber -PartitionNumber ([int]$bootPart.PartitionNumber)
$dataLetterChar = Set-PartitionDriveLetterEnsured -Partition $dataPart -DiskNumber $DiskNumber -PartitionNumber ([int]$dataPart.PartitionNumber)
$bootLetter = '{0}:\' -f $bootLetterChar
$dataLetter = '{0}:\' -f $dataLetterChar

if ([string]::IsNullOrWhiteSpace([string]$bootLetterChar) -or $bootLetter -eq ':\') {
    throw 'Boot partition has no drive letter after format; refusing to copy.'
}
if ([string]::IsNullOrWhiteSpace([string]$dataLetterChar) -or $dataLetter -eq ':\') {
    throw 'Data partition has no drive letter after format; refusing to copy.'
}

Invoke-BaremetalRobocopyTree -Source $bootRoot -Destination $bootLetter -Label 'Boot' | Out-Null
Invoke-BaremetalRobocopyTree -Source $dataRoot -Destination $dataLetter -Label 'Data' | Out-Null

$verifyError = Test-BaremetalUsbBootFiles `
    -BootRoot $bootLetter `
    -DataRoot $dataLetter `
    -BootLabel $BootLabel `
    -DataLabel $DataLabel `
    -DiskNumber $DiskNumber `
    -BootPartitionNumber ([int]$bootPart.PartitionNumber)
if ($verifyError) {
    throw $verifyError
}

$verifiedFiles = @(
    (Join-Path $bootLetter 'EFI\Boot\bootx64.efi')
    (Join-Path $bootLetter 'sources\boot.wim')
    (Join-Path $dataLetter 'Baremetal\MEDIA_OK')
) + @((Get-ChildItem -LiteralPath (Join-Path $dataLetter 'Baremetal\profiles') -Filter '*.yaml').FullName) `
  + @((Get-ChildItem -LiteralPath (Join-Path $dataLetter 'Baremetal\images') -File).FullName)

# ESP invisibility in Explorer is expected — remove temporary boot letter before success.
Remove-PartitionDriveLetterEnsured -DiskNumber $DiskNumber -PartitionNumber ([int]$bootPart.PartitionNumber)

$bootAfter = Get-Partition -DiskNumber $DiskNumber -PartitionNumber ([int]$bootPart.PartitionNumber) -ErrorAction Stop
$gptAfter = ([string]$bootAfter.GptType).ToLowerInvariant()
if ($gptAfter -ne $EspGptType.ToLowerInvariant()) {
    throw "Post-letter-removal check failed: boot GPT type is '$($bootAfter.GptType)' (expected ESP)."
}
if ($bootAfter.DriveLetter) {
    throw "Boot ESP still has drive letter $([char]$bootAfter.DriveLetter) after removal."
}

Write-UsbJson @{
    succeeded     = $true
    whatIf        = $false
    operations    = $ops
    warnings      = $warnings
    verifiedFiles = $verifiedFiles
    bootEspGptType = $EspGptType
    bootDriveLetterRemoved = $true
    dataDriveLetter = [string]$dataLetterChar
}
exit 0
}
catch {
    Write-UsbJson @{
        succeeded = $false
        whatIf    = $false
        error     = [string]$_.Exception.Message
        operations = $ops
        warnings  = $warnings
    }
    exit 1
}
