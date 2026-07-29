# Migration: v0.1 → v0.2 (Baremetal Studio)

v0.2 adds **Baremetal Studio** (desktop GUI) on top of the frozen v0.1 engine path. Existing WinPE / PowerShell workflows remain valid.

## Schema: additive locale fields

Profile schema changes for v0.2 are **additive**:

- Optional **locale** fields may be introduced for Studio UI and unattend/OOBE hints (language, region, keyboard, and related settings).
- v0.1 profiles without locale fields remain valid.
- Unknown required breaking fields are **not** part of this migration; engine validation stays backward-compatible for existing keys.

Consumers should treat missing locale as “engine / unattend defaults apply,” not as a hard failure.

## Authority

| Layer | Authority |
|-------|-----------|
| **Engine** (PowerShell module + stages) | Authoritative for plan build, schema validation, disk safety, WhatIf semantics, and provision results |
| **Studio** (WPF GUI) | Editor / preview / dry-run UX over engine contracts |

Studio must not invent parallel provision semantics. If Studio and engine disagree, **engine wins**.

## Safety: Studio does not erase disks

- Studio v0.2 is **non-destructive** by design.
- Dry-runs use **`-WhatIf`** and optional **`-PlanOut`**; no erase confirmation path is exposed as a default Studio action.
- Destructive apply (if ever offered later) remains an explicit engine / operator concern with existing NonInteractive and serial gates — not a silent GUI click.

See [GUI.md](GUI.md) and [RELEASES.md](RELEASES.md).
