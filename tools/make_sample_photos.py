"""Generates a folder of synthetic test photos with EXIF capture times and GPS.

Useful for trying the app without touching real photos, and used by CI to smoke-test the UI.

    python tools/make_sample_photos.py <output-folder>

Creates bursts (near-identical frames, some blurred), repeated compositions minutes apart,
two locations, and a few one-off shots.
"""
from __future__ import annotations

import random
import sys
from datetime import datetime, timedelta
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

W, H = 1600, 1067


def scene(seed: int, shift: int = 0, blur: float = 0.0, exposure: float = 1.0) -> Image.Image:
    rnd = random.Random(seed)
    sky = (rnd.randint(60, 140), rnd.randint(120, 190), rnd.randint(190, 250))
    ground = (rnd.randint(40, 110), rnd.randint(90, 150), rnd.randint(30, 80))
    img = Image.new("RGB", (W, H), sky)
    d = ImageDraw.Draw(img)
    horizon = rnd.randint(H // 2, int(H * 0.7))
    pts = [(0, horizon)]
    for x in range(0, W + 100, 100):
        pts.append((x + shift, horizon - rnd.randint(0, 220)))
    pts += [(W, H), (0, H)]
    d.polygon(pts, fill=ground)
    for _ in range(6):
        x, y, r = rnd.randint(0, W) + shift, rnd.randint(0, horizon), rnd.randint(30, 120)
        d.ellipse((x - r, y - r, x + r, y + r), fill=(250, 250, 245))
    # Texture so sharpness differences are measurable.
    for _ in range(1500):
        x, y = rnd.randint(0, W) + shift, rnd.randint(horizon, H)
        d.line((x, y, x + 3, y - 8), fill=(ground[0] + 30, ground[1] + 40, ground[2]), width=2)
    subject = rnd.randint(200, W - 400) + shift
    d.rectangle((subject, horizon - 260, subject + 140, horizon + 40), fill=(rnd.randint(150, 230), 60, 50))
    if blur:
        img = img.filter(ImageFilter.GaussianBlur(blur))
    if exposure != 1.0:
        img = img.point(lambda v: max(0, min(255, int(v * exposure))))
    return img


def save(img: Image.Image, path: Path, when: datetime, gps: tuple[float, float] | None):
    exif = img.getexif()
    exif[0x010F] = "Sample"
    exif[0x0110] = "Synthetic Camera"
    ifd = exif.get_ifd(0x8769)
    ifd[0x9003] = when.strftime("%Y:%m:%d %H:%M:%S")
    ifd[0x9291] = f"{when.microsecond // 10000:02d}"
    ifd[0x829D] = 2.8          # f/2.8
    ifd[0x829A] = 1 / 250      # 1/250s
    ifd[0x8827] = 200           # ISO
    ifd[0x920A] = 35.0         # 35mm
    if gps:
        lat, lon = gps
        g = exif.get_ifd(0x8825)

        def dms(v: float):
            v = abs(v)
            deg = int(v)
            minutes = int((v - deg) * 60)
            sec = (v - deg - minutes / 60) * 3600
            return (float(deg), float(minutes), round(sec, 4))

        g[1] = "N" if lat >= 0 else "S"
        g[2] = dms(lat)
        g[3] = "E" if lon >= 0 else "W"
        g[4] = dms(lon)
    img.save(path, "JPEG", quality=88, exif=exif)


def main(out: Path) -> None:
    out.mkdir(parents=True, exist_ok=True)
    t = datetime(2026, 7, 12, 10, 15, 0)
    beach = (55.9990, -3.0400)
    castle = (55.9486, -3.1999)
    n = 0

    def shot(img, when, where):
        nonlocal n
        n += 1
        save(img, out / f"DSC_{n:04d}.jpg", when, where)

    # Burst of 6 at the beach: one sharp, others motion-blurred / slightly shifted.
    for i in range(6):
        shot(scene(1, shift=i * 4, blur=0 if i == 3 else 2.5 + i % 3), t + timedelta(milliseconds=300 * i), beach)
    # Same composition re-shot a few minutes later, one under-exposed.
    t += timedelta(minutes=4)
    for i in range(3):
        shot(scene(2, shift=i * 6, exposure=0.45 if i == 0 else 1.0), t + timedelta(seconds=8 * i), beach)
    # One-offs.
    t += timedelta(minutes=10)
    for i in range(3):
        shot(scene(10 + i), t + timedelta(minutes=2 * i), beach)
    # Afternoon at another place: a burst of 4.
    t = datetime(2026, 7, 12, 15, 40, 0)
    for i in range(4):
        shot(scene(5, shift=i * 3, blur=[1.5, 0, 3.0, 0.8][i]), t + timedelta(milliseconds=250 * i), castle)
    # A pair with no GPS.
    t += timedelta(minutes=30)
    for i in range(2):
        shot(scene(7, shift=i * 5, blur=1.2 * i), t + timedelta(seconds=3 * i), None)
    print(f"Wrote {n} photos to {out}")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        print(__doc__)
        sys.exit(2)
    main(Path(sys.argv[1]))
