# Collaborators Guide

Welcome to Baremetal. This guide explains what the project does, how the repository is organized, and the rules every collaborator must follow.

Baremetal is a modern Windows deployment platform. It is designed to make Windows installation safe, repeatable, visible, and customizable. It is not a Windows ISO downloader, it does not bypass Microsoft licensing, and it does not hide destructive actions from the user.

## What Baremetal Does

Baremetal provisions Windows through a clear pipeline:

1. A YAML profile describes the target deployment.
2. The engine validates the profile and builds a provision plan.
3. WinPE boots on the target machine.
4. The engine prepares disks, applies the image, writes unattended setup files, configures boot, and records state.
5. Optional post-provision work runs after the first administrator sign-in, such as installing selected applications.

The project has both command-line/engine workflows and a desktop UI called Baremetal Studio. Studio does not replace the engine. It uses the same contracts so safety rules stay consistent.

## Current Project Status

The current documented milestone is v0.4 complete.

Completed:

- v0.1 Foundation engine and smoke path.
- v0.2 Baremetal Studio dry-run/configuration workflow.
- v0.3 Bootable USB Creator.
- v0.3.1 Windows Media Acquisition implementation retained but archived and hidden.
- v0.4 Post-Provision application installation runner.

Planned:

- v0.5 Driver Management.
- v0.6 System Customization.
- v0.7 Imaging.
- v0.8 Enterprise workflows.
- v0.9 Plugin system.
- v1.0 Stable production release.

Read the full roadmap in [docs/ROADMAP.md](docs/ROADMAP.md).

## Repository Map

| Path | Purpose |
|------|---------|
| `README.md` | Project overview and quick start. |
| `docs/` | User, developer, architecture, roadmap, and release documentation. |
| `engine/` | PowerShell provisioning module and WinPE stages. |
| `src/` | .NET solution, Studio UI, shared libraries, and PostProvision runner. |
| `profiles/` | Example deployment profiles. |
| `schemas/` | JSON schemas for profiles and event streams. |
| `scripts/` | Local CI, bootstrap, engine, audit, and USB helper scripts. |
| `tests/` | Unit tests, fixtures, QEMU smoke tests, and validation helpers. |
| `winpe/` | WinPE build scripts and overlay files injected into boot media. |
| `.baremetal/` | Local detected toolchain files. This is ignored by git. |
| `out/` | Build and smoke outputs. This is ignored by git. |

## Documentation Map

Start here:

- [docs/README.md](docs/README.md) explains where every documentation file belongs.
- [docs/ROADMAP.md](docs/ROADMAP.md) is the official project roadmap.
- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) explains the engine and runtime design.
- [docs/RELEASES.md](docs/RELEASES.md) tracks release history and version scope.

Task-specific docs:

- Profiles: [docs/PROFILES.md](docs/PROFILES.md)
- Studio UI: [docs/GUI.md](docs/GUI.md)
- USB Creator: [docs/USB.md](docs/USB.md)
- QEMU smoke testing: [docs/QEMU.md](docs/QEMU.md)
- Windows Media Acquisition: [docs/MEDIA.md](docs/MEDIA.md)
- Future media acquisition work: [docs/FUTURE_MEDIA_ACQUISITION.md](docs/FUTURE_MEDIA_ACQUISITION.md)
- Post-Provision VM smoke: [docs/POSTPROVISION_VM_SMOKE.md](docs/POSTPROVISION_VM_SMOKE.md)

## Development Rules

### 1. Reliability Comes First

Never trade reliability for features. If a feature makes deployment less predictable, it is not ready.

### 2. Everything Must Be Testable

No feature is complete without tests. Add unit tests for logic, integration tests for contracts, and smoke tests when the feature affects provisioning behavior.

### 3. Destructive Actions Must Be Explicit

Disk writes, USB wipes, image apply, and similar operations must have:

- validation;
- dry-run or preview support;
- clear confirmation gates;
- recovery or rollback when possible;
- visible logs and failure output.

### 4. No Hidden Behavior

Every action must be visible, documented, and explainable. Do not add background automation that silently changes user systems.

### 5. Preserve Existing Workflows

Backward compatibility is mandatory. If a behavior must change, add migration notes and keep older workflows working whenever possible.

### 6. Internet Is Optional Unless Requested

Core provisioning must not require internet access unless the user explicitly chooses an online feature.

### 7. Security First

Do not bypass Windows security, Secure Boot, TPM, licensing, or user consent. Do not log plaintext secrets. Do not commit ISOs, WIMs, ESDs, passwords, local toolchain files, or smoke output disks.

### 8. Architecture Leads Implementation

Follow the existing architecture before adding new abstractions. Keep engine contracts stable, keep Studio as a caller of those contracts, and isolate optional systems behind interfaces.

## Code Quality Rules

Required:

- readable code;
- small focused changes;
- structured logging;
- clear errors;
- dependency injection where the existing .NET code uses it;
- async APIs where the existing surface is asynchronous;
- schema updates when data contracts change;
- documentation updates for user-visible behavior.

Forbidden:

- hidden globals;
- magic numbers without named constants;
- silent failures;
- swallowed exceptions;
- duplicated business logic;
- breaking public APIs without migration docs;
- committing generated local artifacts.

## Definition of Done

A feature is done only when:

- architecture is understood and followed;
- implementation is complete;
- tests are added or updated;
- regression tests pass;
- documentation is updated;
- release notes or roadmap status are updated when needed;
- safety and failure paths are covered;
- manual validation is documented when automation is not possible;
- no critical known issues remain.

## Beginner Workflow

1. Read [README.md](README.md).
2. Read [docs/README.md](docs/README.md).
3. Read the feature-specific documentation for the area you want to change.
4. Run the safest local validation first:

   ```powershell
   .\scripts\ci-local.ps1 -SkipQemu -SkipInstall
   ```

5. Make a small change.
6. Add or update tests.
7. Run the relevant tests again.
8. Update docs before opening a pull request.

## Pull Request Checklist

Before submitting work, confirm:

- The change follows the current architecture.
- The change is scoped to one feature or bug.
- Destructive paths have validation and dry-run behavior.
- Secrets are redacted from logs and diagnostics.
- Tests cover success and failure paths.
- Documentation explains what changed.
- Release notes are updated when the change affects project scope.
- Local artifacts are not committed.

When in doubt, choose the safer behavior and document the limitation.
