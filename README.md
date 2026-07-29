# baremetal

Declarative bare-metal provisioning for Windows PE: YAML profile → plan → disk / image / unattend / boot.

**Status:** v0.1–v0.4 are complete. v0.3.1 Windows Media Acquisition is closed and archived; its implementation is retained as [deferred future work](docs/FUTURE_MEDIA_ACQUISITION.md). See the [v0.4 completion report](docs/V0.4_COMPLETION_REPORT.md).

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
.\scripts\ci-local.ps1 -SkipQemu -SkipInstall   # Pester + dotnet test (+ toolchain detect)
.\scripts\ci-local.ps1 -SkipQemu                # same, may install missing tools
.\scripts\ci-local.ps1                          # + QEMU ESP-disk smoke (synthetic; needs OVMF + WinPE media/ESP)
.\scripts\ci-local.ps1 -SkipDotNet -SkipQemu    # engine-only (Pester, no Studio solution tests)

# Optional BYO Windows WIM (never commit WIMs)
.\scripts\ci-local.ps1 -Full -WindowsWim D:\path\to\install.wim

# Studio / v0.2 honesty audit (skips QEMU; runs Pester + dotnet + doc/layout gates)
.\scripts\audit.ps1 -SkipInstall
```

### Rebuild WinPE ISO and ESP image

```powershell
.\winpe\build-winpe.ps1                          # elevated: out/baremetal-winpe.iso + out/winpe-working/media
python .\tests\qemu\create_esp_image.py          # out/baremetal-winpe-esp.raw (preferred QEMU boot)
# or: .\tests\qemu\rebuild-winpe-iso.ps1          # ISO-only refresh from existing media
```

Docs: [Documentation index](docs/README.md) · [Collaborators](Collaborators.MD) · [Roadmap](docs/ROADMAP.md) · [ARCHITECTURE](docs/ARCHITECTURE.md) · [QEMU / smoke](docs/QEMU.md) · [Profiles](docs/PROFILES.md) · [GUI / Studio](docs/GUI.md) · [USB Creator](docs/USB.md) · [Windows Media Acquisition](docs/MEDIA.md) · [Releases](docs/RELEASES.md)

## Baremetal Studio (v0.2–v0.3.1)

**Baremetal Studio** is the C# WPF desktop product over the same PowerShell engine.

- **v0.2:** Non-destructive configurator — profiles, plan preview, `-WhatIf` / `-PlanOut` dry-runs (no target-disk erase from the GUI).
- **v0.3:** **Bootable USB Creator** — ISO→WIM/ESD resolution, media staging, and USB write with `ERASE-<serial>` confirmation. See [docs/USB.md](docs/USB.md) for prerequisites and known limitations.
- **v0.3.1:** **Windows Media Acquisition** — closed/archived and disabled in Studio; implementation retained for future work.
- **v0.4:** **Post-Provision Application Installation** — selected applications install after the first configured administrator sign-in.

```powershell
# Open / build / run Studio (.NET 8 SDK)
dotnet build .\src\Baremetal.sln
dotnet run --project .\src\Baremetal.Studio\Baremetal.Studio.csproj
dotnet test .\src\Baremetal.sln --nologo
```

See [docs/GUI.md](docs/GUI.md) for Studio intent and safety guarantees, and [docs/RELEASES.md](docs/RELEASES.md) for the v0.x roadmap vs future products (Companion, Overlay, Baremetal Server as a separate product).

## Roadmap

| Version | Focus | Status |
|---------|--------|--------|
| **v0.1** | Frozen demo path: YAML → plan → WinPE stages → synthetic QEMU/OVMF smoke | Done (frozen) |
| **v0.2** | **Baremetal Studio** — profiles, safe dry-runs | Done |
| **v0.3** | **Bootable USB Creator** (ISO→WIM/ESD resolution included) | Done (known limitations documented) |
| **v0.3.1** | **Windows Media Acquisition** — retained subsystem | Closed / Archived (Deferred) |
| **v0.4** | Post-provision application installer hooks | Complete |
| **v0.5** | Safe post-install tweaks (documented, reversible) | Planned |
| **v0.6** | WinPE GUI over the same engine contracts | Planned |

## Profiles

See [docs/PROFILES.md](docs/PROFILES.md). Examples: [`profiles/demo.yaml`](profiles/demo.yaml) (synthetic), [`profiles/win11-local.example.yaml`](profiles/win11-local.example.yaml) (BYO Windows WIM).

## License

MIT — see [LICENSE](LICENSE). Third-party notices: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
