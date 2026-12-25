<img src="Assets/Alchemy-512.png" width="128" alt="Alchemy icon">

# Alchemy

**English** · [Türkçe](README.tr.md)

Alchemy is a universal file converter for Windows. Drop in videos, music, images, PDFs or Office documents — one file or whole folders — pick a target format and everything converts at once.

![Alchemy main window](docs/main-en.png)

## What it does

| | |
|---|---|
| **Video** | MP4 (H.264 / H.265), MKV, MOV, WEBM, AVI, WMV, TS, M3U8 (HLS), GIF, animated WEBP · extract audio · frames to images · cover image · trim, change speed, rotate, shrink · fit to a target size (Discord, WhatsApp, e-mail) |
| **Audio** | MP3, WAV, FLAC, M4A, OGG, OPUS, AAC, WMA, AIFF, iPhone ringtone · even out the volume · mono · waveform video |
| **Images** | PNG, JPG, WEBP, AVIF, JPEG XL, BMP, TIFF, GIF, ICO · also reads HEIC, SVG, PSD, TGA, DDS · resize, rotate, black and white · PDF, GIF or slideshow video from many images |
| **PDF** | pages to PNG/JPG · to Word · extract the text · merge · split into pages |
| **Office** | Word, Excel, PowerPoint → PDF · Word ↔ RTF/ODT/HTML/TXT · Excel ↔ CSV/ODS/JSON (needs Microsoft Office) |
| **Subtitles** | SRT ↔ VTT ↔ ASS |

- **Batch:** drop a folder and everything inside is added. Jobs run in parallel; how many at once depends on your processor and free memory.
- **Right-click menu:** “Convert with Alchemy” in File Explorer opens a small window that shows only the formats that fit the file — one click converts it.
- **Safe:** the original is never overwritten; half-written files are never left behind.
- **Notifications:** when a conversion finishes while you are working elsewhere (or after you close the right-click window), a small notice slides in at the bottom-right: file count, total size, “Show in folder”, and which files failed and why. It never takes focus, stays quiet in fullscreen apps and Do Not Disturb (only failures show there), and can be turned off in Settings.
- **English and Turkish:** follows the Windows language on first start, can be changed in Settings.

| Right-click window | Finished batch |
|---|---|
| ![Quick window](docs/quick-en.png) | ![Finished batch](docs/done-en.png) |

![Notification](docs/notice-en.png)

## System requirements

- Windows 10 (1809 or newer) or Windows 11, 64-bit
- .NET 10 Desktop Runtime — the installer downloads and installs it if it is missing
- About 235 MB of disk space (ffmpeg included)
- **Memory (measured, 0.0.1):**
  - idle: about **135 MB**
  - batch of 40 photos (12 MP) + 6 videos (1080p → H.265): Alchemy itself at most **~430 MB**; each video encode runs in its own ffmpeg process that uses ~1.2 GB on the processor (at most 2 at once) or ~0.9 GB with an NVIDIA card (at most 3 at once). With less free memory Alchemy runs fewer jobs at once.

Optional:
- **Microsoft Office** (Word / Excel / PowerPoint) for document conversions. Without it these formats are simply hidden.
- **NVIDIA graphics card** for much faster video encoding (NVENC). Used automatically; can be turned off in Settings.

## Installation

1. Download `Alchemy-0.0.1-Setup.exe` from the [Releases](../../releases) page and run it.
2. Windows SmartScreen may say “Windows protected your PC” because the installer is not signed. Click **More info → Run anyway**.
3. No administrator rights are needed: the Creaps Installer puts Alchemy in your user folder (`%LOCALAPPDATA%\Programs\Creaps\Alchemy`; “Change” picks another folder) and adds Start menu and desktop shortcuts. If the .NET 10 Desktop Runtime is missing, it is downloaded from Microsoft and installed (one Windows permission prompt).
4. “Convert with Alchemy” is added to the right-click menu; you can turn it off in Settings.

Uninstall from *Settings → Apps*. The uninstaller removes the right-click and “Send to” entries; your settings are deleted only if you tick “Also delete my settings and data”.

### Updates

Once a day Alchemy asks GitHub whether a newer version exists (only that request is sent: no IDs, no usage data). If there is one, a small notification shows what's new with **Update**, **Later** and **Skip this version**. “Update” downloads the new Setup, checks its SHA-256, installs it and reopens Alchemy; settings and files are kept. Settings → “Check for updates” checks right away; the automatic check can be turned off there.

![Update notification](docs/update-en.png)

### ffmpeg

