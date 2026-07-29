# QEMU / smoke testing

## OVMF is mandatory

UEFI smoke requires OVMF (`edk2-x86_64-code.fd` or equivalent) resolved in `.baremetal/toolchain.json` (`ovmfFound` + `paths.ovmf`).

**SeaBIOS never counts as a UEFI pass.** Missing or unusable OVMF → clear failure (non-zero exit), not a silent BIOS fallback.

## Default smoke boots via ESP-disk

After Wave3, the **default** QEMU smoke path is:

```text
OVMF → GPT ESP disk (WinPE media layout) → AHCI data disk serial=BMTEST001 → PROVISION_OK
```

| Artifact | Role |
|----------|------|
| `out/baremetal-winpe-esp.raw` | Preferred boot media: GPT + FAT32 with `EFI\Boot\bootx64.efi`, BCD, `sources\boot.wim`, Baremetal overlay |
| `out/baremetal-winpe-esp.vhdx` | Same idea; accepted if `.raw` is absent |
| `out/baremetal-winpe.iso` | El Torito fallback only |

**Honesty:** El Torito ISO StartImage is **unreliable** under this QEMU+OVMF stack on Windows hosts (often stalls at firmware boot). Prefer ESP. `run-qemu-smoke.ps1` builds the ESP image from `out/winpe-working/media` when media exists and ESP is missing (unless `-PreferIso`).

Guest COM1 is often silent under this layout. Smoke accepts either:

1. `PROVISION_OK` in `out/qemu-smoke-serial.log`, or
2. EFI marker on the **data** disk (`EFI\Baremetal\PROVISION_OK`), then appends proof lines to the serial log

## Disk serial BMTEST001

Destructive / NonInteractive QEMU and host smokes force target serial **`BMTEST001`**.

QEMU data disk (AHCI; stock WinPE without virtio block drivers):

```text
-device ide-hd,bus=ahci0.1,drive=vd0,serial=BMTEST001,bootindex=1
```

Guest provision flags:

```text
-NonInteractive -AllowDestructive -ExpectedDiskSerial BMTEST001
```

Unread or mismatched serial fails selection. WinPE entry (`winpe/overlay/run-baremetal.ps1`) defaults to `qemu-smoke.yaml` + `BMTEST001` when that profile is present.

> Note: smoke attaches the target as AHCI/IDE. The **injected** overlay profile `winpe/overlay/profiles/qemu-smoke.yaml` uses `disk.selector.bus_type: any` so selection keys off serial. Repo `profiles/demo.yaml` still documents `virtio` for a virtio-oriented demo; do not assume demo.yaml matches the ESP smoke bus without checking the overlay.

## Synthetic vs -Full (BYO Windows WIM)

| Mode | Image | Gate |
|------|-------|------|
| **Default CI** | Synthetic (`image.kind: synthetic`) — fixture / directory under WinPE media, **no Windows install WIM in repo** | `PROVISION_OK` (+ optional EFI marker) |
| **`-Full`** | User-supplied Windows WIM (`-WindowsWim <path>`) | Same smoke harness with `-Full`; Boot Manager evidence is best-effort in v0.1 |

This repository **never ships** Windows ISOs/WIMs. Do not commit `*.wim` / `*.iso` / `*.esd`.

Local one-shot:

```powershell
.\scripts\ci-local.ps1                          # unit + ESP qemu smoke (synthetic)
.\scripts\ci-local.ps1 -SkipQemu                 # unit tests only (still ensures toolchain)
.\scripts\ci-local.ps1 -Full -WindowsWim D:\path\to\install.wim
```

## Scripts

| Script | Role |
|--------|------|
| `scripts/ci-local.ps1` | One-command local CI: bootstrap detect, Pester unit, optional QEMU ESP smoke / `-Full` |
| `tests/qemu/run-qemu-smoke.ps1` | OVMF + **ESP preferred** (ISO fallback), data disk `serial=BMTEST001`, requires `PROVISION_OK` |
| `tests/qemu/run-smoke-lite.ps1` | Non-elevated **folder** smoke: enforces OVMF presence, runs image/unattend/boot stages to `out/smoke-lite`, writes markers (no guest VM) |
| `tests/qemu/run-qemu-full.ps1` | Optional BYO WIM path; skips with exit 0 if `-WindowsWim` omitted; delegates boot wait to `run-qemu-smoke.ps1 -Full` |
| `tests/qemu/run-postprovision-vm-smoke.ps1` | Dedicated v0.4 first-sign-in VM smoke prep/evidence verifier; mock provider, manual sign-in |
| `tests/qemu/create_esp_image.py` | Userspace GPT+FAT32 ESP from `out/winpe-working/media` (no admin) |
| `tests/qemu/create-winpe-boot-disk.ps1` | Elevated VHDX ESP via diskpart |
| `tests/qemu/rebuild-winpe-iso.ps1` | Rebuild ISO from existing media via `oscdimg` (no DISM remount) |
| `tests/qemu/run-host-provision-smoke.ps1` | Host VHDX + InventoryOverride serial `BMTEST001` (admin); not the default CI gate |
| `winpe/build-winpe.ps1` | Full ADK WinPE build → `out/baremetal-winpe.iso` + working media |

## Rebuild cheat sheet

```powershell
# 1) Toolchain (detect-first → .baremetal/toolchain.json)
.\scripts\bootstrap-deps.ps1

# 2) WinPE media + ISO (elevated for DISM)
.\winpe\build-winpe.ps1

# 3) ESP image for reliable OVMF boot
python .\tests\qemu\create_esp_image.py

# 4) Smoke
.\tests\qemu\run-qemu-smoke.ps1
```

Exit codes from smoke: `0` = `PROVISION_OK` gate passed; non-zero = OVMF missing, QEMU missing, timeout, or `PROVISION_FAIL`.

`PROVISION_OK` remains reserved for WinPE/provision evidence. v0.4 first-sign-in evidence uses the separate `POSTPROVISION_OK` marker and procedure in [POSTPROVISION_VM_SMOKE.md](POSTPROVISION_VM_SMOKE.md).
