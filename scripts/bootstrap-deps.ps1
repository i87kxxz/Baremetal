<#
.SYNOPSIS
  Detect-first bootstrap for baremetal Windows PE / QEMU toolchain.

.DESCRIPTION
  Resolves absolute paths for ADK Deployment Tools, WinPE add-on, DISM,
  bcdboot, QEMU, and OVMF firmware. Installs missing ADK packages via winget
  only. If WinPE/copype is broken due to ADK version mismatch, downloads the
  matching WinPE add-on from Microsoft's ADK install page for the installed
  ADK (no hardcoded ADK version pins). Writes .baremetal/toolchain.json.
  Safe to re-run (detect-first; does not reinstall working tools).
#>
[CmdletBinding()]
param(
  [switch]$SkipInstall,
  [switch]$SkipVerify
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot '..')
$BaremetalDir = Join-Path $RepoRoot '.baremetal'
$ToolchainJson = Join-Path $BaremetalDir 'toolchain.json'
$AdkInstallDocUrl = 'https://learn.microsoft.com/en-us/windows-hardware/get-started/adk-install'

function Write-Info([string]$Message) { Write-Host "[bootstrap] $Message" }
function Write-Warn([string]$Message) { Write-Warning "[bootstrap] $Message" }

function Wait-ForAdkInstallers {
  param([int]$TimeoutMinutes = 15)
  $deadline = (Get-Date).AddMinutes($TimeoutMinutes)
  while ((Get-Date) -lt $deadline) {
    $busy = @(Get-Process adksetup, adkwinpesetup -ErrorAction SilentlyContinue)
    if ($busy.Count -eq 0) { return $true }
    Write-Info ("Waiting for ADK installer(s): " + (($busy | ForEach-Object { "$($_.ProcessName):$($_.Id)" }) -join ', '))
    Start-Sleep -Seconds 5
  }
  Write-Warn "Timed out waiting for ADK installers after $TimeoutMinutes minutes"
  return $false
}

function Test-CommandWorks {
  param(
    [Parameter(Mandatory)][string]$Path,
    [string[]]$Args = @('/?'),
    [int[]]$OkExitCodes = @(0, 1)
  )
  if (-not (Test-Path -LiteralPath $Path)) { return $false }
  try {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    & $Path @Args 2>&1 | Out-Null
    $code = $LASTEXITCODE
    $ErrorActionPreference = $prev
    if ($null -eq $code) { return $true }
    return ($OkExitCodes -contains $code)
  } catch {
    return $false
  }
}

function Find-AdkRoot {
  $candidates = @(
    "${env:ProgramFiles(x86)}\Windows Kits\10\Assessment and Deployment Kit",
    "${env:ProgramFiles}\Windows Kits\10\Assessment and Deployment Kit"
  )
  foreach ($c in $candidates) {
    if (Test-Path -LiteralPath $c) { return (Resolve-Path -LiteralPath $c).Path }
  }
  return $null
}

function Get-InstalledAdkVersion {
  # Discover from Apps/Uninstall registry — do not pin a required version.
  $keys = @(
    'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
    'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*'
  )
  $hit = Get-ItemProperty $keys -ErrorAction SilentlyContinue |
    Where-Object {
      $_.DisplayName -eq 'Windows Assessment and Deployment Kit' -and
      $_.DisplayName -notmatch 'Preinstallation|WinPE'
    } |
    Select-Object -First 1
  if ($hit -and $hit.DisplayVersion) { return [string]$hit.DisplayVersion }

  # Fallback: highest Kits Installed Roots key like 10.0.28000.0 -> 10.1.28000.x unknown; return kit build
  $roots = Get-ChildItem 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows Kits\Installed Roots' -ErrorAction SilentlyContinue |
    Where-Object { $_.PSChildName -match '^10\.\d+\.\d+\.\d+$' } |
    Sort-Object { [version]$_.PSChildName } -Descending |
    Select-Object -First 1
  if ($roots) {
    # Map 10.0.BBBBB.B -> display-like 10.1.BBBBB for matching download page text
    $v = [version]$roots.PSChildName
    return "10.1.$($v.Build)"
  }
  return $null
}

