# Baremetal Documentation

This folder contains the official project documentation. Use this page as the starting point when you need to understand the project, choose the right file to update, or onboard a new contributor.

## Start Here

| Document | Use it for |
|----------|------------|
| [../README.md](../README.md) | High-level project overview and quick start commands. |
| [../Collaborators.MD](../Collaborators.MD) | Contributor rules, beginner workflow, and repository guide. |
| [ROADMAP.md](ROADMAP.md) | Official roadmap from v0.1 through v1.0. |
| [ARCHITECTURE.md](ARCHITECTURE.md) | Engine architecture, runtime model, state, secrets, and toolchain design. |
| [RELEASES.md](RELEASES.md) | Release history, version scope, and deferred product boundaries. |

## Documentation By Task

## Repository Folder Guides

Each major project folder has a short README. Use these when you want a practical entry point before reading deeper docs.

| Folder | Guide | What it explains |
|--------|-------|------------------|
| `engine/` | [../engine/README.md](../engine/README.md) | PowerShell engine, public commands, and safety rules. |
| `engine/Private/` | [../engine/Private/README.md](../engine/Private/README.md) | Internal stage/helper layout. |
| `src/` | [../src/README.md](../src/README.md) | .NET solution, Studio, shared libraries, bridge, and PostProvision. |
| `tests/` | [../tests/README.md](../tests/README.md) | Pester, .NET tests, fixtures, and QEMU smoke validation. |
| `profiles/` | [../profiles/README.md](../profiles/README.md) | Example deployment profile purpose and rules. |
| `schemas/` | [../schemas/README.md](../schemas/README.md) | Profile and event schemas. |
| `scripts/` | [../scripts/README.md](../scripts/README.md) | Bootstrap, local CI, audit, and helper scripts. |
| `winpe/` | [../winpe/README.md](../winpe/README.md) | WinPE build and overlay layout. |
| `secrets/` | [../secrets/README.md](../secrets/README.md) | Local-only secret handling rules. |

### Deployment Engine

Read these when changing PowerShell provisioning behavior, WinPE stages, state, secrets, disk selection, image apply, unattend, or boot configuration.

- [ARCHITECTURE.md](ARCHITECTURE.md)
- [PROFILES.md](PROFILES.md)
- [QEMU.md](QEMU.md)
- [RELEASES.md](RELEASES.md)

Related code:

- `engine/`
- `schemas/profile.schema.json`
- `profiles/`
- `tests/unit/`
- `tests/qemu/`

### Baremetal Studio

Read these when changing the WPF desktop UI, wizard pages, profile editing, dry-run preview, diagnostics export, or image-source workflow.

- [GUI.md](GUI.md)
- [PROFILES.md](PROFILES.md)
- [MEDIA.md](MEDIA.md)
- [USB.md](USB.md)

Related code:

- `src/Baremetal.Studio/`
- `src/Baremetal.Shared/`
- `src/Baremetal.PowerShellBridge/`
- `src/Baremetal.Studio.Tests/`

### Bootable USB Creator

Read these when changing USB target selection, media layout, ISO inspection, WIM/ESD resolution, copy/verify behavior, or media profiles.

- [USB.md](USB.md)
- [GUI.md](GUI.md)
- [PROFILES.md](PROFILES.md)
- [ARCHITECTURE.md](ARCHITECTURE.md)

Related code:

- `src/Baremetal.Shared/Media/`
- `scripts/invoke-usb-media.ps1`
- `scripts/UsbMediaBootVerify.ps1`
- `tests/unit/Baremetal.UsbMedia.Tests.ps1`

### Windows Media Acquisition

Read these when touching the archived/deferred media acquisition subsystem.

- [MEDIA.md](MEDIA.md)
- [FUTURE_MEDIA_ACQUISITION.md](FUTURE_MEDIA_ACQUISITION.md)
- [MIGRATION-0.3-to-0.3.1.md](MIGRATION-0.3-to-0.3.1.md)
- [RELEASES.md](RELEASES.md)

Related code:

- `src/Baremetal.Shared/Media/`
- `src/Baremetal.Shared.Tests/`

Important: this subsystem is retained but hidden/deferred. Do not reactivate it without updating roadmap, release notes, Studio documentation, tests, and safety boundaries.

### Post-Provision

Read these when changing first-sign-in application installation, Winget integration, runner state, scheduled task behavior, terminal summaries, or VM smoke validation.

- [V0.4_COMPLETION_REPORT.md](V0.4_COMPLETION_REPORT.md)
- [POSTPROVISION_VM_SMOKE.md](POSTPROVISION_VM_SMOKE.md)
- [ARCHITECTURE.md](ARCHITECTURE.md)
- [GUI.md](GUI.md)

Related code:

- `src/Baremetal.PostProvision/`
- `src/Baremetal.PostProvision.Tests/`
- `engine/Private/PostProvision/`
- `tests/qemu/run-postprovision-vm-smoke.ps1`

### Testing And Smoke Validation

Read these when changing local CI, QEMU smoke, WinPE media build, or validation gates.

- [QEMU.md](QEMU.md)
- [POSTPROVISION_VM_SMOKE.md](POSTPROVISION_VM_SMOKE.md)
- [ARCHITECTURE.md](ARCHITECTURE.md)

Related code:

- `scripts/ci-local.ps1`
- `scripts/audit.ps1`
- `tests/qemu/`
- `tests/unit/`
- `src/*Tests/`

## Documentation Update Rules

When a change affects behavior, update documentation in the same pull request.

Use this rule of thumb:

- Architecture changed: update [ARCHITECTURE.md](ARCHITECTURE.md).
- User workflow changed: update the matching task document.
- Version scope changed: update [ROADMAP.md](ROADMAP.md) and [RELEASES.md](RELEASES.md).
- Profile shape changed: update [PROFILES.md](PROFILES.md) and `schemas/profile.schema.json`.
- Studio UI changed: update [GUI.md](GUI.md).
- USB media behavior changed: update [USB.md](USB.md).
- Media acquisition changed: update [MEDIA.md](MEDIA.md) and [FUTURE_MEDIA_ACQUISITION.md](FUTURE_MEDIA_ACQUISITION.md).
- PostProvision changed: update [V0.4_COMPLETION_REPORT.md](V0.4_COMPLETION_REPORT.md) or create a new version report if it belongs to a later milestone.

## File Placement Rules

Keep documentation close to the task it explains:

- Put project-wide policy and onboarding in `Collaborators.MD`.
- Put roadmap and milestone planning in `docs/ROADMAP.md`.
- Put release status and migration boundaries in `docs/RELEASES.md`.
- Put how-to guides in task-specific docs such as `USB.md`, `QEMU.md`, and `PROFILES.md`.
- Put folder introductions in that folder's local `README.md`.
- Put generated evidence, temporary logs, screenshots, WIMs, ISOs, ESDs, raw disks, and local machine data outside git-tracked docs.

## Beginner Reading Order

1. [../README.md](../README.md)
2. [../Collaborators.MD](../Collaborators.MD)
3. [ROADMAP.md](ROADMAP.md)
4. [ARCHITECTURE.md](ARCHITECTURE.md)
5. The task-specific document for the area you are changing.

## Safety Reminder

Baremetal touches boot media, disks, unattended setup, and post-install automation. Documentation must be as explicit as the code. If a workflow can erase data, change boot behavior, install software, or handle secrets, the docs must say what happens, when it happens, and how failure is reported.
