<img src="Assets/Alchemy-512.png" width="128" alt="Alchemy icon">

# Alchemy

**English** · [Türkçe](#türkçe)

Alchemy is a universal file converter for Windows. Drop in videos, music, images, PDFs or Office documents — one file or whole folders — pick a target format and everything converts at once.

![Alchemy main window](docs/main-en.png)

## What it does

| | |
|---|---|
| **Video** | MP4 (H.264 / H.265), MKV, MOV, WEBM, AVI, WMV, GIF, animated WEBP · extract audio · frames to images · cover image · trim, change speed, rotate, shrink · fit to a target size (Discord, WhatsApp, e-mail) |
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

## License

Copyright © 2026 Onur AVCI. All rights reserved. See [LICENSE](LICENSE). Alchemy is published by **Creaps**.

---

# Türkçe

Alchemy, Windows için evrensel bir dosya dönüştürücüdür. Videoyu, müziği, resmi, PDF'i ya da Office belgesini — tek dosya ya da koca klasör — içine bırak, hedef formatı seç, hepsi aynı anda dönüşsün.

![Alchemy ana pencere](docs/main-tr.png)

## Neler yapar

| | |
|---|---|
| **Video** | MP4 (H.264 / H.265), MKV, MOV, WEBM, AVI, WMV, GIF, hareketli WEBP · sesini çıkar · kareleri resim yap · kapak resmi · kes, hızını değiştir, döndür, küçült · hedef boyuta sığdır (Discord, WhatsApp, e-posta) |
| **Ses** | MP3, WAV, FLAC, M4A, OGG, OPUS, AAC, WMA, AIFF, iPhone zil sesi · ses seviyesini eşitle · mono · dalga görüntülü video |
| **Resim** | PNG, JPG, WEBP, AVIF, JPEG XL, BMP, TIFF, GIF, ICO · HEIC, SVG, PSD, TGA, DDS de okur · boyutlandır, döndür, siyah-beyaz · birçok resimden PDF, GIF ya da slayt videosu |
| **PDF** | sayfaları PNG/JPG yap · Word'e çevir · yazısını çıkar · birleştir · sayfalara böl |
| **Office** | Word, Excel, PowerPoint → PDF · Word ↔ RTF/ODT/HTML/TXT · Excel ↔ CSV/ODS/JSON (Microsoft Office gerekir) |
| **Altyazı** | SRT ↔ VTT ↔ ASS |

- **Toplu:** klasörü bırak, içindeki her şey eklenir. İşler paralel yürür; aynı anda kaç iş çalışacağı işlemciye ve boş belleğe göre ayarlanır.
- **Sağ tık menüsü:** Gezgin'de “Alchemy ile dönüştür”, yalnızca o dosyaya uyan formatları gösteren küçük bir pencere açar; tek tıkla dönüştürür.
- **Güvenli:** orijinal dosyanın üzerine asla yazılmaz, yarım dosya bırakılmaz.
- **Bildirimler:** sen başka bir şeyle uğraşırken (ya da sağ tık penceresini kapattıktan sonra) dönüştürme bitince sağ altta küçük bir bildirim belirir: dosya sayısı, toplam boyut, “Klasörde göster”, dönüşemeyen dosyalar ve nedeni. Odağı asla çalmaz; tam ekran uygulamalarda ve Rahatsız Etmeyin'de sessiz kalır (orada yalnız hatalar görünür), Ayarlar'dan kapatılabilir.
- **English / Türkçe:** ilk açılışta Windows diline göre seçilir, Ayarlar'dan değiştirilebilir.

![Sağ tık penceresi](docs/quick-tr.png)

![Bildirim](docs/notice-tr.png)

## Sistem gereksinimleri

- Windows 10 (1809 ve sonrası) ya da Windows 11, 64 bit
- .NET 10 Desktop Runtime — yoksa kurulum dosyası kendisi indirip kurar
- Yaklaşık 235 MB disk (ffmpeg dahil)
- **Bellek (ölçüldü, 0.0.1):**
  - boşta: yaklaşık **135 MB**
  - 40 fotoğraf (12 MP) + 6 video (1080p → H.265) toplu dönüştürmede: Alchemy'nin kendisi en çok **~430 MB**; her video kodlaması kendi ffmpeg sürecinde çalışır: işlemciyle ~1,2 GB (aynı anda en çok 2), NVIDIA kartla ~0,9 GB (aynı anda en çok 3). Boş bellek azsa Alchemy aynı anda daha az iş çalıştırır.

İsteğe bağlı:
- **Microsoft Office** (Word / Excel / PowerPoint): belge dönüşümleri için. Yoksa bu formatlar görünmez.
- **NVIDIA ekran kartı:** çok daha hızlı video kodlama (NVENC). Kendiliğinden kullanılır, Ayarlar'dan kapatılabilir.

## Kurulum

1. [Releases](../../releases) sayfasından `Alchemy-0.0.1-Setup.exe` dosyasını indirip çalıştır.
2. Kurulum dosyası imzasız olduğu için Windows SmartScreen “Windows bilgisayarınızı korudu” diyebilir. **Ek bilgi → Yine de çalıştır**'a tıkla.
3. Yönetici izni gerekmez: Creaps Installer, Alchemy'yi senin kullanıcı klasörüne kurar (`%LOCALAPPDATA%\Programs\Creaps\Alchemy`; “Değiştir” ile başka klasör seçilebilir), Başlat menüsüne ve masaüstüne kısayol koyar. .NET 10 Desktop Runtime yoksa Microsoft'tan indirip kurar (bir kez Windows izni sorulur).
4. Sağ tık menüsüne “Alchemy ile dönüştür” eklenir; Ayarlar'dan kapatabilirsin.

Kaldırmak için *Ayarlar → Uygulamalar*. Kaldırıcı sağ tık ve “Gönder” kayıtlarını siler; ayarların yalnızca “Ayarlarımı ve verilerimi de sil” kutusunu işaretlersen silinir.

### Güncellemeler

Alchemy günde bir kez GitHub'a daha yeni bir sürüm olup olmadığını sorar (yalnızca bu istek gider: kimlik ya da kullanım verisi yok). Varsa küçük bir bildirim neler yeni olduğunu gösterir: **Güncelle**, **Sonra**, **Bu sürümü atla**. “Güncelle” yeni kurulum dosyasını indirir, SHA-256'sını denetler, kurar ve Alchemy'yi yeniden açar; ayarların ve dosyaların korunur. Ayarlar → “Güncellemeleri denetle” hemen denetler; kendiliğinden denetleme oradan kapatılabilir.

![Güncelleme bildirimi](docs/update-tr.png)

### ffmpeg

Video ve ses dönüşümleri [FFmpeg](https://ffmpeg.org) kullanır. Kurulum dosyasının içinde gelir, bir şey yapman gerekmez. Bir gün eksik olursa Alchemy şu sırayla arar, yine bulamazsa kendisi indirir (ilerleme göstererek):

1. `Alchemy.exe`'nin yanındaki `ffmpeg` klasörü
2. `%LOCALAPPDATA%\Creaps\ffmpeg` (diğer Creaps uygulamaları Cutline ve Capture ile ortak)
3. `PATH`

İndirme resmî [FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds) sürümlerinden yapılır (win64, GPL, shared, ~90 MB); kurulumun içindekiyle aynı yapıdır.

## Ayarlar nerede

| Ne | Nerede |
|---|---|
| Ayarlar | `%APPDATA%\Creaps\Alchemy\settings.json` |
| Günlük | `%LOCALAPPDATA%\Creaps\Alchemy\alchemy.log` (Ayarlar → Günlüğü aç) |
| Geçici iş dosyaları | `%TEMP%\Creaps.Alchemy` (çıkışta silinir) |
| İndirilen ffmpeg | `%LOCALAPPDATA%\Creaps\ffmpeg` |

Dönüşen dosyalar varsayılan olarak orijinalin yanına kaydedilir; istersen `Alchemy` alt klasörünü ya da başka bir klasörü seçebilirsin. Önceki Türkçe sürümü (*Simya*) kullandıysan ayarların ilk açılışta kopyalanır; eski klasöre dokunulmaz.

## Kaynaktan derleme

Gerekenler: Windows 10/11 x64, [.NET 10 SDK](https://dotnet.microsoft.com/download), kurulum dosyası için [Creaps Installer](https://github.com/onuravci-github/CreapsInstaller)'ın `creaps-pack.exe` aracı (bu reponun yanına klonlanmış ya da `CREAPS_PACK` ortam değişkeniyle).

- `Build.cmd` — çift tıkla derler. Çıktı: `App\Alchemy.exe` (günlük: `build.log`). Alchemy açıkken de çalışır.
- `Package.cmd` — Release yayınlar, `Installer\manifest.json`'dan `Dist\Alchemy-0.0.1-Setup.exe` ve `.sha256` dosyasını üretir.
- Kuruluma gömmek için FFmpeg-Builds win64 gpl-shared yapısını (`bin` klasöründeki `ffmpeg.exe`, `ffprobe.exe` ve DLL'ler) `deps\ffmpeg\` klasörüne koy; koymazsan uygulama ilk ihtiyaçta aynı yapıyı kendisi indirir.

Metinler `Localization\Strings.en.txt` ve `Strings.tr.txt` dosyalarında (`anahtar=değer`).

## Üçüncü parti yazılımlar ve lisanslar

- **FFmpeg** — [FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds) GPL v3 yapısı (win64, gpl-shared, 9.1). Kurulumun içindeki ve ffmpeg eksikse indirilen yapı aynıdır; Cutline ve Capture da bunu kullanır. FFmpeg, Alchemy'nin başlattığı ayrı bir programdır, Alchemy'nin kodunun parçası değildir. FFmpeg'in kaynak kodu [ffmpeg.org](https://ffmpeg.org/download.html) adresinde; bu yapının derleme betikleri ve tam kaynakları [FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds) deposunda. FFmpeg [GNU GPL v3](https://www.gnu.org/licenses/gpl-3.0.html) ile lisanslıdır.
- **Gömülü yapının tam FFmpeg kaynağı:** `ffmpeg version n9.1-55-g7b14643730` = `release/9.1` dalındaki FFmpeg commit'i [7b14643730](https://github.com/FFmpeg/FFmpeg/tree/7b14643730); derleme betikleri: [BtbN/FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds). GPL v3 metni yanında `ffmpeg\LICENSE.txt` olarak gelir.
- PDF sayfaları Windows'un yerleşik PDF motoruyla (`Windows.Data.Pdf`) çizilir; bunun için ayrı bir PDF kütüphanesi gelmez.
- [SkiaSharp](https://github.com/mono/SkiaSharp) — MIT
- [PDFsharp](https://github.com/empira/PDFsharp) — MIT
- [PdfPig](https://github.com/UglyToad/PdfPig) — Apache 2.0
- [Svg.Skia](https://github.com/wieslawsoltes/Svg.Skia) — MIT
- [.NET](https://github.com/dotnet/runtime) — MIT

## Lisans

Copyright © 2026 Onur AVCI. Tüm hakları saklıdır. Alchemy, **Creaps** markasıyla yayınlanır.

Bu yazılım ve kaynak kodu Onur AVCI'nin mülkiyetindedir. Herhangi bir lisans verilmemektedir: önceden yazılı izin alınmadan bu yazılım ya da herhangi bir parçası kopyalanamaz, değiştirilemez, dağıtılamaz, alt lisanslanamaz veya satılamaz. Kullanmak istersen lütfen önce proje sayfası üzerinden yazarla iletişime geçip izin iste. Bağlayıcı metin İngilizce [LICENSE](LICENSE) dosyasıdır.