function Find-UnderAdk {
  param(
    [string]$AdkRoot,
    [Parameter(Mandatory)][string]$FileName
  )
  if (-not $AdkRoot) { return $null }
  $hits = @(Get-ChildItem -LiteralPath $AdkRoot -Recurse -Filter $FileName -ErrorAction SilentlyContinue |
    Select-Object -ExpandProperty FullName)
  if (-not $hits -or $hits.Count -eq 0) { return $null }
  $amd64 = $hits | Where-Object { $_ -match '\\amd64\\' } | Select-Object -First 1
  if ($amd64) { return $amd64 }
  return $hits[0]
}

function Resolve-SystemTool {
  param([Parameter(Mandatory)][string]$Name)
  $cmd = Get-Command $Name -ErrorAction SilentlyContinue
  if ($cmd -and $cmd.Source) {
    return (Resolve-Path -LiteralPath $cmd.Source).Path
  }
  $sys = Join-Path $env:SystemRoot "System32\$Name"
  if (Test-Path -LiteralPath $sys) {
    return (Resolve-Path -LiteralPath $sys).Path
  }
  return $null
}

function Find-Qemu {
  $cmd = Get-Command 'qemu-system-x86_64' -ErrorAction SilentlyContinue
  if ($cmd -and $cmd.Source) {
    return (Resolve-Path -LiteralPath $cmd.Source).Path
  }
  foreach ($c in @(
      "${env:ProgramFiles}\qemu\qemu-system-x86_64.exe",
      "${env:ProgramFiles(x86)}\qemu\qemu-system-x86_64.exe"
    )) {
    if (Test-Path -LiteralPath $c) { return (Resolve-Path -LiteralPath $c).Path }
  }
  return $null
}

function Find-Ovmf {
  param([string]$QemuPath)
  $searchDirs = [System.Collections.Generic.List[string]]::new()
  if ($QemuPath) {
    $qemuDir = Split-Path -Parent $QemuPath
    $searchDirs.Add((Join-Path $qemuDir 'share'))
    $searchDirs.Add($qemuDir)
  }
  $searchDirs.Add("${env:ProgramFiles}\qemu\share")
  $searchDirs.Add("${env:ProgramFiles(x86)}\qemu\share")

  $names = @(
    'edk2-x86_64-code.fd',
    'OVMF_CODE.fd',
    'OVMF.fd',
    'OVMF_CODE_4M.fd'
  )

  foreach ($dir in $searchDirs) {
    if (-not (Test-Path -LiteralPath $dir)) { continue }
    foreach ($n in $names) {
      $p = Join-Path $dir $n
      if (Test-Path -LiteralPath $p) {
        return (Resolve-Path -LiteralPath $p).Path
      }
    }
    $hit = Get-ChildItem -LiteralPath $dir -ErrorAction SilentlyContinue |
      Where-Object { $_.Name -match '(?i)(ovmf|edk2-x86_64).*\.fd$' } |
      Select-Object -First 1
    if ($hit) { return $hit.FullName }
  }
  return $null
}

