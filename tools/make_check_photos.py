"""Generates photos with known colours and sizes, used by CI to check colour matching and 100% zoom.

    python -m pip install pillow numpy pillow-heif tifffile imagecodecs
    python tools/make_check_photos.py <output-folder>

colour/  The same three colour patches (see PATCHES, in sRGB) stored in different colour spaces.
         Shown correctly, they all look identical.
formats/ The same patches in every file type the app opens. "developed" is a RAW file without a built-in JPEG,
         so its colours are only roughly right.
zoom/    Two 24-megapixel frames of one scene, the second slightly soft, and one on its side.
"""
from __future__ import annotations

import io
import struct
import sys
from pathlib import Path

import numpy as np
import pillow_heif
import tifffile
from PIL import Image, ImageDraw, ImageFilter

PATCHES = [(200, 60, 50), (60, 180, 70), (40, 80, 200)]

# RGB to XYZ (D50), as stored in ICC profiles.
SRGB = np.array([[.43607, .38515, .14307], [.22249, .71687, .06061], [.01392, .09708, .71410]])
ADOBE = np.array([[.60974, .20528, .14919], [.31111, .62567, .06322], [.01947, .06087, .74457]])
P3 = np.array([[.51512, .29198, .15710], [.24120, .69225, .06657], [-.00105, .04189, .78407]])


def srgb_to_linear(v):
    return np.where(v <= .04045, v / 12.92, ((v + .055) / 1.055) ** 2.4)


def linear_to_srgb(v):
    return np.where(v <= .0031308, v * 12.92, 1.055 * np.maximum(v, 0) ** (1 / 2.4) - .055)


def icc(name: str, matrix: np.ndarray, curve: bytes) -> bytes:
    """A minimal ICC v2 display profile."""
    def xyz(v):
        return b"XYZ \0\0\0\0" + b"".join(struct.pack(">i", round(x * 65536)) for x in v)

    text = name.encode() + b"\0"
    desc = b"desc\0\0\0\0" + struct.pack(">I", len(text)) + text + bytes(78)
    tags = [(b"desc", desc), (b"cprt", b"text\0\0\0\0Test profile\0"), (b"wtpt", xyz((.9642, 1, .8249)))]
    tags += [(sig, xyz(matrix[:, i])) for i, sig in enumerate((b"rXYZ", b"gXYZ", b"bXYZ"))]
    tags += [(sig, curve) for sig in (b"rTRC", b"gTRC", b"bTRC")]
    table, data, offset = struct.pack(">I", len(tags)), b"", 128 + 4 + 12 * len(tags)
    for sig, value in tags:
        table += sig + struct.pack(">II", offset + len(data), len(value))
        data += value + bytes(-len(value) % 4)
    header = struct.pack(">I4sI4s4s4s6H4s", offset + len(data), b"\0\0\0\0", 0x02100000, b"mntr", b"RGB ", b"XYZ ",
                         2026, 1, 1, 0, 0, 0, b"acsp")
    header = header.ljust(68, b"\0") + b"".join(struct.pack(">i", round(x * 65536)) for x in (.9642, 1, .8249))
    return header.ljust(128, b"\0") + table + data


def patches(matrix: np.ndarray, encode) -> Image.Image:
    img = Image.new("RGB", (900, 300))
    d = ImageDraw.Draw(img)
    for i, patch in enumerate(PATCHES):
        linear = np.linalg.inv(matrix) @ SRGB @ srgb_to_linear(np.array(patch) / 255)
        value = np.rint(np.clip(encode(np.clip(linear, 0, 1)), 0, 1) * 255).astype(int)
        d.rectangle((i * 300, 0, i * 300 + 299, 299), fill=tuple(int(v) for v in value))
    return img


def colour(out: Path) -> None:
    out.mkdir(parents=True, exist_ok=True)
    gamma = b"curv\0\0\0\0" + struct.pack(">IH", 1, round(563 / 256 * 256))
    table = np.rint(srgb_to_linear(np.linspace(0, 1, 1024)) * 65535).astype(int)
    srgb_curve = b"curv\0\0\0\0" + struct.pack(">I1024H", 1024, *table)
    options = {"quality": 97, "subsampling": 0}

    patches(SRGB, linear_to_srgb).save(out / "srgb-no-profile.jpg", **options)
    adobe = patches(ADOBE, lambda v: v ** (256 / 563))
    adobe.save(out / "adobe-rgb-profile.jpg", icc_profile=icc("Adobe RGB test", ADOBE, gamma), **options)
    exif = Image.Exif()
    exif[0x010F] = "Sample"
    exif.get_ifd(0x8769)[0xA001] = 0xFFFF                             # colour space: uncalibrated
    exif.get_ifd(0x8769)[0xA005] = {1: "R03", 2: b"0100"}            # interoperability index: Adobe RGB
    adobe.save(out / "adobe-rgb-exif-only.jpg", exif=exif, **options)
    patches(P3, linear_to_srgb).save(out / "display-p3-profile.jpg", icc_profile=icc("Display P3 test", P3, srgb_curve), **options)
    patches(SRGB, linear_to_srgb).save(out / "damaged-profile.jpg", icc_profile=b"not a profile" * 20, **options)


