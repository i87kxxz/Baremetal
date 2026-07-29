# Future Work: Windows Media Acquisition

**Status:** Deferred. v0.3.1 is closed and archived. The implementation is frozen, not removed.

## Current implementation status

The isolated Studio subsystem remains complete enough for controlled development: `IMediaProvider`, `IMediaTransferService`, `IMicrosoftDownloadPageLauncher`, provider implementations, transfer/resume models, validation, tests, and the dormant Studio source-page commands are retained. The normal Browse and Inspect source workflow is the only active Studio workflow.

## Current blockers

- Consumer Windows media acquisition has no documented Microsoft API contract for this use.
- The MCT catalog and download descriptors are undocumented and can change without notice.
- Provider availability, redirects, CDN URL lifetime, and integrity metadata need sustained production validation.
- Microsoft does not support Baremetal as a media-acquisition client.

## Why postponed

The feature is useful but not required for deployment, and its external dependency risk is inappropriate for the current release focus. v0.4 prioritizes post-provision software installation after Windows has booted.

## Before re-enabling

1. Revalidate all provider host, redirect, descriptor, and resume protections against current Microsoft behavior.
2. Establish repeatable integration coverage using approved test media or a supported provider contract.
3. Confirm catalog freshness, error handling, integrity messaging, and browser fallback behavior.
4. Review the Studio UI and documentation for current Microsoft policy and product availability.
5. Explicitly approve re-enabling the collapsed Studio section and catalog-loading entry point.

No redesign is required: the provider, transfer, browser fallback, models, tests, and documentation are intentionally preserved.
