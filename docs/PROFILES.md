# Profiles

Profiles are YAML documents validated by `schemas/profile.schema.json`.

## Minimal synthetic demo

See `profiles/demo.yaml`:

- `image.kind: synthetic` — CI/demo apply without a Windows install image
- `disk.selector.bus_type` — e.g. `virtio` for virtio-oriented demos; allowed values include `nvme`, `scsi`, `virtio`, `sata`, `any`
- `password.mode: generated` + `output: file` + `destination: provisioning-media`
- `security.cleanup_unattend_secrets: true`

**Default QEMU smoke** does not rely on `demo.yaml` alone. WinPE entry prefers `qemu-smoke.yaml` when present:

| Copy | Notes |
|------|--------|
| `winpe/overlay/profiles/qemu-smoke.yaml` | Injected into WinPE media; `bus_type: any`, synthetic image under `X:\Baremetal\images\synthetic-root` |
| `profiles/qemu-smoke.yaml` | Repo-side sibling; keep overlay in sync when changing smoke behavior |

Synthetic path is the **default CI** image story. No Windows WIM is required or committed.

## Bring your own Windows WIM / ESD

See `profiles/win11-local.example.yaml`:

- Set `image.kind: windows`
- Set `image.type: wim` (schema enum is **`wim` only** — never `iso`)
- Point `image.path` at your legally obtained `install.wim` **or** `install.esd`
- ESD is a first-class apply payload: DISM `/Apply-Image` is extension-agnostic; Baremetal does **not** convert ESD→WIM in v0.3
- Local accounts via unattend; online Microsoft account screens hidden when OOBE flags are set

### Label-relative media paths (Bootable USB Creator)

Profiles written onto Baremetal USB media must **not** hardcode `X:\Baremetal\...` (WinPE `X:` is typically a RAM disk). Use volume-label form instead:

```yaml
image:
  kind: windows
  type: wim
  path: volume:BAREMETAL_DATA\Baremetal\images\install.esd
  index: 1
```

At provision time the engine resolves `volume:BAREMETAL_DATA\...` to the current drive letter (and checks `Baremetal\MEDIA_OK`). See [USB.md](USB.md).

Use with optional full smoke:

```powershell
.\scripts\ci-local.ps1 -Full -WindowsWim D:\path\to\install.wim
```

`-Full` needs a **user** Windows WIM. The repo never ships one. Rebuild WinPE / overlay if the guest profile must reference that WIM path inside the PE environment.

## Templating

`hostname: BM-{{ serial }}` expands from the selected disk serial / `-ExpectedDiskSerial`.

QEMU destructive smokes force serial **`BMTEST001`** (see [QEMU.md](QEMU.md)).

## Safety

- Multi-match disk selectors refuse to continue
- NonInteractive destructive apply requires `-AllowDestructive` and `-ExpectedDiskSerial`
- Interactive erase confirmation phrase: `ERASE-<serial>`
- Session state (`X:\baremetal-state`) vs ESP persistent state (`EFI\Baremetal`) — see [ARCHITECTURE.md](ARCHITECTURE.md)

## Schema highlights

Required shape is enforced by `schemas/profile.schema.json` / `Test-BaremetalProfileSchema`:

- `disk.selector.bus_type`, layout (`efi-single`)
- `image.type` / `path` / `kind` (`synthetic` | `windows`)
- users + password delivery mode
- optional `oobe` and `security` blocks
