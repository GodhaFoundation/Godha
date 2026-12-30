#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
# Copyright 2026 Godha / Innvt contributors.
"""Verify Android 16 KB ELF page alignment (PT_LOAD p_align >= 16384) on standalone .so files or .apk/.aab archives."""

from __future__ import annotations

import pathlib
import struct
import sys
import zipfile

PAGE_SIZE_16KB = 0x4000


def inspect_elf64_bytes(data: bytes, label: str) -> tuple[bool, str]:
    if len(data) < 64 or data[:4] != b"\x7fELF":
        return False, f"{label}: not an ELF binary"
    ei_class = data[4]
    if ei_class != 2:
        # 32-bit ELF (armeabi-v7a / x86) does not require 64-bit 16KB PT_LOAD alignment
        return True, f"{label}: ELF32 (skipped 64-bit 16KB check)"
    e_phoff = struct.unpack_from("<Q", data, 32)[0]
    e_phentsize = struct.unpack_from("<H", data, 54)[0]
    e_phnum = struct.unpack_from("<H", data, 56)[0]
    aligns: list[int] = []
    for i in range(e_phnum):
        off = e_phoff + i * e_phentsize
        if off + 56 > len(data):
            return False, f"{label}: truncated program header #{i}"
        p_type = struct.unpack_from("<I", data, off)[0]
        p_align = struct.unpack_from("<Q", data, off + 48)[0]
        if p_type == 1:  # PT_LOAD
            aligns.append(p_align)
    if not aligns:
        return False, f"{label}: zero PT_LOAD segments"
    ok = all(a >= PAGE_SIZE_16KB for a in aligns)
    return ok, f"{label}: PT_LOAD={[hex(a) for a in aligns]} 16KB_OK={ok}"


def main(argv: list[str]) -> int:
    if not argv:
        print("Usage: check-android-16kb.py <file.so|app.apk|app.aab> [...]", file=sys.stderr)
        return 2

    failures = 0
    checked = 0
    for arg in argv:
        p = pathlib.Path(arg)
        if not p.is_file():
            print(f"ERROR: Missing file: {p}", file=sys.stderr)
            failures += 1
            continue
        if p.suffix.lower() == ".so":
            ok, msg = inspect_elf64_bytes(p.read_bytes(), str(p))
            print(msg)
            checked += 1
            if not ok:
                failures += 1
        elif p.suffix.lower() in {".apk", ".aab"}:
            with zipfile.ZipFile(p, "r") as zf:
                so_entries = [
                    info for info in zf.infolist()
                    if info.filename.endswith(".so") and ("arm64-v8a/" in info.filename or "x86_64/" in info.filename)
                ]
                if not so_entries:
                    print(f"ERROR: No 64-bit .so entries found in {p}", file=sys.stderr)
                    failures += 1
                    continue
                for info in sorted(so_entries, key=lambda x: x.filename):
                    ok, msg = inspect_elf64_bytes(zf.read(info.filename), f"{p.name}!{info.filename}")
                    print(msg)
                    checked += 1
                    if not ok:
                        failures += 1
        else:
            print(f"ERROR: Unsupported input type: {p}", file=sys.stderr)
            failures += 1

    print(f"ANDROID_16KB_CHECK: checked={checked} failures={failures}")
    return 0 if failures == 0 and checked > 0 else 1


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
