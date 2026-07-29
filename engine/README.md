# Engine

This folder contains the PowerShell provisioning engine. It is the source of truth for deployment behavior.

The engine takes a validated profile, creates a provision plan, and runs the WinPE provisioning stages that prepare the target disk, apply the image, configure unattended setup, configure boot, clean temporary secrets, and write success/failure evidence.

## Folder Layout

| Path | Purpose |
|------|---------|
| `Baremetal.psd1` | PowerShell module manifest. |
| `Baremetal.psm1` | Module loader. |
| `Public/` | Supported commands called by users, scripts, Studio, and tests. |
| `Private/` | Internal implementation for stages, validation, logging, secrets, state, and helpers. |
| `lib/yaml/` | Vendored YAML parser support used by the engine. |

## Public Commands

| Command | Purpose |
|---------|---------|
| `Resolve-BaremetalProfile` | Loads and validates a YAML profile. |
| `New-BaremetalProvisionPlan` | Converts a profile into an ordered plan. |
| `Invoke-BaremetalProvision` | Main provisioning entry point. |
| `Invoke-BaremetalStages` | Runs selected stage logic from a resolved plan. |

## Safety Rules

- `-WhatIf` must not perform destructive work.
- Non-interactive destructive runs require explicit serial confirmation gates.
- Disk selection must fail closed when the target is ambiguous.
- Plaintext secrets must not be logged.
- Public command behavior must remain backward compatible unless migration docs are added.

## Related Documentation

- [../docs/ARCHITECTURE.md](../docs/ARCHITECTURE.md)
- [../docs/PROFILES.md](../docs/PROFILES.md)
- [../docs/QEMU.md](../docs/QEMU.md)
- [../Collaborators.MD](../Collaborators.MD)
