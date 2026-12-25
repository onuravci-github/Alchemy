<img src="Assets/Alchemy-512.png" width="128" alt="Alchemy icon">

# Alchemy

[English](README.md) · **Türkçe**

Alchemy, Windows için evrensel bir dosya dönüştürücüdür. Videoyu, müziği, resmi, PDF'i ya da Office belgesini — tek dosya ya da koca klasör — içine bırak, hedef formatı seç, hepsi aynı anda dönüşsün.

![Alchemy ana pencere](docs/main-tr.png)

## Neler yapar

| | |
|---|---|
| **Video** | MP4 (H.264 / H.265), MKV, MOV, WEBM, AVI, WMV, TS, M3U8 (HLS), GIF, hareketli WEBP · sesini çıkar · kareleri resim yap · kapak resmi · kes, hızını değiştir, döndür, küçült · hedef boyuta sığdır (Discord, WhatsApp, e-posta) |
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

## Mac'te Alchemy

- Sürüm sayfasından `Alchemy-<sürüm>-Mac-arm64.dmg` (Apple Silicon: M1 ve sonrası) ya da `Alchemy-<sürüm>-Mac-x64.dmg` (Intel) dosyasını indir,
  aç ve Alchemy'yi Uygulamalar'a sürükle. macOS 14 veya sonrası gerekir. ffmpeg içindedir.
- Alchemy'nin henüz ücretli Apple sertifikası yok, bu yüzden macOS ilk açılışta durdurur: **Bitti**'yi seç, sonra
  **Sistem Ayarları → Gizlilik ve Güvenlik → Yine de Aç**. macOS güncellemeden sonra yeniden sorabilir.
- Video, ses, resim, PDF, altyazı ve veri dosyalarını dönüştürür: pencereden, dosyayı sürükleyerek ya da Finder'da sağ tık → **Hızlı İşlemler** ile.
- Word, Excel ve PowerPoint dosyalarını dönüştürme Mac sürümünde yok.
- Ayarlar: `~/Library/Application Support/Creaps/Alchemy`. Mac sürümü `Mac/` klasöründe (Avalonia, .NET 10); `Mac/package.sh` onu Mac'te paketler.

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
- Mac sürümü: Avalonia ve HarfBuzzSharp (MIT), Inter yazı tipi (SIL Open Font License 1.1) ve GNU GPL v3 lisanslı FFmpeg 9.1, derleme: [Martin Riedl](https://ffmpeg.martin-riedl.de)
  ([derleme betiği](https://git.martin-riedl.de/ffmpeg/build-script)), kaynak: <https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz>. PDF sayfalarını ve birçok resmi macOS'in kendisi okur.

## Lisans

Copyright © 2026 Onur AVCI. Tüm hakları saklıdır. Alchemy, **Creaps** markasıyla yayınlanır.

Bu yazılım ve kaynak kodu Onur AVCI'nin mülkiyetindedir. Herhangi bir lisans verilmemektedir: önceden yazılı izin alınmadan bu yazılım ya da herhangi bir parçası kopyalanamaz, değiştirilemez, dağıtılamaz, alt lisanslanamaz veya satılamaz. Kullanmak istersen lütfen önce proje sayfası üzerinden yazarla iletişime geçip izin iste. Bağlayıcı metin İngilizce [LICENSE](LICENSE) dosyasıdır.
