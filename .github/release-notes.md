TrashPanda, diski neyin doldurduğunu gösteren ve geçici dosyaları temizlemeye yardımcı olan küçük bir öğrenci projesi. Hataları olabilir; önemli dosyalarınızın yedeğini almanızı öneririm.

## 0.1.2'de neler değişti?

**Düzeltilen hatalar**
- Kopya bulucu, aynı dosyaya iki ayrı yoldan ulaştığında onu iki kopya sanabiliyordu.
- Kopyalar silinmeden önce, silinecek ve kalacak dosyanın değişmediğine yeniden bakılıyor.
- Ayar dosyası bozulursa karantina süresi 7 güne dönüp öğeler erken silinebiliyordu.
- Ana sayfadaki değişim, taranmayan sürücüleri boşalmış gibi sayabiliyordu.
- Sürücüye sağ tıklayıp "analiz et" deyince yanlış klasör taranabiliyordu.
- Ağ sürücülerindeki karantina, uygulama yeniden açılınca listelenmiyordu.

**Diğer değişiklikler**
- Uygulama tek kopya çalışıyor; ikinci kez açınca var olan pencere öne geliyor.
- Karantinadan kalıcı silmeler de silme günlüğüne yazılıyor.
- Boş program klasörleri artık baştan seçili gelmiyor.
- Farklı yöntemle yapılmış taramalar karşılaştırılırken not gösteriliyor.
- Eksik İngilizce çeviriler tamamlandı.

0.1.0 kuruluysa kaldırmadan önce bu sürümü üzerine kurun; o sürümün kaldırıcısı yarıda kalabiliyordu.

## Hangi dosya?

- `…-kurulum.zip`: klasöre çıkarıp `Kur.cmd` dosyasına çift tıklayın.
- `….exe`: kurmadan çalışır.
- `SHA256SUMS.txt`: indirilen dosyaları doğrulamak için.

Windows 10 (2004) veya Windows 11, 64 bit gerekir. Uygulamanın dijital imzası olmadığı için Windows uyarı gösterebilir.

---

**English:** A small student project that shows what fills your disk and helps clean temporary files. This version fixes several bugs, including one where the duplicate finder could treat a single file as two copies. Please keep backups of important files. Extract the zip and run `Kur.cmd` to install, or run the `.exe` directly.
