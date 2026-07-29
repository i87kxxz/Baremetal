function Invoke-BaremetalPostProvisionHandoff {
    <#
      Stage the optional v0.4 runner into an offline Windows installation.
      This is deliberately independent of the profile schema and provisioning stages.
      Any staging/registration error is reported as a non-fatal result so the image
      remains bootable and the existing provision result is unchanged.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$WindowsRoot,
        [Parameter(Mandatory)][string]$SourceRoot,
        [Parameter(Mandatory)][string]$ConfigurationPath,
        [Parameter(Mandatory)][string]$Administrator
    )

    $result = [ordered]@{ Enabled = $false; Succeeded = $false; StagedPath = $null; RegistrationScript = $null; Error = $null }
    if ([string]::IsNullOrWhiteSpace($SourceRoot) -or [string]::IsNullOrWhiteSpace($ConfigurationPath)) {
        return [pscustomobject]$result
    }

    try {
        if (-not (Test-Path -LiteralPath $WindowsRoot -PathType Container)) { throw "WindowsRoot does not exist: $WindowsRoot" }
        if (-not (Test-Path -LiteralPath $SourceRoot -PathType Container)) { throw "PostProvision source does not exist: $SourceRoot" }
        if (-not (Test-Path -LiteralPath $ConfigurationPath -PathType Leaf)) { throw "PostProvision configuration does not exist: $ConfigurationPath" }
        if ([string]::IsNullOrWhiteSpace($Administrator)) { throw 'PostProvision administrator is required.' }

        $result.Enabled = $true
        $stage = Join-Path $WindowsRoot 'ProgramData\Baremetal\PostProvision'
        New-Item -ItemType Directory -Force -Path $stage | Out-Null
        Get-ChildItem -LiteralPath $SourceRoot -Force | Copy-Item -Destination $stage -Recurse -Force
        Copy-Item -LiteralPath $ConfigurationPath -Destination (Join-Path $stage 'post-provision.json') -Force

        $setupDir = Join-Path $WindowsRoot 'Windows\Setup\Scripts'
        New-Item -ItemType Directory -Force -Path $setupDir | Out-Null
        $registration = Join-Path $stage 'register-task.cmd'
        $runner = Join-Path $stage 'Baremetal.PostProvision.exe'
        $config = Join-Path $stage 'post-provision.json'
        $task = 'Baremetal Post-Provision'
        $taskUser = if ($Administrator -match '[\\@]') { $Administrator } else { '.\' + $Administrator }
        $cmd = @"
@echo off
setlocal
set "TASK=$task"
set "LOG=$stage\task-registration.log"
schtasks /query /tn "%TASK%" >nul 2>&1
if not errorlevel 1 (
  echo task already exists>>"%LOG%"
  exit /b 0
)
schtasks /create /tn "%TASK%" /sc onlogon /tr ""$runner" "$config"" /ru "$taskUser" /rl highest /f >>"%LOG%" 2>&1
exit /b %errorlevel%
"@
        [System.IO.File]::WriteAllText($registration, $cmd, [System.Text.Encoding]::ASCII)
        $setup = Join-Path $setupDir 'SetupComplete.cmd'
        $setupLine = 'call "' + $registration + '"'
        if (Test-Path -LiteralPath $setup) {
            $existing = Get-Content -LiteralPath $setup -Raw -ErrorAction SilentlyContinue
            if ($existing -notlike "*$setupLine*") { Add-Content -LiteralPath $setup -Value $setupLine -Encoding ASCII }
        }
        else {
            [System.IO.File]::WriteAllText($setup, "@echo off`r`n$setupLine`r`nexit /b 0`r`n", [System.Text.Encoding]::ASCII)
        }
        $result.Succeeded = $true
        $result.StagedPath = $stage
        $result.RegistrationScript = $registration
    }
    catch {
        $result.Error = $_.Exception.Message
        Write-BaremetalLog -Level WARN -Message "PostProvision handoff skipped: $($result.Error)"
    }
    return [pscustomobject]$result
}
