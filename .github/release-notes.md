<p align="center"><img src="https://raw.githubusercontent.com/LogStormKing/TrashPanda/main/assets/trashpanda-512.png" width="120" alt="TrashPanda"></p>

**TrashPanda**, bilgisayarınızdaki diskleri tarayıp yeri neyin doldurduğunu gösteren ve çöp dosyaları güvenle temizleyen bir Windows uygulamasıdır.

## 🔒 0.1.1'de neler değişti?

Bu sürüm silme işlemlerini daha güvenli yapar; güncellemeniz önerilir.

- **Karantina** sağlamlaştırıldı: kayıtlar artık tek tek ve güvenli biçimde saklanır, USB disklerdeki öğeler otomatik silinmez.
- **Temizlik** silmeden hemen önce geçici dosyalara yeniden bakar; taramadan sonra değişenlere dokunmaz.
- **Daha geniş koruma:** diğer kullanıcıların dosyaları, önyükleme klasörleri, kayıtlı parola ve anahtarlar, karantinanın kendisi elle silinemez.
- **Kopya bulucu** hariç tuttuğunuz klasörlere girmez.
- **Kaldırma** artık yarıda kalmaz. 0.1.0 kuruluysa önce bu sürümü üzerine kurun, sonra kaldırın.

## ⬇️ Hangisini indirmeliyim?

| Dosya | Ne için? |
|---|---|
| **`TrashPanda-…-win-x64-kurulum.zip`** | **Önerilen.** Zip'i bir klasöre çıkarın, `Kur.cmd` dosyasına çift tıklayın. Başlat menüsüne eklenir, Ayarlar > Uygulamalar'dan kaldırılabilir. |
| `TrashPanda-…-win-x64.exe` | Kurulum yok: indirip çift tıklayın, doğrudan açılır (taşınabilir). |
| `SHA256SUMS.txt` | İndirilen dosyaların doğruluğunu kontrol etmek için. |

- .NET ya da başka bir şey kurmanız **gerekmez**; her şey exe'nin içinde.
- Yönetici izni **gerekmez**. Yönetici olarak açarsanız NTFS diskler birkaç saniyede taranır (MFT).
- Gereksinim: Windows 10 (2004) veya Windows 11, 64 bit.

> **"Windows bilgisayarınızı korudu" uyarısı çıkarsa:** "Ek bilgi" > "Yine de çalıştır". Uygulama dijital olarak imzalanmadığı için Windows bu uyarıyı gösterir.

## ✨ Neler yapabilir?

- **Diski neyin doldurduğunu bulur:** dosya türleri, klasör ağacı, kutu haritası (treemap), en büyük dosyalar ve klasörler; arama ve filtrelerle
- **Çöp dosyaları temizler:** Windows geçici dosyaları, güncelleme önbelleği, tarayıcı, oyun ve geliştirici önbellekleri, Geri Dönüşüm Kutusu…
- **Güvenli silme:** silinenler önce **karantinaya** alınır, belirlediğiniz gün boyunca geri yüklenebilir; yapılan temizlikler **silme günlüğüne** yazılır
- **"Bu nedir?":** sistem dosyalarının ve büyük klasörlerin ne olduğunu, silinip silinemeyeceğini açıklar
- **Silmeden yer açma önerileri:** oyunları boş sürücüye taşıma, şeffaf sıkıştırma, hazırda bekletme ve geri yükleme noktası ayarları
- **Kopya dosyaları** bulur (her gruptan en az biri korunur)
- **Programlar:** yüklü programları boyutlarıyla listeler, kaldırır; programlardan kalan boş klasörleri temizler
- **Disk sağlığı:** sıcaklık, SSD yıpranması, çalışma süresi, toplam yazılan veri (NVMe diskler yönetici izni olmadan)
- **Geçmiş:** taramaları karşılaştırır, hangi klasörün büyüdüğünü gösterir; zamanlanmış arka plan taraması
- **Dosya Gezgini menüsü:** klasöre sağ tık > "TrashPanda ile analiz et"
- **Sistem tepsisi:** boş alan azalınca bildirim
- Koyu / açık tema, **Türkçe ve İngilizce**, HTML / CSV rapor

## 🗑️ Kaldırma

Ayarlar > Uygulamalar > TrashPanda > Kaldır. Tarama geçmişi, karantina ve ayarlar `%LOCALAPPDATA%\TrashPanda` klasöründe kalır; istemezseniz silebilirsiniz.

---

<details>
<summary><b>English</b></summary>

TrashPanda scans your drives, shows what is filling them up and safely cleans junk files.

**New in 0.1.1:** safer quarantine, junk is re-checked right before deletion, more protected folders, the duplicate finder respects excluded folders, and uninstalling no longer stops halfway. If you have 0.1.0 installed, install this version over it before uninstalling.

- **Recommended:** download `…-kurulum.zip`, extract it and double-click `Kur.cmd` to install for the current user (no admin rights needed). It appears in the Start menu and can be removed from Settings > Apps.
- **Portable:** download the `.exe` and run it directly.
- No .NET installation required. Windows 10 (2004) or Windows 11, 64-bit.
- If Windows SmartScreen warns you: "More info" > "Run anyway" (the app is not code-signed).
- Switch the language to English in **Settings > Dil / Language** and restart the app.

</details>
