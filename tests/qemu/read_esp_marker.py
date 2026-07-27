#!/usr/bin/env python3
"""Probe a GPT disk image for EFI\\Baremetal\\PROVISION_OK without loading the whole disk."""
from __future__ import annotations

import sys
import uuid
from pathlib import Path


def guid_str(b: bytes) -> str:
    b0 = b[0:4][::-1] + b[4:6][::-1] + b[6:8][::-1] + b[8:16]
    return str(uuid.UUID(bytes=b0))


def find_provision_ok(raw_path: Path) -> str | None:
    with open(raw_path, "rb") as f:
        # Protective MBR + GPT header
        f.seek(512)
        hdr = f.read(512)
        if hdr[0:8] != b"EFI PART":
            return None
        part_lba = int.from_bytes(hdr[72:80], "little")
        part_count = int.from_bytes(hdr[80:84], "little")
        part_size = int.from_bytes(hdr[84:88], "little")
        f.seek(part_lba * 512)
        entries = f.read(part_count * part_size)

        efi_type = "c12a7328-f81f-11d2-ba4b-00a0c93ec93b"
        for i in range(part_count):
            ent = entries[i * part_size : (i + 1) * part_size]
            if ent[0:16] == b"\x00" * 16:
                continue
            typ = guid_str(ent[0:16]).lower()
            if typ != efi_type:
                continue
            first = int.from_bytes(ent[32:40], "little")
            last = int.from_bytes(ent[40:48], "little")
            part_bytes = (last - first + 1) * 512
            tmp = raw_path.with_suffix(".efi-part.img")
            f.seek(first * 512)
            # Stream ESP partition only (typically ~260MiB)
            with open(tmp, "wb") as out:
                left = part_bytes
                while left:
                    chunk = f.read(min(8 * 1024 * 1024, left))
                    if not chunk:
                        break
                    out.write(chunk)
                    left -= len(chunk)

            import types

            sys.modules.setdefault("pkg_resources", types.ModuleType("pkg_resources")).declare_namespace = (
                lambda *a, **k: None
            )
            from pyfatfs.PyFatFS import PyFatFS

            fs = PyFatFS(filename=str(tmp), encoding="utf-8")
            try:
                for cand in [
                    "/EFI/Baremetal/PROVISION_OK",
                    "/EFI/Baremetal/PROVISION_OK.TXT",
                    "/Baremetal/PROVISION_OK",
                ]:
                    if fs.exists(cand):
                        with fs.open(cand, "r") as mf:
                            body = (mf.read() or "").strip()
                        return f"PROVISION_OK path={cand} body={body}"
                for cand in ["/EFI/Baremetal/PROVISION_FAIL", "/Baremetal/PROVISION_FAIL"]:
                    if fs.exists(cand):
                        with fs.open(cand, "r") as mf:
                            body = (mf.read() or "").strip()
                        return f"PROVISION_FAIL path={cand} body={body}"
            finally:
                fs.close()
    return None


if __name__ == "__main__":
    raw = Path(sys.argv[1])
    val = find_provision_ok(raw)
    if val is None:
        print("NO_MARKER")
        raise SystemExit(2)
    # Guest marker files may contain a UTF-8 BOM; keep stdout console-safe.
    safe = val.replace("\ufeff", "").encode(sys.stdout.encoding or "utf-8", errors="replace").decode(
        sys.stdout.encoding or "utf-8", errors="replace"
    )
    print(safe)
    raise SystemExit(0 if val.startswith("PROVISION_OK") else 3)
