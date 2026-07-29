# Bootable USB Creator (v0.3)

Studio builds a **bootable provisioning USB** from prebuilt WinPE media (`out/winpe-working/media`) plus a resolved Windows image payload and profile.

Local **ISO inspection** and automatic **`install.wim` / `install.esd` resolution** are supporting capabilities of this workflow — not a separate product version. The engine never receives a raw `.iso` as `image.path`.

## Prerequisites

1. Build WinPE media once (elevated ADK/DISM): `.\winpe\build-winpe.ps1`
2. Confirm `out\winpe-working\media` exists (contains `EFI\Boot\bootx64.efi`, `sources\boot.wim`, etc.)
3. Provide a local Windows ISO, or a direct `.wim` / `.esd` (advanced)

## Volume layout (fixed labels)

| Partition | FS | GPT type | Volume label | Contents |
|-----------|----|----------|--------------|----------|
| **First** — WinPE boot | FAT32 | **ESP** `{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}` | **BM_BOOT** | Boot files from WinPE media (`EFI\Boot\bootx64.efi`, `sources\boot.wim`, …). Sized dynamically (≥1.5 GiB, boot tree + 256 MiB slack). FAT32 labels are capped at 11 characters (so not `BAREMETAL_BOOT`). |
| Data | NTFS | Basic Data | **BAREMETAL_DATA** | `Baremetal\profiles\`, `Baremetal\images\` (`install.wim` or `install.esd`), secrets sink, media marker |

**BM_BOOT is a true EFI System Partition.** v1.0 prioritizes UEFI compliance and firmware compatibility over Explorer convenience. The writer assigns a **temporary** drive letter (elevated) for copy + verify, then **removes** that letter before reporting success. Explorer may hide BM_BOOT afterward — that is **expected**, not a failure. Validation is the elevated writer / verify path only (not a non-elevated `dir` of the ESP).

Do **not** hardcode `X:\Baremetal\...` in media profiles. In WinPE, `X:` is typically a RAM disk, not the USB data volume.

### Profile image path (label-relative)

Media profiles use a label-relative path resolved at runtime:

```yaml
image:
  kind: windows
  type: wim
  path: volume:BAREMETAL_DATA\Baremetal\images\install.esd
  index: 6
```

At provision time the engine resolves `volume:BAREMETAL_DATA\...` to the current drive letter for that volume (and verifies the media marker). Relative paths under `Baremetal\` are also accepted once the data volume root is known.

### ESD

`image.type` remains **`wim`** in the schema. A path ending in `.esd` is valid when DISM `/Apply-Image` can apply it. Studio copies `.esd` as-is; v0.3 does not convert ESD→WIM.

## ISO → payload resolution

1. User selects a local Windows ISO (or WIM/ESD).
2. Studio mounts the ISO, finds `sources\install.wim` or `sources\install.esd`, lists editions.
3. The ISO remains **mounted until the payload copy into staging finishes**, then is always dismounted (`try/finally`).
4. Staging / USB receive the real `.wim` / `.esd` file; the profile points at the label-relative path above.

## USB target selection

- Candidates: **BusType = USB** and/or removable media.
- **Excluded:** System disk, Boot disk, WinPE source disks.
- Extra **warning** when a USB candidate appears as **Fixed**.
- Typed confirmation before wipe: `ERASE-<serial>`.
- Serials are sanitized to printable ASCII for CLI safety. Control characters and quote/backtick/backslash are stripped. If the cleaned serial is shorter than 2 characters (common on some USB sticks), confirm uses a stable fallback: `DISK{number}-{bus}-{sizeBytes}` (e.g. `ERASE-DISK1-USB-15500574720`).

## Preflight (required)

- **Capacity:** reject if the stick cannot hold WinPE boot files + image payload + headroom.
- **Same disk:** reject if the source ISO/WIM/ESD resides on the USB being written.

## Post-write verification

Elevated post-copy verify (hard-fail if any check fails):

- Boot partition GPT type == **ESP** (`{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}`)
- Boot filesystem == **FAT32**, label **BM_BOOT**
- `EFI\Boot\bootx64.efi` present with a reasonable size
- `sources\boot.wim` present with a reasonable size
- Profile under `Baremetal\profiles\` (on **BAREMETAL_DATA**)
- Windows image `install.wim` or `install.esd` under `Baremetal\images\`
- Media marker: `Baremetal\MEDIA_OK` (on **BAREMETAL_DATA**)
- Boot drive letter **removed** after verify (data letter may remain for host access)

Studio must **not** treat “ESP not visible in Explorer” as failure.

### FAT32 boot label

The ESP is FAT32. Volume labels longer than **11** characters are rejected/empty after format. v0.3 therefore uses **`BM_BOOT`** for the boot volume. The data volume remains **`BAREMETAL_DATA`** (NTFS; used by `volume:BAREMETAL_DATA\...` profile paths).

## Known limitations

- Requires prebuilt WinPE media (`.\winpe\build-winpe.ps1` → `out\winpe-working\media`).
- CI uses fixtures/mocks only — never physical USB wipe, never real Windows ISOs in the repo.
- Live USB Apply needs elevation and a suitable USB target on the host.
- Apply triggers a UAC elevation prompt when Studio is not already elevated (`ProcessUsbMediaWriter` re-launches the helper with `runas`). WhatIf does not require elevation.
- Microsoft Windows media download is **not** in v0.3 (see future **v0.3.1 Official Windows Media Downloader** in [RELEASES.md](RELEASES.md)).

## Related

- [GUI.md](GUI.md) — Studio surface
- [RELEASES.md](RELEASES.md) — roadmap
- [PROFILES.md](PROFILES.md) — profile schema
- [ARCHITECTURE.md](ARCHITECTURE.md) — engine / WinPE
