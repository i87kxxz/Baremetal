#!/usr/bin/env python3
"""Create a GPT + FAT32 WinPE ESP disk image without elevation (userspace)."""
from __future__ import annotations

import os
import sys
import struct
import uuid
import shutil
from pathlib import Path

# pyfatfs depends on fs which needs pkg_resources (broken on some Python 3.14 installs)
import types
if "pkg_resources" not in sys.modules:
    _pr = types.ModuleType("pkg_resources")
    _pr.declare_namespace = lambda *_a, **_k: None  # type: ignore
    sys.modules["pkg_resources"] = _pr

from pyfatfs.PyFat import PyFat
from pyfatfs.PyFatFS import PyFatFS


EFI_TYPE = uuid.UUID("C12A7328-F81F-11D2-BA4B-00A0C93EC93B")
DISK_GUID = uuid.uuid4()
PART_GUID = uuid.uuid4()


def _crc32(data: bytes) -> int:
    import zlib
    return zlib.crc32(data) & 0xFFFFFFFF


def _guid_bytes(u: uuid.UUID) -> bytes:
    # GPT stores GUID in mixed-endian
    b = u.bytes
    return b[3::-1] + b[5:3:-1] + b[7:5:-1] + b[8:]


def write_gpt(raw_path: Path, part_offset_lba: int, part_size_lba: int, disk_size_lba: int) -> None:
    sector = 512
    # Protective MBR
    mbr = bytearray(sector)
    # one protective partition entry at offset 446
    mbr[446] = 0x00  # boot
    mbr[450] = 0xEE  # type GPT protective
    mbr[454:458] = struct.pack("<I", 1)  # start LBA
    mbr[458:462] = struct.pack("<I", min(disk_size_lba - 1, 0xFFFFFFFF))
    mbr[510:512] = b"\x55\xAA"

    # Partition entry (128 bytes)
    entry = bytearray(128)
    entry[0:16] = _guid_bytes(EFI_TYPE)
    entry[16:32] = _guid_bytes(PART_GUID)
    entry[32:40] = struct.pack("<Q", part_offset_lba)
    entry[40:48] = struct.pack("<Q", part_offset_lba + part_size_lba - 1)
    # name "EFI System"
    name = "EFI System".encode("utf-16le")
    entry[56:56 + len(name)] = name

    entries = bytearray(128 * 128)
    entries[0:128] = entry
    entries_crc = _crc32(entries)

    def make_header(current_lba: int, alt_lba: int, entries_lba: int) -> bytes:
        hdr = bytearray(sector)
        hdr[0:8] = b"EFI PART"
        hdr[8:12] = struct.pack("<I", 0x00010000)
        hdr[12:16] = struct.pack("<I", 92)
        # CRC later at 16:20
        hdr[24:32] = struct.pack("<Q", current_lba)
        hdr[32:40] = struct.pack("<Q", alt_lba)
        hdr[40:48] = struct.pack("<Q", 34)  # first usable
        hdr[48:56] = struct.pack("<Q", disk_size_lba - 34)  # last usable (approx)
        hdr[56:72] = _guid_bytes(DISK_GUID)
        hdr[72:80] = struct.pack("<Q", entries_lba)
        hdr[80:84] = struct.pack("<I", 128)
        hdr[84:88] = struct.pack("<I", 128)
        hdr[88:92] = struct.pack("<I", entries_crc)
        crc = _crc32(hdr[:92])
        hdr[16:20] = struct.pack("<I", crc)
        return bytes(hdr)

    primary = make_header(1, disk_size_lba - 1, 2)
    backup_entries_lba = disk_size_lba - 33
    backup = make_header(disk_size_lba - 1, 1, backup_entries_lba)

    with open(raw_path, "r+b") as f:
        f.seek(0)
        f.write(mbr)
        f.seek(sector * 1)
        f.write(primary)
        f.seek(sector * 2)
        f.write(entries)
        f.seek(sector * backup_entries_lba)
        f.write(entries)
        f.seek(sector * (disk_size_lba - 1))
        f.write(backup)


