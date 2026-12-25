# Hızlı İndirici

YouTube, X, Instagram, TikTok, Reddit, SoundCloud ve Blerp'ten video ve ses indirmek için bir tarayıcı eklentisi. İçeriğin üstündeki butona basıyorsun, MP3, MP4 ya da GIF olarak iniyor.

Windows'ta çalışıyor. Chrome, Edge, Brave, Opera (GX dahil), Vivaldi, Helium, Arc, Yandex, Thorium ve Firefox tabanlı tarayıcıları (Firefox, Zen, Floorp, LibreWolf, Waterfox) destekliyor.

## Neler yapıyor
- MP3 indirme (128-320 kbps, otomatik kapak fotoğrafı ve sanatçı/başlık bilgisiyle)
- MP4 indirme (videoda varsa 360p'den 4K'ya kadar, canlı tahmini dosya boyutuyla)
- İstediğin saniyeden kesip GIF yapma
- Videonun ya da sesin sadece bir kısmını indirme (çift uçlu kaydırıcıyla veya `00:00 – 01:30` yazarak)
- Altyazı indirme (`.srt` dosyası olarak, MP4 içine gömülü veya videoya yakılmış)
- YouTube oynatma listesini topluca kuyruğa ekleme
- İstersen Discord için 10 MB altına sıkıştırma
- Panodan kopyalanan linki otomatik algılayıp sekme açmadan indirme ve sağ tık menüsüyle hızlı indirme

## Kurulum
1. [Releases](https://github.com/mehmettasdmir/hizli-indirici/releases/latest) sayfasından `HizliIndirici.exe` dosyasını indirip aç.
2. **Kur ve Başlat**'a bas. Gerekli dosyalar `%LOCALAPPDATA%\HizliIndirici\` klasörüne kurulur ve program Windows açılışında arka planda başlar.
3. Açılan sihirbazda **Tarayıcıyı Aç & Adresi Kopyala**'ya bas, adres çubuğuna yapıştırıp Enter'la ve sağ üstten **Geliştirici modu**'nu aç.
4. **extension Klasörünü Göster**'e bas ve açılan `extension` klasörünü tarayıcıya sürükle. Bağlantı kurulunca sihirbaz yeşil onay verir.

## Güncelleme
- Yeni sürüm çıkınca eklenti penceresinde bildirim görünür. **Şimdi Güncelle**'ye bastıktan sonra `chrome://extensions` sayfasından eklentiyi yenile (↻).
- İndirmeler bozulursa önce **Ayarlar → yt-dlp Güncelle**'yi dene. Aynı buton `.exe` içinde de var.

## Kaldırma
`HizliIndirici.exe` içinden **Kaldır**'a bas, sonra eklentiyi tarayıcıdan sil.

## Geliştiriciler için
Derlemek ve testleri çalıştırmak için:

```powershell
python scripts/build_exe.py
python -m unittest discover -s tests -p "test_*.py" -v
```
