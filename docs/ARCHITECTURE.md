# Architecture

baremetal v0.1 is a **hybrid WinPE + PowerShell** provisioning engine. It is not a UEFI-native firmware project: firmware boots WinPE; PowerShell does the work.

## Runtime

```text
UEFI firmware (OVMF in QEMU) → WinPE (boot.wim) → startnet → Invoke-BaremetalProvision
```

WinPE media is built with the Windows ADK (`copype` + optional components + injected engine/profiles). Tool paths come from `.baremetal/toolchain.json` (see [bootstrap](#toolchain--bootstrap)), never from inventing PATH guesses at provision time.

## v0.4 Post-Provision

After Windows has first booted, `Baremetal.PostProvision` is a separate provider-based runner. Studio selects applications from a file-backed catalog and produces a separate runner configuration; it does not extend profile YAML or change provisioning semantics. The v0.4 Winget installer runs sequentially, records per-application results and scope, and uses a durable state file (`Pending`, `Running`, `Completed`, `CompletedWithFailures`, or `FatalFailure`). A single-instance lock and a three-launch ceiling prevent duplicate installation and infinite sign-in retries. The first-sign-in task is removed only after a durable terminal summary is written.

The installed-Windows handoff is opt-in through the process-local `BAREMETAL_POSTPROVISION_SOURCE_ROOT`, `BAREMETAL_POSTPROVISION_CONFIG`, and `BAREMETAL_POSTPROVISION_ADMIN` values. When all three are present during the existing unattend stage, the runner/config are copied under `ProgramData\Baremetal\PostProvision` and an idempotent `SetupComplete.cmd` helper registers the elevated first-logon task. Missing values are a strict no-op; staging errors are warnings and cannot fail provisioning.

### PostProvision retry and terminal rules

- `Pending` becomes `Running` before an installation attempt; the launch count is persisted first.
- Each application retries only within its bounded installer policy. Successful applications are skipped on a recovery launch; failed and unattempted applications remain eligible.
- A machine-scope Winget attempt is made first where the catalog supports it; a failed machine-scope path falls back to user scope and records the final scope.
- An unexpected runner failure returns to `Pending` for recovery, with at most three total launches. The third failed launch becomes `FatalFailure`.
- `Completed`, `CompletedWithFailures`, and `FatalFailure` are terminal. The final summary (and optional `POSTPROVISION_OK` marker) is written before terminal state is persisted and before the scheduled task is removed.

Windows Media Acquisition remains an archived, isolated subsystem; see [FUTURE_MEDIA_ACQUISITION.md](FUTURE_MEDIA_ACQUISITION.md).

## Stage pipeline

1. Resolve YAML profile (`schemas/profile.schema.json`)
2. `New-BaremetalProvisionPlan` (`-WhatIf` / `-PlanOut`; never destructive under WhatIf)
3. Disk: `bus_type` selector, erase safety, GPT `efi-single` (EFI + MSR + Windows)
4. Image: synthetic directory/WIM apply, or BYO Windows WIM (`image.kind: windows`)
5. Unattend: local accounts via secret sink (no long-lived plaintext in durable plans)
6. Boot: markers only for `kind: synthetic`; BCDBoot for `kind: windows`
7. Cleanup when `security.cleanup_unattend_secrets: true`
8. Emit `PROVISION_OK` (and guest EFI marker under `EFI\Baremetal\` when an EFI root exists)

## State model

Two stores matter in WinPE. They are **not** the same lifetime.

| Store | Typical path | Lifetime | Role |
|-------|--------------|----------|------|
| **Session** | `X:\baremetal-state\state.json` | Current WinPE boot (X: is often a RAM disk). **Lost on reboot.** | In-boot progress / crash recovery within the same session. |
| **Persistent (ESP)** | `<EFI>\EFI\Baremetal\state.json` (default root `S:\EFI\Baremetal` until letters settle) | Survives reboot after the target disk is partitioned. | Resume across reboot on the same disk serial. |
| Optional external | Writable USB data partition under `…\Baremetal\state.json` | Media lifetime | Never assumed for ISO/PXE-only boots. |

State JSON includes `schemaVersion`, `engineVersion`, `profileHash`, `diskSerial`, `currentStage`, `completedStages`, `updatedAtUtc`.

Resume rules:

- Refuse if `diskSerial` does not match the expected / selected disk.
- Refuse unsupported `schemaVersion`.

Session vs ESP is intentional: early stages may only have X:; after `efi-single` layout, persistent state can land on the target EFI system partition.

## Secrets

- Delivery via `secrets/` sink (gitignored); WinPE smoke uses `X:\Baremetal\secrets`
- Logs redact password-like tokens; never log plaintext passwords
- `password.output: console` is a hard error under `-NonInteractive`
- Cleanup removes temporary unattend copies when policy enabled
- Honest wording: minimize lifetime/references — not a guaranteed memory wipe

## Toolchain / bootstrap

`scripts/bootstrap-deps.ps1` is **detect-first**:

1. Discover ADK Deployment Tools, WinPE add-on (`copype` / `MakeWinPEMedia`), DISM, bcdboot, QEMU, OVMF
2. Install only what is missing (winget ADK / WinPE; version-matched WinPE download if `copype` is unhealthy)
3. Write machine-local `.baremetal/toolchain.json`

`.baremetal/` is **gitignored**. Do not commit toolchain JSON, WIMs, ISOs, or qcow2/raw smoke disks. See `docs/toolchain.example.json` for shape only.

Critical ADK tools missing → bootstrap exit `2`. QEMU/OVMF may be optional for some host workflows but are required for UEFI QEMU smoke.

## Layout

| Path | Role |
|------|------|
| `engine/` | PowerShell module (Public contracts + Private stages + vendored YAML) |
| `winpe/` | ISO build (`build-winpe.ps1`) + overlay injected into media |
| `profiles/` | Example / smoke YAML (repo copies; WinPE uses overlay copies) |
| `schemas/` | JSON Schema |
| `tests/unit/` | Pester unit tests |
| `tests/qemu/` | OVMF smoke, ESP image helpers, serial/marker gates |
| `scripts/` | `bootstrap-deps.ps1`, `ci-local.ps1` |
| `src/Baremetal.PostProvision/` | Provider interfaces, Winget runner, catalog, durable execution state |
| `.baremetal/` | Local toolchain discovery (gitignored) |
| `out/` | Build/smoke outputs (gitignored) |

## Rebuild WinPE artifacts

### Full WinPE tree + ISO (needs ADK; elevation for DISM)

```powershell
.\scripts\bootstrap-deps.ps1
.\winpe\build-winpe.ps1
```

Produces:

- `out/winpe-working/media/` — working WinPE media (BOOTX64, BCD, `sources\boot.wim`, overlay)
- `out/baremetal-winpe.iso` — El Torito ISO (useful for USB/DVD workflows; **unreliable under this QEMU+OVMF stack**)
- `out/baremetal-winpe.build.json` — build metadata including injected optional components

**WinPE optional components** injected by `winpe/build-winpe.ps1` (plus `en-us` language packs when present):

- `WinPE-WMI`, `WinPE-NetFx`, `WinPE-Scripting`, `WinPE-PowerShell`, `WinPE-StorageWMI`, `WinPE-DismCmdlets`

### ISO-only refresh from existing media (no DISM remount)

```powershell
.\tests\qemu\rebuild-winpe-iso.ps1
```

Uses ADK `oscdimg` with dual BIOS+UEFI El Torito bootdata against `out/winpe-working/media`.

### ESP disk image (preferred QEMU boot media)

ISO El Torito StartImage often stalls under OVMF on Windows hosts. Default smoke boots a **GPT + FAT32 ESP disk** instead:

```powershell
# Userspace (no admin): requires out/winpe-working/media and Python + pyfatfs
python .\tests\qemu\create_esp_image.py
# → out/baremetal-winpe-esp.raw  (optional .vhdx via qemu-img)
```

Elevated alternative (VHDX via diskpart):

```powershell
.\tests\qemu\create-winpe-boot-disk.ps1
# → out/baremetal-winpe-esp.vhdx
```

See [QEMU.md](QEMU.md) for how smoke selects ESP vs ISO.
