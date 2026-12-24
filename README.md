<p align="center"><img src="assets/trashpanda-512.png" width="140" alt="TrashPanda"></p>

# TrashPanda

Diskimi neyin doldurduğunu görmek için yazmaya başladığım küçük bir Windows uygulaması. Diskleri tarıyor, büyük klasörleri gösteriyor ve bazı geçici dosyaları temizlemeye yardımcı oluyor.

Bu bir **öğrenci projesi**. C# ve WPF öğrenirken geliştiriyorum; eksikleri ve hataları olabilir. Hata görürseniz ya da öneriniz varsa [Issues](https://github.com/LogStormKing/TrashPanda/issues) bölümüne yazabilirsiniz.

*A small student project: a Windows disk usage viewer and cleaner. See [English](#english) below.*

## Neler yapıyor?

- Diskleri tarayıp klasörleri boyutlarına göre ağaç ve kutu haritası olarak gösterir
- Windows, tarayıcı ve bazı programların geçici dosyalarını listeler, seçtiklerinizi temizler
- Sildiklerinizi önce karantinaya alır; ayarladığınız süre boyunca geri yükleyebilirsiniz
- Aynı içeriğe sahip kopya dosyaları bulur
- Yüklü programları listeler ve kendi kaldırıcılarını açar
- Taramaları kaydeder, iki tarama arasında nelerin büyüdüğünü gösterir
- Bilinen bazı klasörler için kısa bir "Bu nedir?" açıklaması verir

Kayıt defteri temizliği ya da "bilgisayarı hızlandırma" gibi özellikleri yok. İnternete veri göndermez.

## Kullanmadan önce

- Dosya silen bir program olduğu için dikkatli kullanın ve önemli dosyalarınızın yedeğini alın.
- Karantina varsayılan yöntemdir ama her durumu kapsamaz: Geri Dönüşüm Kutusu'nu boşaltmak ve "Kalıcı olarak sil" geri alınamaz.
- Kendi bilgisayarımda ve otomatik testlerle deniyorum; her donanımda ve Windows sürümünde denenmedi.
- Dijital imzası yok. Bu yüzden Windows ilk açılışta uyarı gösterebilir.

## Kurulum

Windows 10 (2004) veya Windows 11, 64 bit gerekir.

[Sürümler](https://github.com/LogStormKing/TrashPanda/releases) sayfasından:

- **`…-kurulum.zip`**: klasöre çıkarıp `Kur.cmd` dosyasına çift tıklayın. Ayarlar > Uygulamalar'dan kaldırabilirsiniz.
- **`….exe`**: kurmadan doğrudan çalışır.

Yönetici izni gerekmez. Yönetici olarak açılırsa NTFS diskler daha hızlı taranır.

Ayarlar, geçmiş ve karantina `%LOCALAPPDATA%\TrashPanda` klasöründe durur. Diğer sürücülerden karantinaya alınanlar o sürücüdeki gizli `TrashPanda.Karantina` klasöründedir. Programı kaldırmak bunları silmez.

## Kaynaktan derleme

.NET 10 SDK gerekir.

```powershell
dotnet run --project src/TrashPanda.App -c Release
dotnet test TrashPanda.slnx -c Release
./build/publish.ps1
```

`publish.ps1`, exe'yi ve kurulum zip'ini `dist\` klasörüne yazar. `v*` etiketi gönderilince GitHub Actions aynı dosyalarla bir sürüm oluşturur.

| Klasör | İçerik |
|---|---|
| `src/TrashPanda.Core` | Tarama, temizlik, karantina, geçmiş ve diğer mantık |
| `src/TrashPanda.App` | WPF arayüzü |
| `tests/TrashPanda.Core.Tests` | xUnit testleri (geçici klasörlerde çalışır) |
| `tests/TrashPanda.App.Tests` | Ekranların xUnit testleri (gerçek karantinaya ve ayarlara dokunmaz) |
| `build` | Yayınlama ve kurulum betikleri |

Kullandığım kütüphaneler: [WPF-UI](https://github.com/lepoco/wpfui), CommunityToolkit.Mvvm, System.IO.Hashing.

## Bilinen eksikler

- Boyutlar dosya boyutudur; sıkıştırılmış dosyalarda diskte kaplanan gerçek alan daha az olabilir.
- Yönetici ve normal tarama bazı klasörleri farklı ölçer; geçmişte ikisini karşılaştırırken uygulama bunu belirtir.
- Sürücü harfi olmayan ağ yollarındaki (`\\sunucu\paylaşım`) karantina, uygulama yeniden açılınca listelenmez.
- İngilizce çeviride eksikler olabilir.

## English

TrashPanda is a student project I am writing while learning C# and WPF. It scans your drives, shows which folders take up space, and helps clean some temporary files. Deleted items go to a quarantine first by default, so you can restore them for a while.

It may have bugs, so please keep backups of important files. It is not code-signed, so Windows may show a warning. Download it from [Releases](https://github.com/LogStormKing/TrashPanda/releases); the language can be changed in **Ayarlar > Dil / Language**.

## Lisans

MIT, ayrıntılar [LICENSE](LICENSE) dosyasında.
