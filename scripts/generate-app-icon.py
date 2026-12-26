#!/usr/bin/env python3
"""Gera pcsxtizen.png (ícone do launcher TV) — identidade PCSX TV."""
from __future__ import annotations

from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
RES = ROOT / "tizen" / "shared" / "res"
OUT = RES / "pcsxtizen.png"
SOURCE = RES / "retrotizen-icon-source.png"
SOURCE_ALT = RES / "retrotizen-manifest-source.jpg"

# Paleta oficial
NIGHT_BLACK = (0x0B, 0x10, 0x1A, 255)
CYAN = (0x38, 0xBD, 0xF8, 255)
ICE = (0xF1, 0xF5, 0xF9, 255)
LINE = (0x28, 0x35, 0x48, 255)


def resolve_source() -> Path | None:
    if SOURCE.is_file():
        return SOURCE
    if SOURCE_ALT.is_file():
        return SOURCE_ALT
    return None


def from_brand_asset() -> Image.Image | None:
    path = resolve_source()
    if path is None:
        return None
    src = Image.open(path).convert("RGBA")
    return src.resize((512, 512), Image.Resampling.LANCZOS)


def procedural(size: int = 512) -> Image.Image:
    img = Image.new("RGBA", (size, size), NIGHT_BLACK)
    draw = ImageDraw.Draw(img)
    draw.rounded_rectangle((16, 16, size - 16, size - 16), radius=80, outline=LINE, width=4)
    draw.rounded_rectangle((24, 24, size - 24, size - 24), radius=72, outline=CYAN, width=3)

    pad = size // 6
    tv_l, tv_t = pad, pad + 20
    tv_r, tv_b = size - pad, size - pad - 40
    draw.rounded_rectangle((tv_l, tv_t, tv_r, tv_b), radius=28, outline=CYAN, width=8)

    stand_w = max(48, size // 7)
    sx0 = size // 2 - stand_w // 2
    draw.rectangle((sx0, tv_b, sx0 + stand_w, tv_b + 28), fill=CYAN)

    inset = 52
    ix0, iy0 = tv_l + inset, tv_t + inset
    ix1, iy1 = tv_r - inset, tv_b - inset - 16
    draw.rounded_rectangle((ix0, iy0, ix1, iy1), radius=12, outline=CYAN, width=5)

    cy = (iy0 + iy1) // 2
    dpad = 14
    draw.rectangle((ix0 + 28 - dpad, cy - dpad, ix0 + 28 + dpad, cy + dpad), fill=CYAN)
    draw.rectangle((ix0 + 28 - 4, cy - 22, ix0 + 28 + 4, cy + 22), fill=CYAN)

    for ox, oy in ((28, -20), (52, 8), (76, -8), (100, 12)):
        bx, by = ix0 + ox, cy + oy
        draw.ellipse((bx - 9, by - 9, bx + 9, by + 9), outline=CYAN, width=4)

    font = None
    for path in (
        "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",
        "/usr/share/fonts/TTF/DejaVuSans-Bold.ttf",
        "/usr/share/fonts/liberation/LiberationSans-Bold.ttf",
    ):
        p = Path(path)
        if p.is_file():
            font = ImageFont.truetype(str(p), 34)
            break
    if font:
        label = "PCSX TV"
        tw = draw.textbbox((0, 0), label, font=font)[2]
        draw.text(((size - tw) // 2, tv_b + 36), label, fill=ICE, font=font)

    return img


def main() -> None:
    img = from_brand_asset() or procedural(512)
    RES.mkdir(parents=True, exist_ok=True)
    img.save(OUT, optimize=True)
    small = img.resize((117, 117), Image.Resampling.LANCZOS)
    small.save(RES / "pcsxtizen-117.png", optimize=True)
    print(f"wrote {OUT} ({img.width}x{img.height})")
    print(f"wrote {RES / 'pcsxtizen-117.png'}")


if __name__ == "__main__":
    main()