# Third-Party Notices

This repository redistributes the following third-party components.

## YamlDotNet

- **Path:** `engine/lib/yaml/YamlDotNet.dll`
- **Version:** 16.3.0 (netstandard2.0)
- **Project:** https://github.com/aaubry/YamlDotNet
- **License:** MIT (see `engine/lib/yaml/LICENSE.txt`)
- **Use:** YAML profile parsing inside the WinPE PowerShell engine (no PowerShell Gallery dependency at runtime)
- **Loader:** `engine/lib/yaml/ConvertFrom-BaremetalYaml.ps1`

## JSON Schema validation

- **Path:** `engine/Private/Validation/Test-BaremetalProfileSchema.ps1`
- **License:** MIT (same as this project)
- **Use:** Focused PowerShell validator implementing rules from `schemas/profile.schema.json` (no external schema library required for v0.1)

## Microsoft Windows ADK / WinPE add-on

- **Not redistributed** by this project.
- Discovered or installed locally via `scripts/bootstrap-deps.ps1` (winget: `Microsoft.WindowsADK`, `Microsoft.WindowsADK.WinPEAddon`).
- Subject to Microsoft software license terms on the machine where installed.

## QEMU / OVMF (EDK II firmware images)

- **Not redistributed** by this project.
- Detected locally for UEFI smoke tests. OVMF is required; SeaBIOS is never treated as a UEFI pass.
