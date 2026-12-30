#!/usr/bin/env python3
"""
Generate macOS Godha.icns with all 11 official Apple Retina PNG-backed layers
(16px through 1024px) directly inside Standard Sandbox.

- If Human's canonical master PNG exists at <workspace-root>/Logo/Godha.png,
  composites it cleanly onto an Apple HIG macOS squircle with Kinetic Championship Volt framing.
- Until Human delivers Logo/Godha.png (P0.02), deterministically renders the swappable
  Godha Logo Slot (Concentric ISSF 10.9 Precision Target + Rising Arena Crest "A" on Stadium
  Carbon #0B0E11 with Kinetic Championship Volt #C4F135, Reticle Slate #94A3B8, and Target Reticle
  Crimson #FF5C39) so packaging works immediately and upgrades atomically when the final logo drops in.
"""

from __future__ import annotations

import io
import math
import pathlib
import struct
import sys
from PIL import Image, ImageDraw, ImageFilter


def build_logo_slot_fallback(size: int = 1024) -> Image.Image:
    """Render the Godha Kinetic Volt Precision Crest Logo Slot onto a HIG macOS squircle."""
    canvas = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    pad = int(round(size * 0.09765625))  # 100px at 1024
    tile_size = size - pad * 2
    radius = int(round(tile_size * 0.225))

    # 1. Soft macOS contact elevation shadow.
    shadow_mask = Image.new("L", (size, size), 0)
    shadow_offset = int(round(size * 0.014))
    ImageDraw.Draw(shadow_mask).rounded_rectangle(
        (pad, pad + shadow_offset, size - pad, size - pad + shadow_offset),
        radius=radius,
        fill=84,
    )
    shadow_blur = shadow_mask.filter(ImageFilter.GaussianBlur(radius=size * 0.022))
    shadow_layer = Image.new("RGBA", (size, size), (5, 7, 10, 255))
    shadow_layer.putalpha(shadow_blur)
    canvas.alpha_composite(shadow_layer)

    # 2. Stadium Carbon obsidian squircle gradient (#181F26 -> #0B0E11).
    grad = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    grad_px = grad.load()
    for y in range(size):
        ty = max(0.0, min(1.0, (y - pad) / max(1, tile_size)))
        r = int(round(24 - 13 * ty))
        g = int(round(31 - 17 * ty))
        b = int(round(38 - 21 * ty))
        for x in range(size):
            grad_px[x, y] = (r, g, b, 255)

    hi_mask = Image.new("L", (size * 2, size * 2), 0)
    ImageDraw.Draw(hi_mask).rounded_rectangle(
        (pad * 2, pad * 2, (size - pad) * 2, (size - pad) * 2),
        radius=radius * 2,
        fill=255,
    )
    grad.putalpha(hi_mask.resize((size, size), Image.Resampling.LANCZOS))
    canvas.alpha_composite(grad)

    # 3. Subtle radial Kinetic Volt & Reticle Crimson stadium ambient aura inside squircle.
    aura = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    ad = ImageDraw.Draw(aura)
    ad.ellipse((pad + 30, pad + 30, pad + int(tile_size * 0.72), pad + int(tile_size * 0.72)), fill=(196, 241, 53, 40))
    ad.ellipse((size - pad - int(tile_size * 0.56), size - pad - int(tile_size * 0.56), size - pad - 20, size - pad - 20), fill=(255, 92, 57, 34))
    aura = aura.filter(ImageFilter.GaussianBlur(radius=size * 0.075))
    aura_alpha = aura.getchannel("A")
    sq_mask = hi_mask.resize((size, size), Image.Resampling.LANCZOS)
    masked_alpha = Image.composite(aura_alpha, Image.new("L", (size, size), 0), sq_mask)
    aura.putalpha(masked_alpha)
    canvas.alpha_composite(aura)

    # 4. Crisp 2x supersampled Kinetic Championship Volt precision crest & concentric reticle geometry.
    hi = Image.new("RGBA", (size * 2, size * 2), (0, 0, 0, 0))
    d = ImageDraw.Draw(hi)
    s = 2

    # Outer Kinetic Volt specular rim
    d.rounded_rectangle(
        (pad * s, pad * s, (size - pad) * s, (size - pad) * s),
        radius=radius * s,
        outline=(196, 241, 53, 125),
        width=10 * s,
    )

    # Top stadium telemetry hairline (Kinetic Volt -> Reticle Slate -> Target Crimson)
    hair_y = int(round((pad + tile_size * 0.115) * s))
    cx = size  # center in 2x coordinates
    left_x = int(round((pad + tile_size * 0.16) * s))
    right_x = int(round((size - pad - tile_size * 0.16) * s))
    span = right_x - left_x
    gap = int(round(14 * s))
    w_volt = int(round(span * 0.42))
    w_slate = int(round(span * 0.36))
    d.line((left_x, hair_y, left_x + w_volt, hair_y), fill=(196, 241, 53, 245), width=12 * s)
    d.line((left_x + w_volt + gap, hair_y, left_x + w_volt + gap + w_slate, hair_y), fill=(148, 163, 184, 180), width=12 * s)
    d.line((left_x + w_volt + w_slate + 2 * gap, hair_y, right_x, hair_y), fill=(255, 92, 57, 245), width=12 * s)

    # Concentric ISSF 10.9 Precision Target Rings
    cy = int(round((size * 0.535) * s))
    r_outer = int(round(tile_size * 0.315 * s))
    r_mid = int(round(tile_size * 0.220 * s))
    r_inner = int(round(tile_size * 0.125 * s))

    d.ellipse((cx - r_outer, cy - r_outer, cx + r_outer, cy + r_outer), outline=(148, 163, 184, 115), width=10 * s)
    d.ellipse((cx - r_mid, cy - r_mid, cx + r_mid, cy + r_mid), outline=(196, 241, 53, 215), width=14 * s)
    d.ellipse((cx - r_inner, cy - r_inner, cx + r_inner, cy + r_inner), outline=(255, 92, 57, 225), width=10 * s)

    # Cardinal precision ticks on outer ring
    for ang_deg in (0, 90, 180, 270):
        ang = math.radians(ang_deg)
        x1 = cx + math.cos(ang) * (r_outer * 0.86)
        y1 = cy + math.sin(ang) * (r_outer * 0.86)
        x2 = cx + math.cos(ang) * (r_outer * 1.08)
        y2 = cy + math.sin(ang) * (r_outer * 1.08)
        d.line((x1, y1, x2, y2), fill=(148, 163, 184, 185), width=10 * s)

    # Rising Arena Chevron "A" (Godha Stage Apex)
    apex = (cx, cy - int(round(tile_size * 0.245 * s)))
    base_l = (cx - int(round(tile_size * 0.190 * s)), cy + int(round(tile_size * 0.175 * s)))
    base_r = (cx + int(round(tile_size * 0.190 * s)), cy + int(round(tile_size * 0.175 * s)))
    d.line((base_l, apex, base_r), fill=(196, 241, 53, 255), width=32 * s, joint="curve")

    # Crossbar & Crimson 10.9 X Inner-Ten Bullseye
    bar_y = cy + int(round(tile_size * 0.055 * s))
    bar_half = int(round(tile_size * 0.095 * s))
    d.line((cx - bar_half, bar_y, cx + bar_half, bar_y), fill=(196, 241, 53, 235), width=18 * s)

    r_bull = int(round(tile_size * 0.058 * s))
    r_core = int(round(tile_size * 0.025 * s))
    d.ellipse((cx - r_bull, cy - r_bull, cx + r_bull, cy + r_bull), fill=(255, 92, 57, 255))
    d.ellipse((cx - r_core, cy - r_core, cx + r_core, cy + r_core), fill=(196, 241, 53, 255))

    canvas.alpha_composite(hi.resize((size, size), Image.Resampling.LANCZOS))
    return canvas


