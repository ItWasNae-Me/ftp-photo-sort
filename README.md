# FTP Photo Sort

A Windows app from **Fraser Takes Photos** for sorting photos: it groups similar shots so you can pick the best one and remove the rest.

| Light | Dark |
| --- | --- |
| ![Light mode](docs/screenshots/2-groups-light.png) | ![Dark mode, compare view](docs/screenshots/4-compare-dark.png) |

These screenshots are made by CI on Windows using the 18 synthetic test photos from `tools/make_sample_photos.py`. To refresh them, run the **Build** workflow by hand.

## What it does

1. **Open a folder** (subfolders included by default).
2. Photos are grouped into **moments** using:
   - **Capture time** from EXIF (with sub-second precision, so bursts stay in order).
   - **Location** from GPS. Photos more than 100 m apart are never grouped.
   - **How they look**, using a 64-bit perceptual difference hash. Bursts are matched loosely, shots a few minutes apart only if near-identical.
   - Moments are then gathered into **events** (an outing or shoot), split by gaps over 90 minutes or a jump of more than 1 km.
3. Each group gets a **suggested keeper** (the BEST badge), ranked by sharpness (variance of the Laplacian), exposure (clipped highlights and shadows) and resolution. With the optional Python helper it also checks **faces, open eyes and face sharpness**.
4. You mark photos **Keep** or **Reject**, then **Remove marked…** sends them to the **Recycle Bin** (or a `_Rejected` folder). Nothing is ever deleted permanently.
5. **Marks are saved as you go**, so you can close the app and carry on later from the first group you haven't decided. **Undo** takes back marks one action at a time. To get back photos you've already removed, restore them from the Recycle Bin or `_Rejected`.

**Zoom is true 100%**: one photo pixel per screen pixel, from the full-size file. Click a spot to zoom, then drag or use the mouse wheel to move. In Compare, both photos move together.

**Colours are matched** from each photo's own colour space (Adobe RGB, Display P3 and so on) to sRGB. That includes camera JPEGs that only mention Adobe RGB in their EXIF.

RAW + JPEG pairs and sidecars that share a name (`IMG_0001.CR3`, `IMG_0001.JPG`, `IMG_0001.xmp`) are treated as **one photo** and kept or removed together.

### Keyboard

| Key | Action |
| --- | --- |
| ← → | Previous / next photo in the group |
| ↑ ↓, PgUp PgDn | Previous / next group |
| K | Keep |
| X or Del | Reject |
| U | Clear mark |
| Ctrl+Z | Undo the last mark, or group of marks |
| B | Keep the suggested best and reject the rest, then go to the next group |
| Enter | Keep this photo and reject the rest, then go to the next group |
| A | Keep the whole group |
| C | Compare side by side (pinned vs current) |
| P | Pin the current photo for comparing |
| Z or click | Zoom to 100% (drag to move) |
| Ctrl+Del | Remove all marked photos |
| Ctrl+O / F5 / Ctrl+T | Open folder / rescan / switch light and dark |

## Requirements

- Windows 10 (1809+) or Windows 11.
- To build: the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).
- File formats are decoded by Windows itself, so JPEG, PNG, TIFF, BMP and GIF work out of the box. Install these free Microsoft Store extensions for more:
  - **Raw Image Extension** for camera RAW (CR2, CR3, NEF, ARW, RAF, DNG and so on).
  - **HEIF Image Extensions** for HEIC (iPhone photos).
  - **WebP Image Extensions** for WebP.
- Optional, for face and eye checks: Python 3 and `pip install -r python/requirements.txt`, then tick it in **Settings**. OpenCV 4.x is required for the face checks, because 5.x removed the detectors used here.

## Build and run

```powershell
dotnet test tests/FtpPhotoSort.Core.Tests
dotnet run --project src/FtpPhotoSort.App
```

To make a folder you can copy to another PC:

```powershell
dotnet publish src/FtpPhotoSort.App -c Release -r win-x64 --self-contained true -o publish
```

Every merge to `main` publishes a ready-to-run zip on the [Releases page](https://github.com/ItWasNae-Me/ftp-photo-sort/releases/latest): download it, unzip it anywhere and run `FtpPhotoSort.exe`. Each CI run also uploads a ready-built copy (`FtpPhotoSort-win-x64`) and light and dark screenshots under the run's **Artifacts**.

To try it without touching real photos, `python tools/make_sample_photos.py C:\Temp\samples` makes 18 test photos with times and GPS.

## Project layout

| Path | What |
| --- | --- |
| `src/FtpPhotoSort.Core` | Cross-platform engine: scanning, EXIF, hashing, grouping, scoring, cache. No UI. |
| `src/FtpPhotoSort.App` | WPF app (C#). Themes in `Themes/`, brand assets in `Assets/`. |
| `python/ftp_analyse.py` | Optional OpenCV helper (faces, eyes, full-size sharpness). |
| `tests/` | xUnit tests for the engine. |
| `brand/` | The colour scheme, the original variable font and the solid-background logo variants, kept for reference. |

The perceptual hash comparison uses `BitOperations.PopCount`, which compiles to the CPU's `POPCNT` instruction, so no hand-written assembly was needed.

## Brand rules followed

- **Colours**: only those in `brand/ColourScheme.txt`. Green `#4CB749` is the accent and side bars, white or black are the backgrounds (light or dark), middle grey `#808080` is borders and secondary text. Blue `#32A3CD` is for info and links, maroon `#B7494C` for reject and delete, and purple `#494CB7` for keyboard focus and the selected thumbnail. Orange `#CD5C32` is defined but not used yet. Any new colour needs sign-off.
- **Font**: Sixtyfour (SIL OFL 1.1, bundled as a static instance of the supplied variable font at its default axes, since WPF does not load variable fonts reliably; the original is in `brand/`) only for key elements: the app title, section headings, counts, the BEST/KEEP/REJECT badges and the status line. Body text, buttons and menus use Segoe UI.
- **Logos** are used unchanged. The main logo (with the green bars) is on the welcome screen, the About box, the window icon and the .exe icon (`MainLogo.ico`, the main logo resized to 16 to 256 px with no other changes). The header uses the simplified logo, with the dark-text version in light mode and the light-text version in dark mode.
