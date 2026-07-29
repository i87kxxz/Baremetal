# Profiles

This folder contains example YAML deployment profiles.

Profiles are user-facing deployment documents. They describe the target disk selector, image source, local account setup, OOBE behavior, password delivery, and safety policies. Every profile shape must match [../schemas/profile.schema.json](../schemas/profile.schema.json).

## Included Profiles

| File | Purpose |
|------|---------|
| `demo.yaml` | Synthetic demo profile used for safe local workflows. |
| `qemu-smoke.yaml` | Repo-side QEMU smoke profile. Keep it aligned with the WinPE overlay copy when behavior changes. |
| `win11-local.example.yaml` | Example for a user-supplied Windows WIM/ESD. |

## Rules

- Never commit real passwords.
- Never commit real Windows media.
- Use generated or file-delivered passwords for examples.
- Use `volume:BAREMETAL_DATA\...` paths for USB media profiles.
- Keep profile examples beginner-readable and commented only where helpful.

## Related Documentation

- [../docs/PROFILES.md](../docs/PROFILES.md)
- [../docs/USB.md](../docs/USB.md)
- [../docs/QEMU.md](../docs/QEMU.md)
