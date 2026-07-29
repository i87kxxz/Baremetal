# Source Projects

This folder contains the .NET solution for Baremetal Studio, shared libraries, the PowerShell bridge, and the post-provision runner.

## Projects

| Project | Purpose |
|---------|---------|
| `Baremetal.Studio/` | WPF desktop application and wizard UI. |
| `Baremetal.Studio.Tests/` | Studio view model and safety tests. |
| `Baremetal.Shared/` | Shared models, media services, imaging helpers, validation, and disk abstractions. |
| `Baremetal.Shared.Tests/` | Tests for shared contracts and services. |
| `Baremetal.PowerShellBridge/` | Runs the PowerShell engine and reads JSONL events. |
| `Baremetal.PowerShellBridge.Tests/` | Bridge tests. |
| `Baremetal.PostProvision/` | Installed-Windows first-sign-in application installer runner. |
| `Baremetal.PostProvision.Tests/` | PostProvision runner tests. |
| `Baremetal.sln` | Main .NET solution. |

## Common Commands

```powershell
dotnet build .\src\Baremetal.sln
dotnet test .\src\Baremetal.sln --nologo
dotnet run --project .\src\Baremetal.Studio\Baremetal.Studio.csproj
```

## Architecture Rules

- Studio is a UI over the engine, not a replacement for engine safety.
- Shared services should stay reusable and testable.
- Media acquisition is retained but archived/deferred unless the roadmap changes.
- PostProvision uses a separate runner and configuration. It must not change profile YAML semantics.

## Related Documentation

- [../docs/GUI.md](../docs/GUI.md)
- [../docs/USB.md](../docs/USB.md)
- [../docs/MEDIA.md](../docs/MEDIA.md)
- [../docs/V0.4_COMPLETION_REPORT.md](../docs/V0.4_COMPLETION_REPORT.md)