Video and audio conversions use [FFmpeg](https://ffmpeg.org). It is included in the installer, so nothing needs to be done. If it is ever missing, Alchemy looks for it in this order and, if it still can't find it, downloads it by itself (with a progress indicator):

1. the `ffmpeg` folder next to `Alchemy.exe`
2. `%LOCALAPPDATA%\Creaps\ffmpeg` (shared with the other Creaps apps, Cutline and Capture)
3. `PATH`

The download comes from the official [FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds) releases (win64, GPL, shared, ~90 MB): the same build the installer carries.

![ffmpeg downloading by itself](docs/ffmpeg-download-en.png)

## Alchemy on a Mac

- Download `Alchemy-<version>-Mac-arm64.dmg` (Apple Silicon: M1 and later) or `Alchemy-<version>-Mac-x64.dmg` (Intel) from the release page,
  open it and drag Alchemy to Applications. Needs macOS 14 or later. ffmpeg is included.
- Alchemy has no paid Apple certificate yet, so macOS stops it the first time: choose **Done**, then
  **System Settings → Privacy & Security → Open Anyway**. macOS may ask again after an update.
- Converts video, audio, images, PDF, subtitles and data files, from the window, by dropping files, or in Finder with a right click → **Quick Actions**.
- Converting Word, Excel and PowerPoint files is not in the Mac version.
- Settings: `~/Library/Application Support/Creaps/Alchemy`. The Mac version is in `Mac/` (Avalonia, .NET 10); `Mac/package.sh` builds it on a Mac.

## Where things are stored

| What | Where |
|---|---|
| Settings | `%APPDATA%\Creaps\Alchemy\settings.json` |
| Log | `%LOCALAPPDATA%\Creaps\Alchemy\alchemy.log` (Settings → Open log) |
| Temporary work files | `%TEMP%\Creaps.Alchemy` (cleaned on exit) |
| Downloaded ffmpeg | `%LOCALAPPDATA%\Creaps\ffmpeg` |

Converted files are saved next to the original by default; you can choose an `Alchemy` subfolder or any folder instead. If you used the earlier Turkish version (*Simya*), its settings are copied over on first start; the old folder is left untouched.

## Building from source

Requirements: Windows 10/11 x64, [.NET 10 SDK](https://dotnet.microsoft.com/download), and for the installer `creaps-pack.exe` from the [Creaps Installer](https://github.com/onuravci-github/CreapsInstaller) (cloned next to this repo, or the `CREAPS_PACK` environment variable).

- `Build.cmd` — double-click to build. Output: `App\Alchemy.exe` (log: `build.log`). Works even while Alchemy is running.
- `Package.cmd` — publishes a Release build and creates `Dist\Alchemy-0.0.1-Setup.exe` and its `.sha256` from `Installer\manifest.json`.
- Put the FFmpeg-Builds win64 gpl-shared build (`ffmpeg.exe`, `ffprobe.exe` and the DLLs from its `bin` folder) into `deps\ffmpeg\` to bundle it; without it the app downloads the same build on first use.

Texts are in `Localization\Strings.en.txt` and `Strings.tr.txt` (`key=value`).

## Third-party software and licenses

- **FFmpeg** — GPL v3 build from [FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds) (win64, gpl-shared, 9.1). The same build is bundled in the installer and downloaded when ffmpeg is missing, and Cutline and Capture use it too. FFmpeg is a separate program that Alchemy starts; it is not part of Alchemy's code. FFmpeg's source code is available at [ffmpeg.org](https://ffmpeg.org/download.html); the build scripts and the exact sources of this build are in the [FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds) repository. FFmpeg is licensed under the [GNU GPL v3](https://www.gnu.org/licenses/gpl-3.0.html).
- **Exact FFmpeg source of the bundled build:** `ffmpeg version n9.1-55-g7b14643730` = FFmpeg commit [7b14643730](https://github.com/FFmpeg/FFmpeg/tree/7b14643730) on the `release/9.1` branch; build scripts: [BtbN/FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds). The GPL v3 text ships next to it as `ffmpeg\LICENSE.txt`.
- PDF pages are rendered with Windows' built-in PDF engine (`Windows.Data.Pdf`), so no extra PDF library is shipped for that.
- [SkiaSharp](https://github.com/mono/SkiaSharp) — MIT
- [PDFsharp](https://github.com/empira/PDFsharp) — MIT
- [PdfPig](https://github.com/UglyToad/PdfPig) — Apache 2.0
- [Svg.Skia](https://github.com/wieslawsoltes/Svg.Skia) — MIT
- [.NET](https://github.com/dotnet/runtime) — MIT
- Mac version: Avalonia and HarfBuzzSharp (MIT), the font Inter (SIL Open Font License 1.1) and FFmpeg 9.1 under the GNU GPL v3, build by [Martin Riedl](https://ffmpeg.martin-riedl.de)
  ([build script](https://git.martin-riedl.de/ffmpeg/build-script)), source: <https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz>. PDF pages and many images are read by macOS itself.

## License

Copyright © 2026 Onur AVCI. All rights reserved. See [LICENSE](LICENSE). Alchemy is published by **Creaps**.
