TrashPanda, diski neyin doldurduğunu gösteren ve geçici dosyaları temizlemeye yardımcı olan küçük bir öğrenci projesi. Hataları olabilir; önemli dosyalarınızın yedeğini almanızı öneririm.

## 0.1.3'te neler değişti?

Bu sürüm, dosya kaybına yol açabilen hataları düzeltiyor. Eski bir sürüm kullanıyorsanız güncellemenizi öneririm.

**Dosya kaybına yol açabilen hatalar**
- Adı nokta ya da boşlukla biten bir klasör silinirken yanındaki başka bir klasör silinebiliyordu.
- `TEMP` ayarı kişisel bir klasörü gösteriyorsa oradaki dosyalar "güvenli çöp" sayılabiliyordu.
- Yarım kalan bir karantina silmesinden sonra eksik geri yükleme "başarılı" görünüyordu.
- Kopya bulucu, proje (`.git`) ve oyun dosyalarını da silinecek kopya olarak seçebiliyordu.
- İndirilenler, Resimler, OneDrive gibi klasörler bütün olarak silinebiliyordu; koruma, bağlantılar üzerinden aşılabiliyordu.
- Okunamayan alt klasörlerde yeni dosya olabileceği hesaba katılmıyordu.

**Düzeltilen diğer hatalar**
- Sıkıştırmadaki "Durdur" düğmesi çalışmıyordu.
- Türkçe Windows'ta arama I/ı harfleri yüzünden bazı sonuçları bulmuyordu.
- Arızalı diskte "Sağlıklı" yazabiliyordu.
- Açılan alan olduğundan fazla gösterilebiliyordu.
- Dil değişince geçmiş karşılaştırması bozuluyordu.
- Açık temada grafik yazıları okunmuyordu; bazı sayfalarda yazılar kırpılıyordu.

**Diğer değişiklikler**
- Süren bir işlem varken kapatmak isterseniz uygulama önce soruyor; kurulum da uygulamayı zorla kapatmıyor.
- Zamanlanmış tarama pilde de çalışıyor, kaçırılan tarama sonradan yapılıyor.
- Süresi dolan karantina öğeleri uygulama açıkken de siliniyor; sonradan takılan sürücüdeki karantina listeleniyor.
- Yönetici modunda program dosyaları yalnızca yöneticilerin yazabildiği bir klasöre açılıyor.
- Windows Update önbelleği, güncelleme servisi durdurularak temizleniyor.

Güncellemeden önce açık olan TrashPanda'yı kapatın (görev çubuğunun yanındaki simgede kalmış olabilir). 0.1.0 kuruluysa kaldırmadan önce bu sürümü üzerine kurun; o sürümün kaldırıcısı yarıda kalabiliyordu.

## Hangi dosya?

- `…-kurulum.zip`: klasöre çıkarıp `Kur.cmd` dosyasına çift tıklayın.
- `….exe`: kurmadan çalışır.
- `SHA256SUMS.txt`: indirilen dosyaları doğrulamak için.

Windows 10 (2004) veya Windows 11, 64 bit gerekir. Uygulamanın dijital imzası olmadığı için Windows uyarı gösterebilir.

---

**English:** A small student project that shows what fills your disk and helps clean temporary files. This version fixes several bugs that could cause data loss, for example when deleting a folder whose name ends with a dot, so updating is recommended. Close TrashPanda before updating. Please keep backups of important files. Extract the zip and run `Kur.cmd` to install, or run the `.exe` directly.
