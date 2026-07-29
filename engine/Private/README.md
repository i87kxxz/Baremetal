# Engine Private Internals

This folder contains internal engine implementation. Code here is loaded by the module, but it is not the public API.

Use this area for stage implementations, helpers, and engine-owned contracts that should not be called directly by Studio or by external users.

## Area Map

| Folder | Purpose |
|--------|---------|
| `Boot/` | Boot configuration and success markers. |
| `Cleanup/` | Cleanup for temporary provision artifacts and secrets. |
| `Disk/` | Target disk selection and partition layout. |
| `Events/` | Structured JSON event output. |
| `Hardware/` | Hardware hints and host/target discovery helpers. |
| `Image/` | Image path resolution and image apply logic. |
| `Logging/` | Engine logging and redaction-aware output. |
| `PostProvision/` | Installed-Windows handoff for post-provision work. |
| `Secrets/` | Secret sink behavior. |
| `State/` | Session and persistent provisioning state. |
| `Templating/` | Profile template expansion. |
| `Types/` | Internal object/type helpers. |
| `Unattend/` | Unattended setup XML generation. |
| `Validation/` | Profile and schema validation. |

## Rules For Changes

- Keep private helpers small and stage-focused.
- Do not create a new public behavior from `Private/`; expose it through `Public/` only when it is an intentional contract.
- Add or update Pester tests when behavior changes.
- Update [../../docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md) when stage order, state, secrets, or destructive behavior changes.
