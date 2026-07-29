# v0.4 Post-Provision first-sign-in VM smoke

This smoke is intentionally separate from the WinPE and provision smokes:

| Result | Owner | Success marker |
|---|---|---|
| WinPE boot smoke | `tests/qemu/run-qemu-smoke.ps1` | `PROVISION_OK` only |
| Windows provisioning | BYO Windows WIM/VM setup | Windows completes OOBE |
| Post-Provision first sign-in | `tests/qemu/run-postprovision-vm-smoke.ps1` | `POSTPROVISION_OK` |

## Why manual

The repository does not ship a Windows image or a local-administrator password. Adding AutoLogon to CI fixtures would persist credentials and would not be a safe smoke pattern. Therefore this first v0.4 VM smoke uses the `mock` provider and requires a tester to perform the configured administrator's first interactive sign-in.

## Procedure

1. Provision a BYO Windows VM until OOBE/first sign-in is ready. Confirm the WinPE phase separately with `PROVISION_OK`.
2. Mount the offline Windows volume on the host and prepare the smoke payload:

   ```powershell
   .\tests\qemu\run-postprovision-vm-smoke.ps1 -WindowsRoot E:\ -Administrator BMAdmin
   ```

3. Boot that VM and let SetupComplete run. Before signing in, confirm the one-time **Baremetal Post-Provision** task exists. If it does not, inspect `C:\ProgramData\Baremetal\PostProvision\task-registration.log`; setup continues safely even when task registration fails.
4. Sign in interactively as `BMAdmin`. The task uses the mock provider; it performs no package installation.
5. After the runner exits, verify all of the following in the guest:

   ```powershell
   Test-Path C:\ProgramData\Baremetal\PostProvision\POSTPROVISION_OK
   Get-Content C:\ProgramData\Baremetal\PostProvision\post-provision.log
   schtasks /query /tn "Baremetal Post-Provision"   # must report that the task does not exist
   ```

6. Shut down and remount the Windows volume, then verify the durable evidence:

   ```powershell
   .\tests\qemu\run-postprovision-vm-smoke.ps1 -WindowsRoot E:\ -VerifyOnly
   ```

`-VerifyOnly` writes `out/postprovision-vm-smoke/result.json` and prints `POSTPROVISION_OK` only when the terminal marker, state, and log exist and the scheduled-task file has been removed.
