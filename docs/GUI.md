# Baremetal Studio

**Baremetal Studio** is the C# WPF desktop product over the existing PowerShell engine.

## Intent by version

| Version | Surface |
|---------|---------|
| **v0.2** | Non-destructive configurator: profiles, plan preview, `-WhatIf` / `-PlanOut` dry-runs |
| **v0.3** | **Bootable USB Creator** — write WinPE + profile + resolved Windows payload to a USB stick |
| **v0.3.1** | **Windows Media Acquisition** — closed/archived; subsystem retained as deferred future work |

Studio does **not** replace WinPE provision stages. Destructive **target-disk** provision still requires the engine’s serial / `-AllowDestructive` gates in WinPE.

## Contracts (engine remains authoritative)

| Surface | Role |
|---------|------|
| **`-WhatIf`** | Ordered operations only; no destructive disk/image work |
| **`-PlanOut`** | Persist a plan JSON for review / handoff |
| **JSONL bridge** | Host↔engine event stream for Studio UI progress and diagnostics |
| **USB writer (v0.3)** | Separate elevated media path; typed `ERASE-<serial>` before wipe; not provision `-AllowDestructive` |

Studio calls into the same public engine contracts for profile validation and dry-run. The engine remains the source of truth for provision semantics.

## JSONL events (`-EmitJsonEvents`)

Machine-readable progress lines are emitted to stdout when the engine is invoked with `-EmitJsonEvents` (Studio dry-run / `scripts/invoke-engine.ps1`). The envelope is defined by [`schemas/events/event.schema.json`](../schemas/events/event.schema.json).

| Field | Required | Notes |
|-------|----------|--------|
| `schemaVersion` | yes | Integer; current = `1` |
| `event` | yes | Name (e.g. `stage.progress`, `stage.completed`, `error`) |
| `timestampUtc` | yes | UTC date-time |
| `stage` | no | Provision stage name |
| `percent` | no | 0–100 progress |
| `message` | no | Human detail; **must not** contain plaintext secrets (engine redacts via `Protect-BaremetalLogMessage`) |

Sample line:

```json
{"schemaVersion":1,"event":"stage.progress","stage":"IMAGE","percent":42.5,"message":"Applying synthetic image","timestampUtc":"2026-07-28T00:00:00.0000000Z"}
```

Round-trip / parse coverage: `src/Baremetal.Shared.Tests/ProvisionEventTests.cs`, `src/Baremetal.PowerShellBridge.Tests/EngineJsonlStdoutReaderTests.cs`.

## v0.3 USB Creator (Studio)

- User picks a local Windows **ISO** (or advanced WIM/ESD). Studio mounts ISO, discovers `sources\install.wim` or `install.esd`, lists editions.
- ISO stays mounted until the payload is copied to staging; then always dismounted.
- Final media profile uses **`image.type: wim`** and a **label-relative** path on **BAREMETAL_DATA** — never a fake ISO path and never hardcoded `X:\Baremetal\...`.
- USB targets: BusType=USB (and/or removable); exclude System/Boot/WinPE source; warn when Fixed.
- Preflight: capacity + reject source residing on the same USB.
- Layout: **BM_BOOT** = first partition, FAT32 **ESP**; **BAREMETAL_DATA** = NTFS Basic Data. Temporary boot letter for elevated copy/verify is removed on success — Explorer may hide BM_BOOT (expected; not a Studio failure).
- Post-write verify (elevated): ESP GPT type, FAT32, `bootx64.efi`, `boot.wim`, profile, `install.wim|esd`, `Baremetal\MEDIA_OK`.

Details: [USB.md](USB.md).

## v0.3.1 Windows Media Acquisition (archived)

The download source is disabled in Studio. Its code, tests, and interfaces remain frozen for future work; Browse and Inspect are the active source workflow. See [FUTURE_MEDIA_ACQUISITION.md](FUTURE_MEDIA_ACQUISITION.md).

## v0.4 Post-Provision applications

Studio's Post-Provision page searches the versioned catalog, groups applications by category, supports multi-select, and remembers selections per user. A separate configuration is staged only when at least one application is selected. The installed-Windows handoff creates an idempotent first-logon registration helper for the configured local administrator; failures are non-fatal to provisioning.

- The image-source page offers **Download** alongside local ISO and advanced WIM/ESD selection.
- Download selection is **product, release, architecture, and language**. v0.3.1 may expose x64 only. **Edition is deliberately not selected here**: it remains the existing post-download Inspect step.
- The default source resolves a Microsoft-hosted download through an MCT `products.cab` catalog provider. This catalog is undocumented, may change without notice, and is isolated behind `IMediaProvider` so it can be replaced. Baremetal does not claim a Microsoft-supported API integration and does not scrape HTML.
- A separate browser fallback opens a Microsoft software-download page if acquisition cannot continue. It is not a provider and does not yield a selectable descriptor or bypass validation.
- The download UI reports the final resolved source host and preserves a valid partial download plus sidecar metadata after cancellation so the user may resume. It never presents a cancelled or failed transfer as complete.
- Before the image continues to the existing wizard flow, Studio verifies it with the normal image-inspection/DISM path and requires at least one discoverable edition.

See [MEDIA.md](MEDIA.md) for catalog, transfer, validation, and integrity limits.

## Non-goals

- No claim that Studio alone completes a full bare-metal install without WinPE
- No HTML scraping or claim of a Microsoft-supported Baremetal API
- No automatic edition choice before the existing Inspect step
- No change to the provision engine, USB writer, disk apply, YAML schema, `-WhatIf`, or PowerShell contracts
- No Companion, Overlay, Capture, Server, or other deferred products

## Safety guarantees

- **Passwords never enter Profile YAML as plaintext.** `PasswordBox` → in-memory `SecureString`; durable profile carries only `password.mode` / `output` / `destination`.
- **Diagnostics export redacts secrets.** Shared `SecretRedaction` on logs, YAML, and plan preview.
- **Review summarizes mode, not secrets.**
- **Dry-run stays non-destructive** (`-WhatIf` / `-PlanOut` only).
- **USB wipe (v0.3)** requires removable/USB target selection, review, and explicit `ERASE-<serial>` confirmation. CI never wipes physical USB.

## Related

- USB Creator: [USB.md](USB.md)
- Migration notes: [MIGRATION-0.1-to-0.2.md](MIGRATION-0.1-to-0.2.md)
- v0.3.1 migration: [MIGRATION-0.3-to-0.3.1.md](MIGRATION-0.3-to-0.3.1.md)
- Windows Media Acquisition: [MEDIA.md](MEDIA.md)
- Engine architecture: [ARCHITECTURE.md](ARCHITECTURE.md)
- Release / roadmap: [RELEASES.md](RELEASES.md)
