# Releases

## Archived: v0.3.1 Windows Media Acquisition

**Status:** Closed / Archived. The implementation is preserved but its Studio UI is disabled. Browse and Inspect remain the only active image-source workflow. See [FUTURE_MEDIA_ACQUISITION.md](FUTURE_MEDIA_ACQUISITION.md).

The default catalog source is the Microsoft Media Creation Tool (MCT) `products.cab` fwlink catalog. Microsoft does not document this as a public media-download API. Baremetal treats it as an **undocumented, replaceable provider**, not as a Microsoft-supported Baremetal integration. No HTML scraping is used. See [MEDIA.md](MEDIA.md).

### v0.3.1 scope and safety

- Studio download selection is limited to **product, release, architecture, and language**. v0.3.1 currently offers **x64** where available.
- Edition selection remains the existing post-download **Inspect** step; it is not a catalog/download selector.
- The provider accepts only HTTPS Microsoft hosts that it explicitly allowlists. Redirects outside that allowlist are rejected, and the final resolved host is logged.
- Downloads support resumable `.part` files with `.part.meta.json` metadata. Cancellation preserves valid partial state for a later resume; failed validation, incompatible resume state, hash mismatch, or invalid media never produces a completed output.
- Verification uses the existing image inspector/DISM path and requires at least one image edition. The catalog SHA-1 is only an integrity comparison, **not** an authenticity or security guarantee.
- A separate browser fallback opens Microsoft software-download pages only. It does not return a media descriptor and is not an `IMediaProvider`.

Migration guidance: [MIGRATION-0.3-to-0.3.1.md](MIGRATION-0.3-to-0.3.1.md).

---

## v0.1.0 (frozen engine)

**Status:** v0.1.0 is a **frozen** demo path. The engine, profiles, WinPE overlay, and synthetic QEMU/OVMF smoke gate are the supported surface for this tag.

### Honesty gates

| Gate | Honest claim |
|------|----------------|
| **Synthetic vs `-Full`** | Default CI proves **synthetic** image apply (`image.kind: synthetic`) only. Real Windows install / Boot Manager evidence requires an explicit **`-Full`** path with a **user-supplied** Windows WIM. The repo never ships Windows ISOs/WIMs. |
| **ESP-disk default** | Default QEMU smoke boots via **ESP-disk** (`out/baremetal-winpe-esp.raw` / `.vhdx`), not El Torito ISO. ISO StartImage under this QEMU+OVMF stack on Windows hosts is unreliable; do not treat ISO boot as the CI success path. |
| **SeaBIOS never UEFI pass** | OVMF is required for UEFI smoke. **SeaBIOS is never accepted as a UEFI pass.** Missing/unusable OVMF → non-zero failure, not a silent BIOS fallback. |

See [QEMU.md](QEMU.md) and [ARCHITECTURE.md](ARCHITECTURE.md) for the operational details behind these gates.

---

## v0.x roadmap

| Version | Focus | Status |
|---------|--------|--------|
| **v0.1** | Frozen demo path: YAML → plan → WinPE stages → synthetic QEMU/OVMF smoke | **Done** (v0.1.0 frozen) |
| **v0.2** | **Baremetal Studio** — C# WPF desktop configurator (profiles, safe dry-runs) | **Done** |
| **v0.3** | **Bootable USB Creator** from built WinPE media | **Done** (implementation complete; known limitations documented) |
| **v0.3.1** | **Windows Media Acquisition** — retained, deferred subsystem | Closed / Archived |
| **v0.4** | Post-provision application installer hooks | Complete |
| **v0.5** | Safe post-install tweaks (documented, reversible) | Planned |
| **v0.6** | WinPE GUI over the same engine contracts | Planned |
| **v0.7** | End-to-end (E2E) hardening and broader gate coverage | Planned |
| **v0.8** | Driver packaging / injection story | Planned |
| **v0.9** | Enterprise packaging and policy surface | Planned |
| **v1.0** | Stable desktop product line | Planned |

### v0.3 — Bootable USB Creator (details)

**Title:** Bootable USB Creator.

**Status:** Done (implementation complete). Known limitations are documented below and in [USB.md](USB.md).

Local ISO inspection and automatic `install.wim` / `install.esd` resolution are included as **supporting capabilities** of the USB creation workflow. The engine continues to apply only real WIM/ESD paths (`image.type: wim`); Studio/media builder resolves ISO → payload and writes label-relative paths on volume **BAREMETAL_DATA** (never hardcoded `X:\Baremetal\...`).

CI evidence: Pester and `dotnet test` suites passing; `AUDIT_RESULT=PASS` (see current CI / audit run — do not treat historical counts in prose as frozen).

See [USB.md](USB.md) for layout labels (`BM_BOOT` ESP / `BAREMETAL_DATA`), preflight, and verification. **BM_BOOT** is a true EFI System Partition; Explorer may hide it after the temporary letter is removed — validation is elevated writer verify only.

#### Known limitations (v0.3)

- Requires prebuilt WinPE media (`winpe/build-winpe.ps1` → `out/winpe-working/media`).
- Physical USB wipe/write is **not** exercised in CI (mocks/fixtures only).
- Live Apply needs elevation and a real removable/USB target; host environment constraints apply.
- Microsoft Windows ISO download was **out of scope** for v0.3; it is added by **v0.3.1** only.

**Not in v0.3:** downloading Windows media from Microsoft. That capability belongs to **v0.3.1 Windows Media Acquisition** — do **not** fold it into v0.4.

---

## v0.4 Post-Provision Application Installation

**Status: Complete.** v0.4 begins after Windows installation and first boot. Studio selects catalog applications and the isolated `Baremetal.PostProvision` runner installs them through Winget. The runner persists per-application results, prefers machine scope, retries within bounded limits, continues after package failures, and removes its one-time task only after writing a terminal summary. The optional installed-Windows handoff is conditional and failure-isolated. See [V0.4_COMPLETION_REPORT.md](V0.4_COMPLETION_REPORT.md).

## Post-v1.0 (same desktop product line)

| Version | Focus |
|---------|--------|
| **v1.1** | Baremetal Companion |
| **v1.2** | Capture & Replay |
| **v1.3** | Gaming Overlay |

These ride the **desktop** version line after v1.0. They are not part of the current v0.x implementation scope.

---

## Future Products (Not part of v0.x)

- Baremetal Companion
- Baremetal Server (separate product / separate repository after v1.x; own version line)
- Capture & Replay Buffer
- Gaming Overlay
- RAM tools / Windows Cleaner / VPS Automation (deferred ideas)

> These are long-term ecosystem products and are intentionally excluded from the current v0.x implementation.
> Baremetal Studio is the v0.x desktop product (starts at v0.2); it is not deferred.
> Baremetal Server is not a v2.0 tag of this desktop repo.

---

## Deferred now

Explicitly **out of scope** for the current v0.3.1 work:

- Companion
- Overlay
- Video Capture
- RAM tools
- Windows Cleaner
- Baremetal Server
- VPS Automation
- Future v0.5 work (not started)