def sensor(img: Image.Image) -> np.ndarray:
    """What a camera's sensor records: linear light, one colour per pixel (RGGB)."""
    rgb = srgb_to_linear(np.asarray(img) / 255)
    cfa = np.empty(rgb.shape[:2])
    cfa[0::2, 0::2], cfa[0::2, 1::2] = rgb[0::2, 0::2, 0], rgb[0::2, 1::2, 1]
    cfa[1::2, 0::2], cfa[1::2, 1::2] = rgb[1::2, 0::2, 1], rgb[1::2, 1::2, 2]
    return cfa


def dng(path: Path, img: Image.Image, preview: bool, orientation: int = 1) -> None:
    """A minimal camera RAW file: one colour per pixel (RGGB), optionally with a full-size JPEG as cameras write."""
    cfa = sensor(img)
    xyz_to_srgb = [32405, -15371, -4985, -9693, 18760, 416, 556, -2040, 10572]
    tags = [
        (0x0112, "H", 1, orientation, True), (0x010F, "s", 0, "Sample", True), (0x0110, "s", 0, "Sample RAW", True),
        (0x828D, "H", 2, (2, 2), True), (0x828E, "B", 4, bytes((0, 1, 1, 2)), True),                     # RGGB
        (0xC612, "B", 4, bytes((1, 4, 0, 0)), True), (0xC614, "s", 0, "Sample RAW", True),               # DNG version, model
        (0xC61D, "I", 1, 65535, True), (0xC65A, "H", 1, 21, True),                                       # white level, D65
        (0xC621, "2i", 9, tuple(n for v in xyz_to_srgb for n in (v, 10000)), True),
        (0xC628, "2I", 3, (1, 1, 1, 1, 1, 1), True),                                                     # neutral white
    ]
    with tifffile.TiffWriter(path) as tif:
        tif.write(np.rint(cfa * 65535).astype(np.uint16), photometric="cfa", subfiletype=0, extratags=tags, metadata=None, software="")
        if preview:
            jpeg = io.BytesIO()
            img.save(jpeg, "JPEG", quality=97, subsampling=0)
            tif.write(iter([jpeg.getvalue()]), shape=(img.height, img.width, 3), dtype=np.uint8, photometric="ycbcr", subsampling=(1, 1),
                      compression="jpeg", rowsperstrip=img.height, subfiletype=1, metadata=None, software="")


