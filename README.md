# baremetal

Declarative bare-metal provisioning for Windows PE: YAML profile → plan → disk / image / unattend / boot.

**Status:** v0.1 frozen demo path (synthetic CI; ESP-disk QEMU smoke).

![baremetal flow](docs/assets/flow.png)

```mermaid
flowchart LR
  YAML[YAML_profile] --> Plan[ProvisionPlan]
  Plan --> WinPE[WinPE_engine]
  WinPE --> Disk[Disk_stage]
  Disk --> Image[Image_stage]
  Image --> Unattend[Unattend_boot]
  Unattend --> OK[PROVISION_OK]
```

![PROVISION_OK success path](docs/assets/provision-ok.svg)

## What works

- Detect-first toolchain bootstrap (`scripts/bootstrap-deps.ps1`) → `.baremetal/toolchain.json` (gitignored)
- Profile load + schema validation
- Provision plans with `-WhatIf` / `-PlanOut`
- Disk safety (`bus_type`, multi-match refuse, NonInteractive erase rules)
- Synthetic image apply + local-account unattend + secret sink + cleanup policy
- WinPE ISO build (`winpe/build-winpe.ps1`) and **ESP disk image** for reliable OVMF boot
- QEMU+OVMF smoke with forced disk serial `BMTEST001` (`tests/qemu/run-qemu-smoke.ps1`)

## What this is not

- Not a UEFI-native firmware project
- Does **not** ship Windows ISOs/WIMs (bring your own for real Windows installs / `-Full`)
- Default CI does **not** claim El Torito ISO boot under OVMF (ESP-disk is the honest default)
- SeaBIOS is never accepted as a UEFI pass

## Quick start

```powershell
# Detect-first toolchain (writes .baremetal/toolchain.json; do not commit)
.\scripts\bootstrap-deps.ps1

Import-Module .\engine\Baremetal.psd1 -Force
Invoke-BaremetalProvision -Profile .\profiles\demo.yaml -WhatIf -PlanOut .\out\plan.json -ExpectedDiskSerial BMTEST001

# One-command local CI (recommended)
.\scripts\ci-local.ps1 -SkipQemu    # unit tests + toolchain ensure
.\scripts\ci-local.ps1              # + QEMU ESP-disk smoke (synthetic; needs OVMF + WinPE media/ESP)

# Optional BYO Windows WIM (never commit WIMs)
.\scripts\ci-local.ps1 -Full -WindowsWim D:\path\to\install.wim
```

### Rebuild WinPE ISO and ESP image

```powershell
.\winpe\build-winpe.ps1                          # elevated: out/baremetal-winpe.iso + out/winpe-working/media
python .\tests\qemu\create_esp_image.py          # out/baremetal-winpe-esp.raw (preferred QEMU boot)
# or: .\tests\qemu\rebuild-winpe-iso.ps1          # ISO-only refresh from existing media
```

Docs: [ARCHITECTURE](docs/ARCHITECTURE.md) · [QEMU / smoke](docs/QEMU.md) · [Profiles](docs/PROFILES.md)

## Roadmap

| Version | Focus |
|---------|--------|
| **v0.1** | Frozen demo path (this release): YAML → plan → WinPE stages → synthetic QEMU/OVMF smoke |
| **v0.2** | C# WPF configurator for profiles and safe dry-runs |
| **v0.3** | Bootable USB creator from built WinPE media |
| **v0.4** | Post-provision application installer hooks |
| **v0.5** | Safe post-install tweaks (documented, reversible) |
| **v0.6** | WinPE GUI over the same engine contracts |

## Profiles

See [docs/PROFILES.md](docs/PROFILES.md). Examples: [`profiles/demo.yaml`](profiles/demo.yaml) (synthetic), [`profiles/win11-local.example.yaml`](profiles/win11-local.example.yaml) (BYO Windows WIM).

## License

MIT — see [LICENSE](LICENSE). Third-party notices: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