def build_from_canonical_png(logo_png_path: pathlib.Path, size: int = 1024) -> Image.Image:
    """Composite Human-delivered canonical Logo/Godha.png onto a HIG macOS squircle."""
    canvas = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    pad = int(round(size * 0.09765625))
    tile_size = size - pad * 2
    radius = int(round(tile_size * 0.225))

    shadow_mask = Image.new("L", (size, size), 0)
    shadow_offset = int(round(size * 0.014))
    ImageDraw.Draw(shadow_mask).rounded_rectangle(
        (pad, pad + shadow_offset, size - pad, size - pad + shadow_offset),
        radius=radius,
        fill=76,
    )
    shadow_layer = Image.new("RGBA", (size, size), (11, 14, 17, 255))
    shadow_layer.putalpha(shadow_mask.filter(ImageFilter.GaussianBlur(radius=size * 0.022)))
    canvas.alpha_composite(shadow_layer)

    tile = Image.new("RGBA", (size, size), (11, 14, 17, 255))
    hi_mask = Image.new("L", (size * 2, size * 2), 0)
    ImageDraw.Draw(hi_mask).rounded_rectangle(
        (pad * 2, pad * 2, (size - pad) * 2, (size - pad) * 2),
        radius=radius * 2,
        fill=255,
    )
    tile.putalpha(hi_mask.resize((size, size), Image.Resampling.LANCZOS))
    canvas.alpha_composite(tile)

    logo = Image.open(logo_png_path).convert("RGBA")
    target_px = int(round(tile_size * 0.90))
    logo_resized = logo.resize((target_px, target_px), Image.Resampling.LANCZOS)
    offset = (size - target_px) // 2
    canvas.alpha_composite(logo_resized, (offset, offset))
    return canvas


