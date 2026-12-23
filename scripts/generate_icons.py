"""Generate crisp 16x16, 48x48, and 128x128 PNG icons using pure Python stdlib."""

from __future__ import annotations

import math
import os
import struct
import zlib


def _chunk(chunk_type: bytes, data: bytes) -> bytes:
    return (
        struct.pack(">I", len(data))
        + chunk_type
        + data
        + struct.pack(">I", zlib.crc32(chunk_type + data) & 0xFFFFFFFF)
    )


def write_png(path: str, size: int, pixels: list[tuple[int, int, int, int]]) -> None:
    raw = bytearray()
    for y in range(size):
        raw.append(0)  # filter type None
        row_start = y * size
        for x in range(size):
            r, g, b, a = pixels[row_start + x]
            raw.extend((r, g, b, a))

    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    idat = zlib.compress(bytes(raw), level=9)
    png = b"\x89PNG\r\n\x1a\n" + _chunk(b"IHDR", ihdr) + _chunk(b"IDAT", idat) + _chunk(b"IEND", b"")
    with open(path, "wb") as fh:
        fh.write(png)


def _rounded_rect_sdf(px: float, py: float, half: float, radius: float) -> float:
    qx = abs(px) - (half - radius)
    qy = abs(py) - (half - radius)
    return math.hypot(max(qx, 0.0), max(qy, 0.0)) + min(max(qx, qy), 0.0) - radius


def _segment_dist(px: float, py: float, ax: float, ay: float, bx: float, by: float) -> float:
    abx, aby = bx - ax, by - ay
    apx, apy = px - ax, py - ay
    ab2 = abx * abx + aby * aby
    t = max(0.0, min(1.0, (apx * abx + apy * aby) / ab2)) if ab2 > 0 else 0.0
    return math.hypot(px - (ax + t * abx), py - (ay + t * aby))


def _clamp01(v: float) -> float:
    return max(0.0, min(1.0, v))


def render_icon(size: int) -> list[tuple[int, int, int, int]]:
    pixels: list[tuple[int, int, int, int]] = []
    half = size * 0.5
    radius = size * 0.24
    margin = size * 0.04
    aa = max(0.65, size / 64.0)

    # Arrow geometry in normalized [-0.5, 0.5] coordinates
    stroke = size * 0.088
    shaft_top = -0.25 * size
    shaft_bot = 0.09 * size
    head_y = 0.12 * size
    wing_x = 0.19 * size
    wing_y = -0.04 * size
    bar_y = 0.26 * size
    bar_x = 0.23 * size

    for y in range(size):
        for x in range(size):
            px = (x + 0.5) - half
            py = (y + 0.5) - half

            bg_sdf = _rounded_rect_sdf(px, py, half - margin, radius)
            bg_alpha = _clamp01(0.5 - bg_sdf / aa)
            if bg_alpha <= 0.0:
                pixels.append((0, 0, 0, 0))
                continue

            # Vibrant blue-indigo to cyan gradient background
            t = _clamp01(((x + y) / max(1, 2 * (size - 1))))
            br = int(14 + (99 - 14) * (1.0 - t) * 0.35 + (6 - 14) * t)
            bg = int(116 + (102 - 116) * t + 60 * (1.0 - t))
            bb = int(233 + (212 - 233) * t)
            # Tune to crisp modern #0EA5E9 -> #4F46E5
            br = int(79 * (1.0 - t) + 14 * t)
            bg = int(70 * (1.0 - t) + 165 * t)
            bb = int(229 * (1.0 - t) + 233 * t)

            # White download arrow + base bar
            d_shaft = _segment_dist(px, py, 0.0, shaft_top, 0.0, shaft_bot)
            d_left = _segment_dist(px, py, -wing_x, wing_y, 0.0, head_y)
            d_right = _segment_dist(px, py, wing_x, wing_y, 0.0, head_y)
            d_bar = _segment_dist(px, py, -bar_x, bar_y, bar_x, bar_y)
            d_fg = min(d_shaft, d_left, d_right, d_bar) - stroke * 0.55
            fg_alpha = _clamp01(0.5 - d_fg / aa)

            r = int(br * (1.0 - fg_alpha) + 255 * fg_alpha)
            g = int(bg * (1.0 - fg_alpha) + 255 * fg_alpha)
            b = int(bb * (1.0 - fg_alpha) + 255 * fg_alpha)
            a = int(round(bg_alpha * 255))
            pixels.append((r, g, b, a))

    return pixels


def main() -> None:
    out_dir = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "extension", "icons")
    os.makedirs(out_dir, exist_ok=True)
    for s in (16, 48, 128):
        write_png(os.path.join(out_dir, f"icon-{s}.png"), s, render_icon(s))
        print(f"Generated icon-{s}.png")


if __name__ == "__main__":
    main()
