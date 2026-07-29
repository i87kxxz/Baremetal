# WinPE

This folder contains the Windows PE build workflow and the overlay files copied into the boot media.

Baremetal uses UEFI firmware to boot WinPE. After WinPE starts, PowerShell runs the Baremetal engine. The project is not a firmware project and does not replace Windows setup licensing or security requirements.

## Folder Layout

| Path | Purpose |
|------|---------|
| `build-winpe.ps1` | Builds WinPE working media and ISO artifacts. |
| `startnet.cmd` | WinPE startup entry point. |
| `overlay/` | Files injected into WinPE media. |
| `overlay/run-baremetal.ps1` | Guest-side provisioning entry script. |
| `overlay/profiles/` | Profiles included inside WinPE media. |
| `overlay/images/` | Synthetic image fixtures for smoke validation. |

## Typical Flow

```powershell
.\scripts\bootstrap-deps.ps1
.\winpe\build-winpe.ps1
python .\tests\qemu\create_esp_image.py
.\tests\qemu\run-qemu-smoke.ps1
```

## Rules

- Do not commit generated WinPE output.
- Keep overlay profiles aligned with repo-side smoke profiles.
- Keep QEMU smoke honest: OVMF is required for UEFI validation.
- Use ESP-disk boot as the preferred QEMU path.

## Related Documentation

- [../docs/ARCHITECTURE.md](../docs/ARCHITECTURE.md)
- [../docs/QEMU.md](../docs/QEMU.md)
- [../docs/USB.md](../docs/USB.md)
