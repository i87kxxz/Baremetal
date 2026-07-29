# Tests

This folder contains automated and manual validation for the engine, Studio, media workflows, and QEMU smoke paths.

## Folder Layout

| Path | Purpose |
|------|---------|
| `unit/` | Pester tests for the PowerShell engine and WinPE helpers. |
| `qemu/` | QEMU, OVMF, WinPE, ESP, and PostProvision smoke helpers. |
| `fixtures/` | Small test inputs used by Pester and .NET tests. |

The .NET test projects live beside the production projects in `src/*Tests/`.

## Recommended Local Validation

```powershell
.\scripts\ci-local.ps1 -SkipQemu -SkipInstall
```

Use full QEMU smoke only when the required local toolchain and WinPE artifacts exist:

```powershell
.\scripts\ci-local.ps1
```

## Rules

- Do not commit Windows installation media.
- Do not commit QEMU output disks.
- Keep fixtures small and deterministic.
- Add regression tests for every bug fix.
- Add failure-path tests for destructive or safety-sensitive behavior.

## Related Documentation

- [../docs/QEMU.md](../docs/QEMU.md)
- [../docs/POSTPROVISION_VM_SMOKE.md](../docs/POSTPROVISION_VM_SMOKE.md)
- [../docs/ARCHITECTURE.md](../docs/ARCHITECTURE.md)