def png_bytes(img: Image.Image) -> bytes:
    buf = io.BytesIO()
    img.save(buf, format="PNG", optimize=True)
    return buf.getvalue()


def main() -> int:
    if len(sys.argv) < 2 or len(sys.argv) > 3:
        print(f"Usage: {sys.argv[0]} <output.icns> [optional-preview-1024.png]", file=sys.stderr)
        return 2

    out_icns = pathlib.Path(sys.argv[1]).resolve()
    out_icns.parent.mkdir(parents=True, exist_ok=True)

    script_dir = pathlib.Path(__file__).resolve().parent
    repo_root = script_dir.parent.parent.parent
    canonical_logo_png = repo_root / "Logo" / "Godha.png"

    if canonical_logo_png.is_file():
        master = build_from_canonical_png(canonical_logo_png, size=1024)
        source_label = canonical_logo_png.name
    else:
        master = build_logo_slot_fallback(size=1024)
        source_label = "Godha Logo Slot (Kinetic Championship Volt fallback pending Logo/Godha.png)"

    if len(sys.argv) == 3:
        preview_path = pathlib.Path(sys.argv[2]).resolve()
        preview_path.parent.mkdir(parents=True, exist_ok=True)
        master.save(preview_path, format="PNG", optimize=True)

    icns_entries = [
        (b"icp4", 16),
        (b"icp5", 32),
        (b"ic11", 32),
        (b"icp6", 64),
        (b"ic12", 64),
        (b"ic07", 128),
        (b"ic08", 256),
        (b"ic13", 256),
        (b"ic09", 512),
        (b"ic14", 512),
        (b"ic10", 1024),
    ]

    png_cache: dict[int, bytes] = {}
    body = bytearray()
    for tag, px in icns_entries:
        if px not in png_cache:
            layer = master if px == 1024 else master.resize((px, px), Image.Resampling.LANCZOS)
            png_cache[px] = png_bytes(layer)
        payload = png_cache[px]
        body.extend(tag)
        body.extend(struct.pack(">I", len(payload) + 8))
        body.extend(payload)

    icns_bytes = b"icns" + struct.pack(">I", len(body) + 8) + bytes(body)
    out_icns.write_bytes(icns_bytes)

    print(
        f"Generated {out_icns} from {source_label} "
        f"({len(icns_bytes)} bytes, {len(icns_entries)} Retina ICNS layers)"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
