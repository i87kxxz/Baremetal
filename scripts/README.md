# Scripts

This folder contains helper scripts for bootstrap, local validation, engine invocation, audit, and USB workflows.

## Script Map

| Script | Purpose |
|--------|---------|
| `bootstrap-deps.ps1` | Detects and optionally installs local toolchain dependencies. |
| `ci-local.ps1` | Runs the recommended local validation flow. |
| `audit.ps1` | Runs documentation, layout, and safety-oriented audit checks. |
| `invoke-engine.ps1` | Helper for calling the PowerShell engine. |
| `invoke-usb-media.ps1` | Helper for USB media workflows. |
| `UsbMediaBootVerify.ps1` | Verifies USB boot media layout. |

## Rules

- Prefer detect-first behavior.
- Do not assume local machine paths.
- Do not hide destructive behavior.
- Keep scripts safe for repeated local use.
- Document new parameters when adding them.

## Related Documentation

- [../docs/ARCHITECTURE.md](../docs/ARCHITECTURE.md)
- [../docs/QEMU.md](../docs/QEMU.md)
- [../docs/USB.md](../docs/USB.md)
