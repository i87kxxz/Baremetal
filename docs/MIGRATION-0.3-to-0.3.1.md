# Migration: v0.3 to v0.3.1 (Windows Media Acquisition)

v0.3.1 adds an optional Studio image-source path for downloading Microsoft-hosted Windows media. Existing v0.3 local ISO and advanced WIM/ESD workflows continue unchanged.

## No engine or profile migration

There is no YAML schema migration and no provision-engine migration in v0.3.1. Existing profiles, `-WhatIf` / `-PlanOut` behavior, WinPE flow, disk safety gates, USB writer behavior, and PowerShell contracts remain unchanged.

The downloader ends by producing a local, inspected ESD/WIM for the same post-Inspect and USB-media workflow that v0.3 already uses. It does not add a media URL or download selection to profile YAML.

## Studio behavior

- Local ISO and advanced WIM/ESD selection remain available.
- Download selection is product, release, architecture, and language; v0.3.1 may expose x64 only.
- Edition selection remains after `IImageInspector`/DISM inspection, exactly as in the existing wizard.
- Interrupted downloads leave a resumable `.part` file and `.part.meta.json` sidecar when their state is valid. They are not completed media and must not be copied or referenced as an image payload.

## Operational note

The default MCT `products.cab` catalog provider is undocumented and replaceable. It is not a Microsoft-supported Baremetal API, and Microsoft-hosted media does not change that boundary. If it becomes unavailable or cannot validate a descriptor, use the separate browser fallback to open an official Microsoft software-download page, then select the downloaded local image in Studio.

See [MEDIA.md](MEDIA.md) for provider, validation, transfer, and integrity details.