def lossless_jpeg(cfa: np.ndarray) -> bytes:
    """Canon's RAW compression: a 14-bit lossless JPEG holding each row as pairs of neighbouring pixels."""
    rows, cols = cfa.shape
    before = np.empty_like(cfa)
    before[:, 2:] = cfa[:, :-2]                             # a pixel is predicted from the last one of its colour,
    before[1:, :2], before[0, :2] = cfa[:-1, :2], 1 << 13   # or at the start of a row, from the row above
    bits = []
    for v in (cfa - before).ravel().tolist():
        size = abs(v).bit_length()                          # sent as 4 bits, then the difference in that many bits
        bits.append(f"{size:04b}" + (f"{v if v > 0 else v + (1 << size) - 1:0{size}b}" if size else ""))
    stream = "".join(bits)
    stream += "1" * (-len(stream) % 8)
    data = int(stream, 2).to_bytes(len(stream) // 8, "big").replace(b"\xff", b"\xff\x00")
    huffman = b"\xff\xc4" + struct.pack(">HB", 34, 0) + bytes((0, 0, 0, 15, *[0] * 12, *range(15)))
    frame = b"\xff\xc3" + struct.pack(">HBHHB", 14, 14, rows, cols // 2, 2) + bytes((1, 0x11, 0, 2, 0x11, 0))
    scan = b"\xff\xda" + struct.pack(">HB", 10, 2) + bytes((1, 0, 2, 0, 1, 0, 0))
    return b"\xff\xd8" + huffman + frame + scan + data + b"\xff\xd9"


def cr2(path: Path, img: Image.Image) -> None:
    """A Canon .cr2, laid out as the camera does it: a full-size JPEG, a thumbnail, then the sensor data."""
    out = bytearray(b"II*\0" + bytes(4) + b"CR\x02\0" + bytes(4))

    def put(data: bytes) -> int:
        out.extend(bytes(len(out) % 2))
        out.extend(data)
        return len(out) - len(data)

    def ifd(tags: dict[int, tuple[str, object]], following: int = 0) -> int:
        entries = b""
        for tag, (kind, value) in sorted(tags.items()):
            if kind == "s":
                data, code, count = value + b"\0", 2, len(value) + 1
            else:
                data = struct.pack(f"<{len(value)}{'I' if kind == 'R' else kind}", *value)
                code, count = {"H": (3, len(value)), "I": (4, len(value)), "R": (5, len(value) // 2)}[kind]
            entries += struct.pack("<HHI", tag, code, count) + (data.ljust(4, b"\0") if len(data) <= 4 else struct.pack("<I", put(data)))
        return put(struct.pack("<H", len(tags)) + entries + struct.pack("<I", following))

    def jpeg(picture: Image.Image) -> tuple[int, int]:
        data = io.BytesIO()
        picture.save(data, "JPEG", quality=97, subsampling=0)
        return put(data.getvalue()), len(data.getvalue())

    full, thumb = jpeg(img), jpeg(img.resize((150, 50)))
    raw = lossless_jpeg(np.rint(sensor(img) * 15000).astype(np.int64))
    # Written last to first, because each one points to the next.
    sensor_ifd = ifd({0x0103: ("H", (6,)), 0x0111: ("I", (put(raw),)), 0x0117: ("I", (len(raw),)), 0xC640: ("H", (0, 0, img.width))})
    thumb_ifd = ifd({0x0201: ("I", thumb[:1]), 0x0202: ("I", thumb[1:])}, sensor_ifd)
    exif = ifd({0x829A: ("R", (1, 250)), 0x829D: ("R", (28, 10)), 0x8827: ("H", (200,)), 0x9003: ("s", b"2026:07:12 10:15:00"),
                0x920A: ("R", (35, 1))})
    first = ifd({0x0100: ("H", (img.width,)), 0x0101: ("H", (img.height,)), 0x0102: ("H", (8, 8, 8)), 0x0103: ("H", (6,)),
                 0x010F: ("s", b"Canon"), 0x0110: ("s", b"Canon EOS 5D Mark II"), 0x0111: ("I", full[:1]), 0x0112: ("H", (1,)),
                 0x0117: ("I", full[1:]), 0x8769: ("I", (exif,))}, thumb_ifd)
    struct.pack_into("<I", out, 4, first)
    struct.pack_into("<I", out, 12, sensor_ifd)
    path.write_bytes(out)


def formats(out: Path) -> None:
    out.mkdir(parents=True, exist_ok=True)
    img = patches(SRGB, linear_to_srgb)
    img.save(out / "patches.png")
    img.save(out / "patches.bmp")
    img.save(out / "patches.gif")
    img.save(out / "patches.webp", lossless=True)
    img.save(out / "wrongly-named.jpg", format="PNG")
    tifffile.imwrite(out / "sixteen-bit.tif", np.asarray(img).astype(np.uint16) * 257, photometric="rgb")
    heif = pillow_heif.from_pillow(img)
    heif.save(out / "patches.heic", quality=100, chroma=444)
    dng(out / "built-in-jpeg.dng", img, preview=True)
    dng(out / "built-in-jpeg-sideways.dng", img.transpose(Image.Transpose.ROTATE_90), preview=True, orientation=6)
    dng(out / "developed.dng", img, preview=False)
    cr2(out / "canon.cr2", img)


def zoom(out: Path) -> None:
    out.mkdir(parents=True, exist_ok=True)
    img = Image.new("RGB", (6000, 4000), (70, 110, 80))
    d = ImageDraw.Draw(img)
    d.rectangle((0, 0, 6000, 1500), fill=(150, 180, 210))
    for x in range(0, 6000, 40):
        d.line((x, 0, x, 4000), fill=(230, 230, 230) if x % 400 == 0 else (110, 140, 120), width=3)
    for y in range(0, 4000, 40):
        d.line((0, y, 6000, y), fill=(230, 230, 230) if y % 400 == 0 else (110, 140, 120), width=3)
    d.ellipse((2700, 1700, 3300, 2300), fill=(200, 60, 50))
    for i in range(12):
        d.line((3000, 1720 + i * 48, 3280, 2000), fill=(255, 255, 255), width=1 + i % 3)

    for i, frame in enumerate((img, img.filter(ImageFilter.GaussianBlur(2)))):
        exif = Image.Exif()
        exif.get_ifd(0x8769)[0x9003] = f"2026:07:12 10:15:0{i}"
        frame.save(out / f"IMG_000{i + 1}.jpg", quality=92, exif=exif)
    exif = Image.Exif()
    exif[0x0112] = 6                                                   # camera held on its side
    img.save(out / "sideways.jpg", quality=92, exif=exif)


if __name__ == "__main__":
    if len(sys.argv) != 2:
        print(__doc__)
        sys.exit(2)
    colour(Path(sys.argv[1]) / "colour")
    formats(Path(sys.argv[1]) / "formats")
    zoom(Path(sys.argv[1]) / "zoom")