def copy_tree_to_fat(fat_path: Path, src_root: Path) -> None:
    fs = PyFatFS(filename=str(fat_path), encoding="utf-8")
    try:
        for dirpath, dirnames, filenames in os.walk(src_root):
            rel = os.path.relpath(dirpath, src_root)
            if rel == ".":
                dest_dir = "/"
            else:
                dest_dir = "/" + rel.replace("\\", "/")
                # ensure directory exists
                parts = [p for p in dest_dir.split("/") if p]
                cur = ""
                for p in parts:
                    cur = cur + "/" + p
                    if not fs.exists(cur):
                        fs.makedir(cur)
            for name in filenames:
                src = Path(dirpath) / name
                dest = (dest_dir.rstrip("/") + "/" + name).replace("//", "/")
                # Skip enormous language resource trees? Keep all for fidelity.
                print(f"  + {dest} ({src.stat().st_size} bytes)")
                with open(src, "rb") as inf, fs.open(dest, "wb") as outf:
                    shutil.copyfileobj(inf, outf, length=1024 * 1024)
    finally:
        fs.close()


def main() -> int:
    repo = Path(__file__).resolve().parents[2]
    media = repo / "out" / "winpe-working" / "media"
    if not (media / "sources" / "boot.wim").exists():
        media = repo / "out" / "winpe-work" / "media"
    if not (media / "EFI" / "Boot" / "bootx64.efi").exists():
        print(f"ERROR: media not found under {media}", file=sys.stderr)
        return 1

    out_raw = repo / "out" / "baremetal-winpe-esp.raw"
    out_vhdx = repo / "out" / "baremetal-winpe-esp.vhdx"
    fat_tmp = repo / "out" / "qemu-smoke" / "_esp_fat.img"
    fat_tmp.parent.mkdir(parents=True, exist_ok=True)

    # Size: media ~534MiB + FAT overhead -> 1536MiB partition
    part_size = 1536 * 1024 * 1024
    part_lba = 2048
    sector = 512
    part_size_lba = part_size // sector
    # disk = protective + GPT + partition + backup GPT
    disk_size_lba = part_lba + part_size_lba + 34
    disk_size = disk_size_lba * sector

    print(f"[esp] media={media}")
    print(f"[esp] creating FAT32 {part_size} bytes -> {fat_tmp}")
    if fat_tmp.exists():
        fat_tmp.unlink()
    # pyfatfs mkfs opens rb+ and expects the file to already exist
    with open(fat_tmp, "wb") as f:
        f.truncate(part_size)

    fat = PyFat()
    fat.mkfs(
        str(fat_tmp),
        PyFat.FAT_TYPE_FAT32,
        size=part_size,
        label="WINPE",
    )
    fat.close()

    print("[esp] copying WinPE media into FAT32 (this takes a few minutes)...")
    copy_tree_to_fat(fat_tmp, media)

    print(f"[esp] assembling GPT disk {out_raw} ({disk_size} bytes)")
    # Create sparse-ish file
    with open(out_raw, "wb") as f:
        f.truncate(disk_size)

    write_gpt(out_raw, part_lba, part_size_lba, disk_size_lba)

    with open(out_raw, "r+b") as dst, open(fat_tmp, "rb") as src:
        dst.seek(part_lba * sector)
        shutil.copyfileobj(src, dst, length=1024 * 1024)

    # Convert to VHDX for convenience (optional)
    qemu_img = Path(r"C:\Program Files\qemu\qemu-img.exe")
    if qemu_img.exists():
        print(f"[esp] converting to VHDX {out_vhdx}")
        if out_vhdx.exists():
            out_vhdx.unlink()
        import subprocess
        subprocess.run(
            [str(qemu_img), "convert", "-f", "raw", "-O", "vhdx", str(out_raw), str(out_vhdx)],
            check=False,
        )

    # Verify boot files present via pyfat reopen
    fs = PyFatFS(filename=str(fat_tmp), encoding="utf-8")
    for must in ["/EFI/Boot/bootx64.efi", "/sources/boot.wim", "/Baremetal/run-baremetal.ps1"]:
        if not fs.exists(must):
            print(f"ERROR missing {must}", file=sys.stderr)
            fs.close()
            return 2
        print(f"[esp] verified {must}")
    fs.close()

    print(f"[esp] OK raw={out_raw}")
    if out_vhdx.exists():
        print(f"[esp] OK vhdx={out_vhdx}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
