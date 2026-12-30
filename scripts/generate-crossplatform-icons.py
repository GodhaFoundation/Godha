#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
# Copyright 2026 Godha / Innvt contributors.
"""Generate Windows MSIX Assets (*.png) and Linux Snap GUI icon/desktop assets from Logo/Godha.png or the canonical Godha Logo Slot."""

from __future__ import annotations

import importlib.util
import pathlib
import sys
from PIL import Image


def load_master_1024(script_dir: pathlib.Path, repo_root: pathlib.Path) -> tuple[Image.Image, str]:
    icns_mod_path = script_dir / "generate-macos-icns.py"
    spec = importlib.util.spec_from_file_location("godha_icns", icns_mod_path)
    assert spec is not None and spec.loader is not None
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)

    human_png = repo_root / "Logo" / "Godha.png"
    if human_png.is_file():
        img = Image.open(human_png).convert("RGBA").resize((1024, 1024), Image.Resampling.LANCZOS)
        return img, str(human_png)
    return mod.build_logo_slot_fallback(1024), "Godha Logo Slot (Kinetic Championship Volt fallback pending Logo/Godha.png)"


def main(argv: list[str]) -> int:
    if len(argv) < 2 or argv[0] not in {"--windows", "--linux"}:
        print("Usage: generate-crossplatform-icons.py <--windows <assets-dir> | --linux <gui-dir>>", file=sys.stderr)
        return 2

    mode = argv[0]
    out_dir = pathlib.Path(argv[1]).resolve()
    out_dir.mkdir(parents=True, exist_ok=True)
    script_dir = pathlib.Path(__file__).resolve().parent
    repo_root = script_dir.parents[2]
    master, source = load_master_1024(script_dir, repo_root)

    if mode == "--windows":
        targets = {
            "StoreLogo.png": 50,
            "Square44x44Logo.png": 44,
            "Square150x150Logo.png": 150,
            "Square310x310Logo.png": 310,
        }
        for name, px in targets.items():
            master.resize((px, px), Image.Resampling.LANCZOS).save(out_dir / name, format="PNG")
        print(f"Generated {len(targets)} Windows MSIX PNG assets in {out_dir} from {source}")
        return 0

    master.resize((256, 256), Image.Resampling.LANCZOS).save(out_dir / "godha.png", format="PNG")
    desktop_file = out_dir / "godha.desktop"
    desktop_file.write_text(
        "[Desktop Entry]\n"
        "Type=Application\n"
        "Name=Godha\n"
        "GenericName=Sports Training Centre & Championship OS\n"
        "Comment=Achieve beyond your imagination — local-first sports training centre & Escores championship OS.\n"
        "Exec=godha\n"
        "Icon=${SNAP}/meta/gui/godha.png\n"
        "Terminal=false\n"
        "Categories=Sports;Education;Utility;\n"
        "StartupWMClass=Godha\n",
        encoding="utf-8",
    )
    print(f"Generated Linux Snap GUI assets (godha.png + godha.desktop) in {out_dir} from {source}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
