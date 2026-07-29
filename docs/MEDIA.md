# Windows Media Acquisition (v0.3.1)

Baremetal Studio v0.3.1 can acquire selected Windows installation media that is hosted by Microsoft. This is a convenience path into the existing Studio image inspection and USB-creation workflow; it is not a new provision-engine or USB-writer contract.

## Source and support boundary

There is no documented public Microsoft API for consumer Windows media acquisition. The default provider obtains the Microsoft Media Creation Tool (MCT) `products.cab` catalog through its fwlink and resolves Microsoft-hosted download descriptors from that catalog.

That catalog is **undocumented**, can change without notice, and is not a stable or Microsoft-supported API for Baremetal. The integration is intentionally behind `IMediaProvider` so this source can be replaced without changing the transfer layer or Studio workflow. Baremetal does not scrape Microsoft HTML pages.

Microsoft hosts the media. Microsoft does not support Baremetal or endorse this integration as an API client.

If the provider cannot offer a safe descriptor, Studio can use a separate `IMicrosoftDownloadPageLauncher` browser fallback. The fallback only opens an official Microsoft software-download page; it does not act as an `IMediaProvider`, return a descriptor, or bypass validation.

## Studio selection and inspection

The download UI selects only:

- product;
- release;
- architecture (v0.3.1 may list x64 only); and
- language.

Edition is not a download selection. After a completed download, Studio uses the existing `IImageInspector`/DISM workflow to inspect the ESD/WIM and present its editions. A media file with zero discoverable images is invalid and cannot enter the normal wizard path.

## Catalog behavior

- Catalog results are cached with a TTL and retain a last-known-good catalog for resilience.
- Cached catalog data can help populate choices, but cached CDN download URLs are never reused after their validity window; a download request resolves a current descriptor.
- The catalog's SHA-1 is used only to compare transfer integrity when supplied. It is **not** an authenticity, signing, or security guarantee.
- Malformed catalog data, invalid paths, or unresolvable selections fail explicitly rather than producing a download.

## Host and redirect validation

The provider owns the list of approved Microsoft source hosts. Before a transfer starts, it validates:

- HTTPS only;
- source host is explicitly allowlisted by the provider;
- every redirect remains within that allowlist; and
- the resolved filename and output path are safe.

The final resolved host is logged. The transfer component itself remains provider-agnostic: it transfers only a descriptor already accepted by the provider's host-validation rules.

## Transfer, resume, and cancellation

Downloads stage to a `.part` file with a matching `.part.meta.json` sidecar. The sidecar records the URL, content length, ETag, Last-Modified value, expected hash, and selection identity.

On resume, Baremetal verifies that the saved metadata, validators, and media identity still match the newly resolved descriptor. It rejects incompatible metadata, changed ETags, changed content, or servers that ignore a requested byte range instead of risking a corrupt result. If a short-lived CDN URL expires, Baremetal re-resolves the selection before continuing.

Cancellation is distinct from failure: it preserves a valid `.part` file and sidecar for resume and never renames the partial file to its final output. Hash mismatch, invalid image inspection, path validation failure, or incompatible resume metadata also never produce a completed output.

## Scope boundary

v0.3.1 does not change the provision engine, USB writer, disk apply path, YAML schema, `-WhatIf`, post-inspection wizard behavior, or PowerShell contracts. It stops at acquiring and validating a local image for the existing Studio workflow.

See [GUI.md](GUI.md), [RELEASES.md](RELEASES.md), and [MIGRATION-0.3-to-0.3.1.md](MIGRATION-0.3-to-0.3.1.md).