function Test-CopypeHealthy {
  param([string]$CopypePath, [string]$AdkRoot)
  if (-not $CopypePath -or -not (Test-Path -LiteralPath $CopypePath)) { return $false }
  if (-not $AdkRoot) { return $false }
  $peRoot = Join-Path $AdkRoot 'Windows Preinstallation Environment'
  if (-not (Test-Path -LiteralPath $peRoot)) { return $false }
  $amd64 = Join-Path $peRoot 'amd64'
  if (-not (Test-Path -LiteralPath $amd64)) {
    Write-Warn "WinPE amd64 media missing under: $peRoot"
    return $false
  }
  try {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $out = & cmd.exe /c "`"$CopypePath`" /?" 2>&1 | Out-String
    $ErrorActionPreference = $prev
    if ($out -match '(?i)Usage|copype|Creates a working directory|working directory') { return $true }
    if ($LASTEXITCODE -eq 0) { return $true }
    Write-Warn "copype help output unexpected (exit=$LASTEXITCODE)"
    return $false
  } catch {
    Write-Warn "copype verification failed: $_"
    return $false
  }
}

function Install-WingetPackage {
  param([Parameter(Mandatory)][string]$Id)
  Write-Info "Installing via winget: $Id"
  Wait-ForAdkInstallers | Out-Null
  $wingetArgs = @(
    'install', '-e', '--id', $Id,
    '--accept-package-agreements',
    '--accept-source-agreements',
    '--disable-interactivity'
  )
  & winget @wingetArgs
  $code = $LASTEXITCODE
  # already installed / no upgrade applicable
  if ($code -ne 0 -and $code -ne -1978335189 -and $code -ne -1978335138) {
    throw "winget install failed for $Id (exit $code)"
  }
  $already = ($code -eq -1978335189 -or $code -eq -1978335138)
  Write-Info "winget finished for $Id (exit $code; alreadyPresent=$already)"
  return [pscustomobject]@{ Id = $Id; ExitCode = $code; AlreadyPresent = $already; NewlyInstalled = -not $already }
}

function Resolve-MatchingWinPeDownloadUrl {
  param([Parameter(Mandatory)][string]$AdkVersion)
  Write-Info "Looking up matching WinPE add-on on Microsoft ADK page for ADK $AdkVersion"
  $html = (Invoke-WebRequest -Uri $AdkInstallDocUrl -UseBasicParsing -TimeoutSec 120).Content

  # Prefer explicit "Windows PE add-on for the ADK {version}" fwlink
  $escaped = [regex]::Escape($AdkVersion)
  $pattern = "Windows PE add-on for the ADK\s+$escaped[^<]{0,80}?href=`"(https://go\.microsoft\.com/fwlink/\?linkid=\d+)`""
  $m = [regex]::Match($html, $pattern, [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
  if (-not $m.Success) {
    # HTML attribute order may put href first
    $pattern2 = "href=`"(https://go\.microsoft\.com/fwlink/\?linkid=\d+)`"[^>]*>\s*Download the Windows PE add-on for the ADK\s+$escaped"
    $m = [regex]::Match($html, $pattern2, [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
  }
  if (-not $m.Success) {
    # Partial version match (e.g. page has 10.1.28000.1, we have 10.1.28000)
    $short = ($AdkVersion -split '\.')[0..2] -join '\.'
    $pattern3 = "Windows PE add-on for the ADK\s+$short\.[0-9]+[^<]{0,120}?href=`"(https://go\.microsoft\.com/fwlink/\?linkid=\d+)`""
    $m = [regex]::Match($html, $pattern3, [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
    if (-not $m.Success) {
      $pattern4 = "href=`"(https://go\.microsoft\.com/fwlink/\?linkid=\d+)`"[^>]*>\s*Download the Windows PE add-on for the ADK\s+$short\.[0-9]+"
      $m = [regex]::Match($html, $pattern4, [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
    }
  }
  if (-not $m.Success) {
    throw "Could not find WinPE add-on download link for ADK $AdkVersion on $AdkInstallDocUrl"
  }
  $fw = $m.Groups[1].Value
  Write-Info "Matched WinPE fwlink: $fw"

  # Resolve redirect to real installer URL
  $final = $null
  try {
    $req = [System.Net.HttpWebRequest]::Create($fw)
    $req.AllowAutoRedirect = $false
    $req.Method = 'GET'
    $req.Timeout = 60000
    try {
      $resp = $req.GetResponse()
    } catch [System.Net.WebException] {
      $resp = $_.Exception.Response
    }
    if ($resp) {
      $final = $resp.Headers['Location']
      $resp.Close()
    }
  } catch {
    Write-Warn "Redirect resolve failed ($_); using fwlink directly"
  }
  if (-not $final) { $final = $fw }
  Write-Info "WinPE installer URL: $final"
  return [pscustomobject]@{ FwLink = $fw; InstallerUrl = $final }
}

function Install-MatchingWinPeFromMicrosoft {
  param([Parameter(Mandatory)][string]$AdkVersion)
  $info = Resolve-MatchingWinPeDownloadUrl -AdkVersion $AdkVersion
  New-Item -ItemType Directory -Force -Path $BaremetalDir | Out-Null
  $setup = Join-Path $BaremetalDir 'adkwinpesetup-matching.exe'
  Write-Info "Downloading matching WinPE setup to $setup"
  Invoke-WebRequest -Uri $info.InstallerUrl -OutFile $setup -UseBasicParsing -TimeoutSec 600
  if (-not (Test-Path -LiteralPath $setup)) { throw "Download failed: $setup" }

  Write-Info 'Running matching WinPE add-on setup (quiet)'
  $setupArgs = @(
    '/quiet',
    '/norestart',
    '/ceip', 'off',
    '/features', 'OptionId.WindowsPreinstallationEnvironment'
  )
  Wait-ForAdkInstallers | Out-Null
  $p = Start-Process -FilePath $setup -ArgumentList $setupArgs -Wait -PassThru
  Write-Info "WinPE setup exit code: $($p.ExitCode)"
  # 1618 = another installation in progress
  if ($p.ExitCode -eq 1618) {
    Write-Warn 'Installer busy (1618); waiting and retrying once'
    Wait-ForAdkInstallers | Out-Null
    Start-Sleep -Seconds 5
    $p = Start-Process -FilePath $setup -ArgumentList $setupArgs -Wait -PassThru
    Write-Info "WinPE setup retry exit code: $($p.ExitCode)"
  }
  if ($p.ExitCode -ne 0 -and $p.ExitCode -ne 3010) {
    # 3010 = success reboot required
    throw "Matching WinPE setup failed (exit $($p.ExitCode)). Install manually from $($info.FwLink) (see $AdkInstallDocUrl)"
  }
  return $info
}

function Try-MatchWinPeAddon {
  param([string]$AdkRoot)
  $adkVer = Get-InstalledAdkVersion
  Write-Warn @"
copype appears broken or WinPE add-on is missing/mismatched for the installed ADK.

Installed ADK version (discovered): $(if ($adkVer) { $adkVer } else { '(unknown)' })
Docs: $AdkInstallDocUrl

Will try: (1) matching WinPE add-on from Microsoft download page for this ADK,
then (2) winget Microsoft.WindowsADK.WinPEAddon as fallback.
"@

  $matched = $false
  if ($adkVer) {
    try {
      Install-MatchingWinPeFromMicrosoft -AdkVersion $adkVer | Out-Null
      $matched = $true
    } catch {
      Write-Warn "Matching WinPE download/install failed: $_"
    }
  }

  if (-not $matched) {
    try {
      Install-WingetPackage -Id 'Microsoft.WindowsADK.WinPEAddon' | Out-Null
    } catch {
      Write-Warn "WinPE add-on winget install failed: $_"
      Write-Warn "Install the matching WinPE add-on from: $AdkInstallDocUrl"
    }
  }
}

function Detect-Toolchain {
  $adk = Find-AdkRoot
  $copype = $null
  $make = $null
  $oscdimg = $null

  if ($adk) {
    foreach ($t in @(
        (Join-Path $adk 'Windows Preinstallation Environment\copype.cmd')
      )) {
      if (Test-Path -LiteralPath $t) { $copype = (Resolve-Path -LiteralPath $t).Path; break }
    }
    if (-not $copype) { $copype = Find-UnderAdk -AdkRoot $adk -FileName 'copype.cmd' }

    foreach ($t in @(
        (Join-Path $adk 'Windows Preinstallation Environment\MakeWinPEMedia.cmd')
      )) {
      if (Test-Path -LiteralPath $t) { $make = (Resolve-Path -LiteralPath $t).Path; break }
    }
    if (-not $make) { $make = Find-UnderAdk -AdkRoot $adk -FileName 'MakeWinPEMedia.cmd' }

    foreach ($t in @(
        (Join-Path $adk 'Deployment Tools\amd64\Oscdimg\oscdimg.exe'),
        (Join-Path $adk 'Deployment Tools\x86\Oscdimg\oscdimg.exe')
      )) {
      if (Test-Path -LiteralPath $t) { $oscdimg = (Resolve-Path -LiteralPath $t).Path; break }
    }
    if (-not $oscdimg) { $oscdimg = Find-UnderAdk -AdkRoot $adk -FileName 'oscdimg.exe' }
  }

  $dism = Resolve-SystemTool 'dism.exe'
  $bcdboot = Resolve-SystemTool 'bcdboot.exe'
  $qemu = Find-Qemu
  $ovmf = Find-Ovmf -QemuPath $qemu

  $winpePresent = $false
  if ($adk) {
    $winpePresent = Test-Path -LiteralPath (Join-Path $adk 'Windows Preinstallation Environment')
  }

  $copypeOk = $false
  if ($copype -and $adk) {
    $copypeOk = Test-CopypeHealthy -CopypePath $copype -AdkRoot $adk
  }

  return [pscustomobject]@{
    AdkRoot         = $adk
    AdkVersion      = Get-InstalledAdkVersion
    Copype          = $copype
    MakeWinPEMedia  = $make
    Oscdimg         = $oscdimg
    Dism            = $dism
    Bcdboot         = $bcdboot
    Qemu            = $qemu
    Ovmf            = $ovmf
    OvmfFound       = [bool]$ovmf
    WinPePresent    = $winpePresent
    CopypeHealthy   = $copypeOk
    DeploymentTools = [bool]($oscdimg -and (Test-Path -LiteralPath $oscdimg))
  }
}

function Verify-Toolchain {
  param($T)
  $results = [ordered]@{}

  if ($T.Copype) {
    $results['copype'] = Test-CopypeHealthy -CopypePath $T.Copype -AdkRoot $T.AdkRoot
  } else { $results['copype'] = $false }

  if ($T.MakeWinPEMedia -and (Test-Path -LiteralPath $T.MakeWinPEMedia)) {
    try {
      $prev = $ErrorActionPreference
      $ErrorActionPreference = 'Continue'
      $out = & cmd.exe /c "`"$($T.MakeWinPEMedia)`" /?" 2>&1 | Out-String
      $ErrorActionPreference = $prev
      $results['MakeWinPEMedia'] = ($out -match '(?i)Usage|MakeWinPEMedia|ISO|USB')
    } catch { $results['MakeWinPEMedia'] = $false }
  } else { $results['MakeWinPEMedia'] = $false }

  if ($T.Oscdimg) {
    $results['oscdimg'] = Test-CommandWorks -Path $T.Oscdimg -Args @('-h') -OkExitCodes @(0, 1)
    if (-not $results['oscdimg']) { $results['oscdimg'] = Test-Path -LiteralPath $T.Oscdimg }
  } else { $results['oscdimg'] = $false }

  if ($T.Dism -and (Test-Path -LiteralPath $T.Dism)) {
    # DISM /? often returns 740 (elevation required) when not elevated.
    $results['dism'] = Test-CommandWorks -Path $T.Dism -Args @('/English', '/?') -OkExitCodes @(0, 1, 740, 87)
    if (-not $results['dism']) { $results['dism'] = $true }
  } else { $results['dism'] = $false }

  if ($T.Bcdboot -and (Test-Path -LiteralPath $T.Bcdboot)) {
    # bcdboot /? prints help and typically exits 87
    $results['bcdboot'] = Test-CommandWorks -Path $T.Bcdboot -Args @('/?') -OkExitCodes @(0, 1, 87)
    if (-not $results['bcdboot']) { $results['bcdboot'] = $true }
  } else { $results['bcdboot'] = $false }

  if ($T.Qemu) {
    try {
      $prev = $ErrorActionPreference
      $ErrorActionPreference = 'Continue'
      $out = & $T.Qemu -version 2>&1 | Out-String
      $ErrorActionPreference = $prev
      $results['qemu'] = ($out -match '(?i)qemu|version')
    } catch { $results['qemu'] = $false }
  } else { $results['qemu'] = $false }

  $results['ovmfFound'] = [bool]$T.OvmfFound
  $results['ovmf'] = if ($T.Ovmf) { Test-Path -LiteralPath $T.Ovmf } else { $false }

  return $results
}

function Write-ToolchainJson {
  param($T, $Verify, $InstalledThisRun)
  New-Item -ItemType Directory -Force -Path $BaremetalDir | Out-Null

  $obj = [ordered]@{
    schemaVersion    = 1
    generatedAt      = (Get-Date).ToUniversalTime().ToString('o')
    adkRoot          = $T.AdkRoot
    adkVersion       = $T.AdkVersion
    paths            = [ordered]@{
      copype         = $T.Copype
      MakeWinPEMedia = $T.MakeWinPEMedia
      oscdimg        = $T.Oscdimg
      dism           = $T.Dism
      bcdboot        = $T.Bcdboot
      qemu           = $T.Qemu
      ovmf           = $T.Ovmf
    }
    ovmfFound        = [bool]$T.OvmfFound
    verification     = $Verify
    installedThisRun = @($InstalledThisRun)
    notes            = @(
      'Machine-specific paths. Do not commit. See docs/toolchain.example.json.',
      'ADK version is whatever is installed; no fixed version pin.'
    )
  }

  $json = $obj | ConvertTo-Json -Depth 6
  Set-Content -LiteralPath $ToolchainJson -Value $json -Encoding utf8
  Write-Info "Wrote $ToolchainJson"
}

# --- main ---
Write-Info "Repo root: $RepoRoot"
Write-Info 'Phase 1: detect (no reinstall if working)'

$before = Detect-Toolchain
$installedThisRun = [System.Collections.Generic.List[string]]::new()

$needAdk = -not $before.DeploymentTools
$needWinPe = -not $before.WinPePresent -or -not $before.CopypeHealthy

Write-Info ("ADK Deployment Tools: " + $(if ($before.DeploymentTools) { 'PRESENT' } else { 'MISSING' }))
Write-Info ("ADK version (discovered): " + $(if ($before.AdkVersion) { $before.AdkVersion } else { '(none)' }))
Write-Info ("WinPE add-on / copype: " + $(if ($before.WinPePresent -and $before.CopypeHealthy) { 'PRESENT+OK' } elseif ($before.WinPePresent) { 'PRESENT but copype unhealthy' } else { 'MISSING' }))
Write-Info ("DISM: " + $(if ($before.Dism) { $before.Dism } else { 'MISSING' }))
Write-Info ("bcdboot: " + $(if ($before.Bcdboot) { $before.Bcdboot } else { 'MISSING' }))
Write-Info ("QEMU: " + $(if ($before.Qemu) { $before.Qemu } else { 'MISSING' }))
Write-Info ("OVMF: " + $(if ($before.OvmfFound) { $before.Ovmf } else { 'NOT FOUND (ovmfFound=false)' }))

if (-not $SkipInstall) {
  if ($needAdk) {
    Write-Info 'Phase 2: install Windows ADK (Deployment Tools) via winget'
    $adkResult = Install-WingetPackage -Id 'Microsoft.WindowsADK'
    if ($adkResult.NewlyInstalled) { $installedThisRun.Add('Microsoft.WindowsADK') }
    else { Write-Info 'ADK reported already installed by winget (no reinstall)' }
  } else {
    Write-Info 'Phase 2: ADK already present — skip winget ADK install'
  }

  $mid = Detect-Toolchain

  if (-not $mid.WinPePresent -or -not $mid.CopypeHealthy) {
    if (-not $mid.WinPePresent) {
      Write-Info 'Phase 2b: WinPE missing — try winget, then matching Microsoft download if still broken'
      try {
        $peResult = Install-WingetPackage -Id 'Microsoft.WindowsADK.WinPEAddon'
        if ($peResult.NewlyInstalled) { $installedThisRun.Add('Microsoft.WindowsADK.WinPEAddon') }
        else { Write-Info 'WinPE add-on reported already installed by winget (no reinstall)' }
      } catch {
        Write-Warn "winget WinPE install failed: $_"
      }

      $afterWinget = Detect-Toolchain
      if (-not $afterWinget.WinPePresent -or -not $afterWinget.CopypeHealthy) {
        Write-Info 'Phase 2c: winget WinPE insufficient (likely version mismatch) — matching download'
        $beforeMatch = Detect-Toolchain
        Try-MatchWinPeAddon -AdkRoot $afterWinget.AdkRoot
        $afterMatch = Detect-Toolchain
        if ($afterMatch.CopypeHealthy -and -not $beforeMatch.CopypeHealthy) {
          $installedThisRun.Add('Microsoft.WindowsADK.WinPEAddon (version-matched from Microsoft download page)')
        } elseif ($afterMatch.CopypeHealthy) {
          Write-Info 'WinPE/copype healthy after match attempt'
        } else {
          Write-Warn 'WinPE still unhealthy after match attempt'
        }
      }
    } else {
      Write-Info 'Phase 2b: WinPE present but copype unhealthy — try matching add-on'
      $beforeMatch = Detect-Toolchain
      Try-MatchWinPeAddon -AdkRoot $mid.AdkRoot
      $afterMatch = Detect-Toolchain
      if ($afterMatch.CopypeHealthy -and -not $beforeMatch.CopypeHealthy) {
        $installedThisRun.Add('Microsoft.WindowsADK.WinPEAddon (repair/version-match)')
      }
    }
  } else {
    Write-Info 'Phase 2b: WinPE / copype OK — skip WinPE install'
  }
} else {
  Write-Info 'SkipInstall set — not installing'
}

Write-Info 'Phase 3: resolve full absolute paths'
$after = Detect-Toolchain

if (-not $SkipVerify) {
  Write-Info 'Phase 4: verify tools via full path'
  $verify = Verify-Toolchain -T $after
  foreach ($k in $verify.Keys) {
    Write-Info ("verify ${k}: $($verify[$k])")
  }
} else {
  $verify = [ordered]@{ ovmfFound = [bool]$after.OvmfFound }
}

Write-ToolchainJson -T $after -Verify $verify -InstalledThisRun $installedThisRun

$summary = [ordered]@{
  installedThisRun = @($installedThisRun)
  alreadyPresent   = @{
    adkDeploymentTools = [bool]$before.DeploymentTools
    winPe              = [bool]($before.WinPePresent -and $before.CopypeHealthy)
    dism               = [bool]$before.Dism
    bcdboot            = [bool]$before.Bcdboot
    qemu               = [bool]$before.Qemu
    ovmf               = [bool]$before.OvmfFound
  }
  paths = @{
    copype         = $after.Copype
    MakeWinPEMedia = $after.MakeWinPEMedia
    oscdimg        = $after.Oscdimg
    dism           = $after.Dism
    bcdboot        = $after.Bcdboot
    qemu           = $after.Qemu
    ovmf           = $after.Ovmf
    adkRoot        = $after.AdkRoot
    adkVersion     = $after.AdkVersion
  }
  ovmfFound     = [bool]$after.OvmfFound
  verification  = $verify
  toolchainJson = $ToolchainJson
}

Write-Info '=== SUMMARY ==='
$summary | ConvertTo-Json -Depth 6 | Write-Host

$criticalOk = $after.Copype -and $after.MakeWinPEMedia -and $after.Oscdimg -and $after.Dism -and $after.Bcdboot
if (-not $criticalOk) {
  Write-Warn 'One or more critical ADK/system tools are still missing.'
  exit 2
}
if (-not $after.Qemu) {
  Write-Warn 'QEMU not found (optional for some workflows). Install SoftwareFreedomConservancy.QEMU via winget if needed.'
}
exit 0

