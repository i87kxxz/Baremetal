# Wave 2: GPT EFI partitioning

Public entry point: `Invoke-BaremetalDiskStage`.

## Functions

| Function | Role |
|---|---|
| `Get-BaremetalDiskInventory` | Enumerate disks; `-InventoryOverride` for unit tests (no live wipe) |
| `Select-BaremetalTargetDisk` | bus/size/safety filters; refuses multi-match |
| `Confirm-BaremetalDiskErase` | Interactive `ERASE-<serial>`; `-ConfirmResponse` for tests |
| `New-BaremetalEfiSingleDiskpartScript` | diskpart script text for efi-single (unit-testable, no admin) |
| `Invoke-BaremetalEfiSingleLayout` | Apply EFI + MSR + Windows via Storage cmdlets |
| `New-BaremetalTestVhd` / `Remove-BaremetalTestVhd` | Temporary VHDx for integration tests |

## Safety gates

- `exclude_removable` / `exclude_winpe_media` (also treats boot/system disks as WinPE media when excluding)
- Multi-match refuse
- NonInteractive without `-AllowDestructive` fails
- NonInteractive `ExpectedDiskSerial` mismatch fails
- Interactive confirmation must type `ERASE-<serial>` (or supply `-ConfirmResponse` in tests)

## Admin / VHDx requirement

Live `Invoke-BaremetalEfiSingleLayout` (and VHDx round-trips via `New-BaremetalTestVhd`) require an **elevated** PowerShell session plus the Storage module (Hyper-V module for `New-VHD`/`Mount-VHD`).

Without elevation, unit tests cover:

1. Selector + confirmation safety gates via `-InventoryOverride`
2. `New-BaremetalEfiSingleDiskpartScript` / WhatIf layout dry paths (diskpart script generation)

Do **not** run destructive layout tests against host OS disks.
