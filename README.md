# Hızlı İndirici (`v2.4.1`)

Chrome, Edge, Brave, Opera, Vivaldi ve Helium dahil tüm Chromium tarayıcılar için tek dosyalık (`HizliIndirici.exe`, ~195 KB) yerel indirme motoru, minimal mat koyu (Obsidian Graphite) arayüz ve platformlarla birebir uyumlu canlı ilerleme animasyonlu tarayıcı eklentisi.

**Desteklenen platformlar:** YouTube (Video, Shorts & Canlı Yayın kaydı), X (Twitter), Instagram (Reels & Gönderi), TikTok — her platformun kendi aksiyon çubuğuna uyumlu buton ve canlı `%` indirme animasyonu.
**Formatlar:** `MP3` (`320 / 256 / 192 / 128 kbps`), `MP4` (`4K / 2K` sadece destekleyen videolarda otomatik, `1080p / 720p` — `60 / 45 / 30 FPS`, `480p`, `360p`), `GIF` (aktif saniyeden kesme dahil), isteğe bağlı **Discord `<10 MB`** sıkıştırma, uzun yüksek kaliteli videolarda anti-throttle koruması, tahmini kalan süre (ETA), canlı **İptal** ve tek tık liste temizleme.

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
