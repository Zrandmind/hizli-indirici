# Hızlı İndirici (`v2.5.0`)

YouTube, X, Instagram, TikTok, Reddit, SoundCloud ve Blerp'ten video/ses indirmek için bir tarayıcı eklentisi. İçeriğin üstündeki butona basıyorsun, MP3, MP4 ya da GIF olarak iniyor.

Chrome, Edge, Brave, Opera, Opera GX, Vivaldi, Helium, Arc, Yandex, Thorium ve Firefox tabanlı (Firefox, Zen, Floorp, LibreWolf, Waterfox) tarayıcılarda çalışır. Windows için, Python kurmana gerek yok.

## Neler yapıyor
- MP3 (128-320 kbps)
- MP4 (360p'den 4K'ya, video destekliyorsa)
- GIF (istediğin saniyeden kesebiliyorsun)
- MP3 & MP4 Kesit İndirme (istediğin dakika/saniye aralığını `00:00 – 01:30` seçerek indir)
- YouTube Playlist Toplu İndirme (oynatma listesi içindeyken ekstra tik ile toplu kuyruğa alma)
- İstersen Discord için 10 MB altına sıkıştırıyor

---

## Kurulum (Python Gerekmez — 2 Adım)
1. **`HizliIndirici.exe`** dosyasına çift tıklayıp **Kur ve Başlat** butonuna basın (gerekli araçları ve eklentiyi `%LOCALAPPDATA%\HizliIndirici\` içine kurar ve Windows başlangıcına sessizce ekler).
2. Kurulum bitince otomatik açılan **10 saniyelik "Tarayıcıya Ekle" sihirbazında**:
   - **Tarayıcıyı Aç & Adresi Kopyala** → adres çubuğuna `Ctrl+V → Enter` → sağ üstten **Geliştirici modu**nu açın.
   - **extension Klasörünü Göster (Sürükle-Bırak)** → seçili gelen `extension` klasörünü tarayıcıya sürükleyip bırakın; sihirbaz bağlantıyı otomatik algılayıp yeşil onay verir.

## Güncelleme & Kaldırma
- **Otomatik güncelleme (GitHub Releases):** Yeni sürüm çıktığında eklenti penceresinde **"Yeni sürüm mevcut — Şimdi Güncelle"** bildirimi görünür; tek tıkla yeni `HizliIndirici.exe` ve eklenti dosyaları güncellenir, ardından `chrome://extensions` sayfasında **Yenile (↻)** simgesine basmanız yeterlidir.
- **yt-dlp güncellemesi:** Eklenti içindeki **Ayarlar → yt-dlp Güncelle** (veya `.exe` içindeki **yt-dlp Güncelle**) butonuna basın — servis yeniden başlamadan anında aktif olur.
- **Kaldırma:** `HizliIndirici.exe` içinde **Kaldır**'a tıklayın ve tarayıcıdan eklentiyi kaldırın.

## Geliştirici: Yeniden Derleme
```powershell
python scripts/build_exe.py
python -m unittest tests/test_exe_e2e.py -v
```

## Kod İmzalama (Code Signing)
Bu proje açık kaynak (MIT) olup, Windows sürüm ikili dosyalarının (`HizliIndirici.exe`) GitHub Actions üzerinden derlenip imzalanması için [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md) politikasını takip eder. Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).
