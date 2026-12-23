<p align="center"><img src="assets/trashpanda-512.png" width="160" alt="TrashPanda"></p>

# TrashPanda

Bilgisayardaki tüm diskleri tarayıp diski neyin doldurduğunu gösteren ve çöp dosyaları temizleyen Windows uygulaması.

**Teknoloji:** C# · .NET 10 · WPF · WPF-UI (Fluent tasarım) · CommunityToolkit.Mvvm

## Çalıştırma

```powershell
dotnet run --project src/TrashPanda.App -c Release
```

Derlenmiş uygulama: `src/TrashPanda.App/bin/Release/net10.0-windows10.0.19041.0/TrashPanda.exe`

Tek dosyalık exe (kurulum gerektirmez, `dist\` klasörüne yazılır):

```powershell
./build/publish.ps1                    # .NET içinde gelir (~75 MB)
./build/publish.ps1 -FrameworkDependent  # .NET 10 yüklü bilgisayarlar için küçük exe
```

Betik `dist\` klasörüne tek başına çalışan exe'yi, kurulum zip'ini (`exe` + `Kur.cmd` + `install.ps1` + `BENIOKU.txt`) ve `SHA256SUMS.txt` dosyasını yazar. Zip çıkarılıp `Kur.cmd` çalıştırılınca program `%LOCALAPPDATA%\Programs\TrashPanda` klasörüne kurulur, Başlat menüsüne eklenir ve Ayarlar > Uygulamalar listesinden kaldırılabilir. Yönetici izni gerekmez. Masaüstü kısayolu için: `Kur.cmd -Desktop`.

**Sürüm yayınlama:** `v0.1.0` gibi bir etiket gönderildiğinde GitHub Actions bu dosyaları derleyip `.github/release-notes.md` açıklamasıyla bir GitHub Release oluşturur.

Testler:

```powershell
dotnet test TrashPanda.slnx -c Release
```

GitHub Actions (`.github/workflows/build.yml`) her gönderimde derler, testleri çalıştırır ve exe'yi yapıt olarak ekler; `v*` etiketi gönderilince sürüm (release) oluşturur.

Gereksinim: Windows 10 sürüm 2004 (19041) veya üstü.

## Proje yapısı

| Klasör | İçerik |
|---|---|
| `src/TrashPanda.Core/Drives` | Sürücüleri bulma |
| `src/TrashPanda.Core/Scanning` | Paralel disk tarayıcı, NTFS MFT tarayıcı, dosya türü grupları |
| `src/TrashPanda.Core/Duplicates` | Kopya dosya bulucu |
| `src/TrashPanda.Core/Quarantine` | Geri alınabilir karantina |
| `src/TrashPanda.Core/Knowledge` | "Bu nedir?" açıklamaları |
| `src/TrashPanda.Core/History` | Tarama geçmişi ve karşılaştırma |
| `src/TrashPanda.Core/Health` | Disk sağlığı (WMI / SMART) |
| `src/TrashPanda.Core/Advice` | Taşıma / sıkıştırma önerileri |
| `src/TrashPanda.Core/Reports` | HTML / CSV rapor |
| `src/TrashPanda.Core/Schedule` | Zamanlanmış arka plan taraması |
| `src/TrashPanda.Core/Junk` | Çöp kategorileri, ölçme ve silme |
| `src/TrashPanda.Core/Safety` | Elle silinmesi engellenen kritik yollar |
| `src/TrashPanda.Core/Native` | Geri Dönüşüm Kutusu (shell32) çağrıları |
| `src/TrashPanda.Core/Settings` | Kullanıcı ayarları (`ayarlar.json`) |
| `src/TrashPanda.Core/Logging` | Silme günlüğü |
| `src/TrashPanda.Core/Localization` | Dil desteği (`Loc`, `en.json`) |
| `src/TrashPanda.App` | Arayüz (WPF), görünüm modelleri, treemap kontrolü |
| `tests/TrashPanda.Core.Tests` | xUnit testleri (geçici klasörlerde çalışır, gerçek dosyalara dokunmaz) |
| `build/publish.ps1` | Tek dosyalık exe üretir |
| `assets` | Logo ve simge |

## Faz 1 (tamamlandı)

- Tüm diskleri aynı anda tarama (junction/symlink ve yalnızca bulutta duran OneDrive dosyaları çift sayılmaz)
- Genel bakış: dosya türlerine göre dağılım
- Boyuta göre sıralı klasör ağacı (klasörün içindeki dosyalar açıldığında okunur)
- En büyük 200 dosya ve 200 klasör
- 30 çöp kategorisi (Windows, tarayıcılar, oyun/grafik, uygulamalar, geliştirici, eski kurulum dosyaları)
- Güvenli / Dikkat etiketleri, yönetici gerektiren kategoriler
- **Programlar:** masaüstü programları ve Microsoft Store uygulamaları (boyut, tür, yayıncı, sürüm, kurulma tarihi), arama ve tür filtresi; masaüstü programları kendi kaldırıcısıyla, Store uygulamaları Windows paket yöneticisiyle kaldırılır. Windows bileşeni olan Store paketleri işaretlenir ve kaldırmadan önce ayrıca uyarı gösterilir.
- **Boş program klasörleri:** Program Files / ProgramData / AppData içinde hiç dosya içermeyen kalıntı klasörleri bulma ve silme (yüklü programların kendi klasörleri ve Windows klasörleri hariç; silmeden hemen önce tekrar kontrol edilir)
- Çöp Kutusu'na gönderme ya da kalıcı silme, kilitli dosyalarda kısmi silme raporu
- Windows, Program Files, kullanıcı profili, sürücü kökü, sistem dosyaları ve bunları içeren üst klasörler için silme koruması

## Faz 2 (tamamlandı)

- **Harita:** klasörleri boyutlarıyla orantılı kutular olarak gösteren iç içe treemap; tıklayınca içine girer, sağ tıkla silinir
- **"Bu nedir?":** pagefile, WinSxS, Windows.old, node_modules, Steam, AppData gibi bilinen klasör ve dosyalar için açıklama ve öneri (ağaçta ayrıntı paneli, listelerde sütun)
- **Kopya dosya bulucu:** boyut → baş/son → tam içerik (XxHash128) karşılaştırması; sabit bağlantılar (hard link) kopya sayılmaz; akıllı seçim (en eskisi kalır); bir grubun tüm kopyaları silinemez
- **Karantina:** silinenler aynı sürücüde gizli bir klasöre taşınır (anında), 7 gün geri yüklenebilir, sonra otomatik silinir. USB disklerdeki ve kaydı bulunamayan öğeler otomatik silinmez. Öğenin kaydı taşımadan önce yazılır; karantinadaki yeri kayıttan okunmaz, her zaman yeniden üretilir ve yol üstünde junction varsa işlem reddedilir
- **MFT ile hızlı tarama:** yönetici olarak çalışırken NTFS sürücüler dosya tablosu doğrudan okunarak taranır; olmazsa klasör taramasına geçilir

## Faz 3 (tamamlandı)

- **Öneriler:** silmeden yer açma yolları
  - Dolu sürücüdeki büyük oyunları, kullanıcı klasörlerini, WSL disklerini, Ollama / Hugging Face / Android emülatör verilerini boş sürücüye taşıma
  - Oyun klasörlerini Windows'un şeffaf sıkıştırmasıyla (`compact /exe:xpress8k`) küçültme
  - Hazırda bekletme, geri yükleme noktaları ve WinSxS temizliği
  - 1 yıldır değişmemiş büyük dosyalar
- **Geçmiş:** her tarama otomatik kaydedilir; sürücü doluluğu grafiği; iki tarama arasında en çok büyüyen / küçülen klasörler ve dosya türleri
- **Zamanlanmış tarama:** Windows Görev Zamanlayıcı ile günlük / haftalık / aylık arka plan taraması (`TrashPanda.exe --background-scan`); boş alan azalınca, çöp birikince ya da disk hızla dolunca Windows bildirimi
- **Disk sağlığı:** fiziksel disklerin Windows sağlık durumu; yönetici olarak sıcaklık, SSD yıpranması, çalışma süresi ve hata sayaçları
- **Rapor:** tek dosyalık HTML rapor ya da Excel'de açılan CSV

## Arayüz

- Sol menü (Genel, Dosyalar, Temizlik, İzleme) ve sayfa başlığındaki Tara / Rapor düğmeleri
- Ana sayfa: temizlenebilir çöp, önerilerle açılabilecek alan, disk sağlığı ve kullanılan alan değişimi kutuları; sürücü doluluk halkaları; en büyük kazançlar listesi
- Logodan gelen turuncu vurgu rengi, Windows 11 Mica arka planı

## Kullanışlı eklemeler

- **Ayarlar sayfası:** tema (koyu / açık / Windows'a uy), dil, karantina süresi, taramada atlanacak klasörler, USB / ağ sürücülerini gösterme, tepside çalışma ve boş alan uyarısı
- **İngilizce:** Ayarlar > Dil / Language; uygulama yeniden açılınca geçerli olur. Türkçe metin anahtar olarak kullanılır, çevirisi olmayan metin Türkçe görünür
- **Dosya Gezgini menüsü:** bir klasöre ya da sürücüye sağ tıklayıp "TrashPanda ile analiz et" (yalnızca o klasörü tarar; geçmişe kaydedilmez). Komut satırı: `TrashPanda.exe --analyze "D:\Oyunlar"`
- **Sistem tepsisi:** kapatınca tepside kalabilir; 5 dakikada bir sabit diskleri kontrol eder, boş alan eşiğin altına inince bildirim gösterir
- **Filtre ve arama:** Büyük dosyalar / Büyük klasörler sayfalarında ad ya da yola göre arama, tür, boyut ve tarih filtreleri
- **USB ve ağ sürücüleri:** sürücü listesinde görünür (ağ sürücüleri varsayılan olarak seçili gelmez)
- **Silme günlüğü:** karantina, Çöp Kutusu, kalıcı silme ve program kaldırmalar tarih, yöntem ve boyutla kaydedilir

Uygulama verileri `%LOCALAPPDATA%\TrashPanda` altında durur: `Gecmis`, `Karantina`, `zamanlama.json`, `ayarlar.json`, `silme-gunlugu.jsonl`.

## Lisans

MIT. Ayrıntılar için [LICENSE](LICENSE) dosyasına bakın.
