# FTP Photo Sort

A Windows and Linux app from **Fraser Takes Photos** for sorting photos: it groups similar shots so you can pick the best one and remove the rest.

| Light | Dark |
| --- | --- |
| ![Light mode](docs/screenshots/2-groups-light.png) | ![Dark mode, compare view](docs/screenshots/4-compare-dark.png) |

The Linux version has the same screens and features ([light](docs/screenshots/linux/2-groups-light.png), [dark](docs/screenshots/linux/4-compare-dark.png)).

The Windows screenshots are made by CI using the 18 synthetic test photos from `tools/make_sample_photos.py`. To refresh them, run the **Build** workflow by hand.

## What it does

1. **Open a folder** (subfolders included by default).
2. Photos are grouped into **moments** using:
   - **Capture time** from EXIF (with sub-second precision, so bursts stay in order).
   - **Location** from GPS. Photos more than 100 m apart are never grouped.
   - **How they look**, using a 64-bit perceptual difference hash. Bursts are matched loosely, shots a few minutes apart only if near-identical.
   - Moments are then gathered into **events** (an outing or shoot), split by gaps over 90 minutes or a jump of more than 1 km.
3. Each group gets a **suggested keeper** (the BEST badge), ranked by sharpness (variance of the Laplacian), exposure (clipped highlights and shadows) and resolution. With the optional Python helper it also checks **faces, open eyes and face sharpness**.
   Photos with no similar shots are listed too, on their own. Tick **Hide single photos** to see only the groups; the list then says how many are hidden.
4. You mark photos **Keep** or **Reject**, then **Remove marked…** sends them to the **Recycle Bin** (**Trash** on Linux, or a `_Rejected` folder). Nothing is ever deleted permanently.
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

## Download

Every merge to `main` publishes ready-to-run builds on the [Releases page](https://github.com/ItWasNae-Me/ftp-photo-sort/releases/latest). Nothing needs installing.

- **Windows** 10 (1809+) or 11: download the `win-x64.zip`, unzip it anywhere and run `FtpPhotoSort.exe`.
- **Linux** (64-bit Intel/AMD, a desktop from about 2022 or later): download the `linux-x64.tar.gz`, unpack it anywhere and run `FtpPhotoSort`. To add it to your applications menu, run `./add-to-menu.sh` once.

Each CI run also uploads both builds and their screenshots under the run's **Artifacts**.

### What differs between the two

| | Windows | Linux |
| --- | --- | --- |
| JPEG, PNG, TIFF, BMP, GIF | Built in | Built in |
| Camera RAW (CR2, CR3, NEF, ARW, RAF, DNG and so on) | Needs the free **Raw Image Extension** from the Microsoft Store | Built in |
| HEIC (iPhone photos) | Needs **HEIF Image Extensions** | Built in |
| WebP | Needs **WebP Image Extensions** | Built in |
| JPEG XR (`.jxr`) | Built in | Listed, but can't be shown |
| Removed photos | Recycle Bin | The desktop's Trash. Photos on another drive go to that drive's own Trash; if it can't have one, they stay put and the app says so |
| Text font | Segoe UI | Inter |

On Linux, a RAW photo is shown using the full-size JPEG the camera stored inside it, when there is one.

### Optional face and eye checks

These need Python 3 with the packages in `python/requirements.txt`, then tick the box in **Settings**. OpenCV 4.x is required, because 5.x removed the detectors used here.

- Windows: `pip install -r python\requirements.txt`
- Linux: `python3 -m venv ~/ftp-photo-sort-python && ~/ftp-photo-sort-python/bin/pip install -r python/requirements.txt`, then enter `/home/you/ftp-photo-sort-python/bin/python` in **Settings**.

## Build and run

The Windows app needs the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) or later, the Linux app the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```sh
dotnet test tests/FtpPhotoSort.Core.Tests
dotnet run --project src/FtpPhotoSort.App      # Windows
dotnet run --project src/FtpPhotoSort.Linux    # Linux
```

To make a folder you can copy to another PC:

```sh
dotnet publish src/FtpPhotoSort.App -c Release -r win-x64 --self-contained true -o publish
dotnet publish src/FtpPhotoSort.Linux -c Release -r linux-x64 --self-contained true -o publish
```

To try it without touching real photos, `python tools/make_sample_photos.py <folder>` makes 18 test photos with times and GPS.

## Project layout

| Path | What |
| --- | --- |
| `src/FtpPhotoSort.Core` | Cross-platform engine: scanning, EXIF, hashing, grouping, scoring, cache. No UI. |
| `src/FtpPhotoSort.Shared` | What the app does, shared by both versions: marks, undo, settings, shortcuts, zoom, removing, and the smoke test. No UI toolkit. |
| `src/FtpPhotoSort.App` | Windows screens (WPF). Themes in `Themes/`, brand assets for both versions in `Assets/`. |
| `src/FtpPhotoSort.Linux` | Linux screens (Avalonia), photo decoding (ImageMagick) and packaging. |
| `python/ftp_analyse.py` | Optional OpenCV helper (faces, eyes, full-size sharpness). |
| `tests/` | xUnit tests for the engine. |
| `brand/` | The colour scheme, the original variable font and the solid-background logo variants, kept for reference. |

### Keeping Windows and Linux the same

Every feature goes into both versions in the same pull request:

1. Put the behaviour in `Shared` (or `Core`). Anything that needs the operating system goes in `IAppPlatform`, so neither app builds until both support it.
2. Add the button, setting or detail to both sets of screens. `ParityTests` fails if one has something the other lacks.
3. Add a check to `SmokeTest`. CI runs it in the real app on both systems, and a release is only published if both pass.

The perceptual hash comparison uses `BitOperations.PopCount`, which compiles to the CPU's `POPCNT` instruction, so no hand-written assembly was needed.

## Brand rules followed

- **Colours**: only those in `brand/ColourScheme.txt`. Green `#4CB749` is the accent and side bars, white or black are the backgrounds (light or dark), middle grey `#808080` is borders and secondary text. Blue `#32A3CD` is for info and links, maroon `#B7494C` for reject and delete, and purple `#494CB7` for keyboard focus and the selected thumbnail. Orange `#CD5C32` is defined but not used yet. Any new colour needs sign-off.
- **Font**: Sixtyfour (SIL OFL 1.1, bundled as a static instance of the supplied variable font at its default axes, since WPF does not load variable fonts reliably; the original is in `brand/`) only for key elements: the app title, section headings, counts, the BEST/KEEP/REJECT badges and the status line. Body text, buttons and menus use Segoe UI on Windows and Inter on Linux.
- **Logos** are used unchanged. The main logo (with the green bars) is on the welcome screen, the About box, the window icon and the .exe icon (`MainLogo.ico`, the main logo resized to 16 to 256 px with no other changes). The header uses the simplified logo, with the dark-text version in light mode and the light-text version in dark mode.
