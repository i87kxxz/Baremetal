# QEMU expect markers

Machine-readable success/failure markers used by `tests/qemu/run-qemu-smoke.ps1`
and the WinPE `startnet` → `run-provision.ps1` path baked by `winpe/build-winpe.ps1`.

## Serial console (primary)

QEMU is launched with `-serial file:out/qemu-smoke-serial.log`.

| Marker | Meaning |
|--------|---------|
| `PROVISION_OK` | Full non-interactive provision succeeded. **Required for smoke PASS.** |
| `PROVISION_FAIL` | Guest provision failed; smoke exits non-zero immediately. |

Guest writes these via `Write-Host` and an explicit `echo …>COM1` so the host
serial capture sees them even when WinPE console is not redirected.

## On-disk markers (secondary)

After a successful run the engine also writes:

| Path | Writer |
|------|--------|
| `<WindowsRoot>\Baremetal\PROVISION_OK` | `Write-BaremetalProvisionOkMarker` |
| `<SessionRoot>\PROVISION_OK` | `Write-BaremetalProvisionOkMarker` |
| `X:\Baremetal\PROVISION_OK` | WinPE `run-provision.ps1` |
| `<EfiRoot>\EFI\Baremetal\PROVISION_OK` | WinPE `run-provision.ps1` (when EFI root known) |
| `<WindowsRoot>\Baremetal\IMAGE_APPLIED` | Image stage |
| `<EfiRoot>\EFI\Baremetal\BOOT_CONFIGURED` | Synthetic boot markers (no BCDBoot claim) |

Smoke does **not** require mounting the guest disk when serial contains `PROVISION_OK`.

## Disk identity

Smoke disk is always created with QEMU:

```text
-device virtio-blk-pci,drive=vd0,serial=BMTEST001
```

Guest provision must pass:

```text
-NonInteractive -AllowDestructive -ExpectedDiskSerial BMTEST001
```

Mismatch or unreadable serial is a hard failure (no soft-skip).

## OVMF gate

If `.baremetal/toolchain.json` lacks a usable OVMF path (`ovmfFound` / `paths.ovmf`):

```text
SKIPPED: OVMF firmware not configured
```

Exit code is **non-zero**. SeaBIOS must never be treated as a UEFI pass.

## Related scripts

| Script | Role |
|--------|------|
| `create-fixture-wim.ps1` | Synthetic WIM via DISM (may need admin) |
| `run-qemu-smoke.ps1` | Default OVMF + synthetic smoke |
| `run-qemu-full.ps1` | Optional BYO Windows WIM; skips if `-WindowsWim` omitted |
| `run-host-provision-smoke.ps1` | Host VHDX integration without QEMU guest |
