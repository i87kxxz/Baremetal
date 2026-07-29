# Schemas

This folder contains machine-readable contracts used by the engine, Studio, and tests.

## Files

| Path | Purpose |
|------|---------|
| `profile.schema.json` | YAML profile contract. |
| `events/event.schema.json` | JSONL event contract emitted by the engine for Studio and scripts. |

## Rules

- Update schemas whenever profile or event shapes change.
- Update matching tests when schemas change.
- Update documentation in the same change.
- Preserve backward compatibility unless migration docs are added.
- Keep schema errors useful for beginners.

## Related Documentation

- [../docs/PROFILES.md](../docs/PROFILES.md)
- [../docs/GUI.md](../docs/GUI.md)
- [../docs/ARCHITECTURE.md](../docs/ARCHITECTURE.md)
