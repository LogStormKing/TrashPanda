using TrashPanda.Core.Localization;
using TrashPanda.Core.Scanning;

namespace TrashPanda.Core.Knowledge;

public enum Verdict
{
    /// <summary>Silinebilir; gerekirse yeniden oluşur.</summary>
    Deletable,
    /// <summary>Silinebilir ama dikkat edilmeli / yan etkisi var.</summary>
    Caution,
    /// <summary>Elle silinmemeli; uygun araçla yönetilmeli.</summary>
    Keep,
    /// <summary>Kişisel veri; kullanıcı karar verir.</summary>
    Personal,
}

/// <summary>"Bu nedir?" açıklaması.</summary>
public sealed record ItemInfo(string Title, string Description, Verdict Verdict, string? Advice = null)
{
    public string VerdictText => Verdict switch
    {
        Verdict.Deletable => Loc.T("Silinebilir"),
        Verdict.Caution => Loc.T("Dikkatli olun"),
        Verdict.Keep => Loc.T("Elle silmeyin"),
        Verdict.Personal => Loc.T("Kişisel veri"),
        _ => "",
    };
}

/// <summary>Bilinen klasör ve dosyalar için açıklama veritabanı.</summary>
public static class KnownItems
{
    /// <param name="CoversContents">Açıklama, klasörün içindeki her şey için de geçerli mi (ör. .git)?</param>
    private sealed record Rule(Func<string, string, bool, bool> Match, ItemInfo Info, bool CoversContents = false);

    private static readonly List<Rule> Rules = BuildRules();

    /// <summary>Yol için bilinen bir açıklama varsa döndürür.</summary>
    public static ItemInfo? Describe(string fullPath, bool isDirectory)
    {
        if (string.IsNullOrEmpty(fullPath)) return null;
        var path = fullPath.TrimEnd('\\');
        var name = Path.GetFileName(path);
        if (name.Length == 0) name = path;

        foreach (var rule in Rules)
            if (rule.Match(path, name, isDirectory)) return rule.Info;

        return isDirectory ? null : DescribeByExtension(name);
    }

    /// <summary>
    /// Öğenin kendisi ya da içinde durduğu klasör "Elle silmeyin" ise açıklaması; değilse null.
    /// .git içindeki tek bir dosyayı silmek de projenin geçmişini bozar.
    /// </summary>
    public static ItemInfo? DescribeKeep(string fullPath, bool isDirectory)
    {
        if (Describe(fullPath, isDirectory) is { Verdict: Verdict.Keep } own) return own;
        for (var dir = Path.GetDirectoryName(fullPath.TrimEnd('\\')); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            if (Rules.FirstOrDefault(r => r.CoversContents && r.Match(dir, Path.GetFileName(dir), true)) is { } rule) return rule.Info;
        return null;
    }

    // -------------------------------------------------------------- Kural yardımcıları

    private static string Env(string s) => Environment.ExpandEnvironmentVariables(s).TrimEnd('\\');

    private static bool Under(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);

    private static Rule ExactPath(string envPath, ItemInfo info)
    {
        var p = Env(envPath);
        return new((path, _, _) => path.Equals(p, StringComparison.OrdinalIgnoreCase), info);
    }

    private static Rule UnderPath(string envPath, ItemInfo info)
    {
        var p = Env(envPath);
        return new((path, _, _) => Under(path, p), info);
    }

    private static Rule DirName(string name, ItemInfo info) =>
        new((_, n, isDir) => isDir && n.Equals(name, StringComparison.OrdinalIgnoreCase), info);

    private static Rule FileName(string name, ItemInfo info) =>
        new((_, n, isDir) => !isDir && n.Equals(name, StringComparison.OrdinalIgnoreCase), info);

    private static Rule Contains(string fragment, bool? dir, ItemInfo info) =>
        new((path, _, isDir) => (dir is null || dir == isDir) && path.Contains(fragment, StringComparison.OrdinalIgnoreCase), info);

    private static List<Rule> BuildRules()
    {
        const Verdict D = Verdict.Deletable, C = Verdict.Caution, K = Verdict.Keep, P = Verdict.Personal;

        return
        [
            // ---------------- Windows sistem dosyaları
            FileName("pagefile.sys", new(Loc.T("Sayfa dosyası (sanal bellek)"),
                Loc.T("RAM yetmediğinde Windows'un kullandığı disk alanı. Silinemez."), K,
                Loc.T("Boyutunu küçültmek için: Sistem > Gelişmiş sistem ayarları > Performans > Gelişmiş > Sanal bellek."))),
            FileName("hiberfil.sys", new(Loc.T("Hazırda bekletme dosyası"),
                Loc.T("Hazırda bekletme ve hızlı başlatma için RAM içeriğinin kaydedildiği dosya. RAM boyutuna yakın yer kaplar."), K,
                Loc.T("Hazırda bekletmeyi kullanmıyorsanız yönetici komut isteminde 'powercfg /hibernate off' ile kaldırılabilir."))),
            FileName("swapfile.sys", new(Loc.T("Uygulama takas dosyası"),
                Loc.T("Microsoft Store uygulamalarının askıya alınması için kullanılır. Windows yönetir; silinemez."), K)),
            FileName("MEMORY.DMP", new(Loc.T("Bellek dökümü"),
                Loc.T("Mavi ekran hatasında oluşturulan tam bellek dökümü. Yalnızca hata ayıklama için gerekir."), D,
                Loc.T("'Çöp Dosyalar > Çökme dökümleri' ile temizlenebilir."))),
            FileName("DumpStack.log.tmp", new(Loc.T("Önyükleme günlüğü"), Loc.T("Windows'un açılışta kullandığı küçük bir günlük dosyası."), K)),
            DirName("$Recycle.Bin", new(Loc.T("Geri Dönüşüm Kutusu"),
                Loc.T("Silinen dosyalar Çöp Kutusu boşaltılana kadar burada bekler."), D, Loc.T("'Çöp Dosyalar > Geri Dönüşüm Kutusu' ile boşaltın."))),
            new((p, n, isDir) => isDir && n.StartsWith("$", StringComparison.Ordinal) && !n.Equals("$Extend", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(p)?.Length <= 3,
                new(Loc.T("Windows kurulum ve kurtarma klasörü"),
                    Loc.T("Windows'un güncelleme, kurulum ya da kurtarma için oluşturduğu klasör."), K,
                    Loc.T("Elle silmeyin; gereksizse Windows Disk Temizleme kaldırır."))),
            new((p, n, _) => n.StartsWith("$", StringComparison.Ordinal) && Path.GetDirectoryName(p)?.Length <= 3,
                new(Loc.T("NTFS sistem dosyası"),
                    Loc.T("Dosya sisteminin kendi kayıtları ($MFT: dosya tablosu, $LogFile: işlem günlüğü vb.). Windows yönetir."), K)),

            DirName(Loc.T("System Volume Information"), new(Loc.T("Sistem Geri Yükleme ve gölge kopyalar"),
                Loc.T("Geri yükleme noktaları ve birim gölge kopyaları burada tutulur. Çok yer kaplayabilir."), K,
                Loc.T("Boyutu 'Sistem Koruması' ayarlarından sınırlanabilir ya da eski geri yükleme noktaları silinebilir."))),
            DirName("Windows.old", new(Loc.T("Eski Windows kurulumu"),
                Loc.T("Büyük güncellemeden sonra kalan önceki Windows. Silinirse önceki sürüme geri dönülemez. İçindeki Users klasöründe eski kişisel dosyalarınız kalmış olabilir."), C,
                Loc.T("'Çöp Dosyalar > Windows.old' (yönetici) ya da Windows Disk Temizleme ile kaldırın."))),
            DirName("TrashPanda.Karantina", new(Loc.T("TrashPanda karantinası"),
                Loc.T("Bu uygulamanın karantinaya aldığı dosyalar. Ayarlardaki süre dolunca otomatik silinir; USB ve ağ sürücülerindekiler silinmez."), K, Loc.T("'Karantina' sekmesinden yönetin."))),
            UnderPath(@"%LOCALAPPDATA%\TrashPanda\Karantina", new(Loc.T("TrashPanda karantinası"),
                Loc.T("Bu uygulamanın karantinaya aldığı dosyalar. Ayarlardaki süre dolunca otomatik silinir; USB ve ağ sürücülerindekiler silinmez."), K, Loc.T("'Karantina' sekmesinden yönetin."))),

            ExactPath(@"%WINDIR%\WinSxS", new(Loc.T("Windows bileşen deposu (WinSxS)"),
                Loc.T("Windows'un tüm bileşen sürümleri. Dosyaların çoğu başka yerlere bağlıdır (hard link), bu yüzden gerçekte göründüğünden az yer kaplar."), K,
                Loc.T("Asla elle silmeyin. Küçültmek için yönetici olarak: 'Dism /Online /Cleanup-Image /StartComponentCleanup'."))),
            ExactPath(@"%WINDIR%\Installer", new(Loc.T("Windows Installer önbelleği"),
                Loc.T("Yüklü programların kaldırılması ve onarılması için gereken .msi/.msp dosyaları."), K,
                Loc.T("Elle silmek programların kaldırılmasını ve güncellenmesini bozar."))),
            ExactPath(@"%WINDIR%\SoftwareDistribution", new(Loc.T("Windows Update deposu"),
                Loc.T("Güncelleme indirmeleri ve geçmişi."), C, Loc.T("İndirme önbelleği 'Çöp Dosyalar > Windows Update' ile güvenle temizlenebilir."))),
            ExactPath(@"%WINDIR%\System32\DriverStore", new(Loc.T("Sürücü deposu"),
                Loc.T("Yüklü tüm donanım sürücülerinin kopyaları. Eski sürücü sürümleri yer kaplayabilir."), K,
                Loc.T("Eski sürücüleri Windows Disk Temizleme > 'Aygıt sürücüsü paketleri' ile kaldırın."))),
            ExactPath(@"%WINDIR%\Temp", new(Loc.T("Windows geçici dosyaları"), Loc.T("Windows ve servislerin geçici dosyaları."), D,
                Loc.T("'Çöp Dosyalar > Windows geçici dosyaları' ile temizleyin."))),
            ExactPath(@"%WINDIR%\Prefetch", new(Loc.T("Önceden getirme verileri"),
                Loc.T("Programların daha hızlı açılması için Windows'un tuttuğu küçük dosyalar."), K, Loc.T("Silmek bilgisayarı geçici olarak yavaşlatır, yer kazandırmaz."))),
            UnderPath(@"%WINDIR%", new(Loc.T("Windows klasörü"), Loc.T("İşletim sisteminin kendisi."), K,
                Loc.T("Elle silmeyin. Güvenli temizlik için 'Çöp Dosyalar' sekmesini kullanın."))),

            // ---------------- Program klasörleri
            ExactPath(@"%ProgramFiles%\WindowsApps", new(Loc.T("Microsoft Store uygulamaları"),
                Loc.T("Store'dan yüklenen uygulama ve oyunlar."), K, Loc.T("'Programlar' sekmesinden Store uygulaması olarak kaldırın."))),
            ExactPath(@"%ProgramFiles%", new(Loc.T("Program Files"), Loc.T("64 bit programların kurulu olduğu klasör."), K,
                Loc.T("Programları 'Programlar' sekmesinden kaldırın."))),
            ExactPath(@"%ProgramFiles(x86)%", new(Loc.T("Program Files (x86)"), Loc.T("32 bit programların kurulu olduğu klasör."), K,
                Loc.T("Programları 'Programlar' sekmesinden kaldırın."))),
            ExactPath(@"%ProgramData%\Package Cache", new(Loc.T("Kurulum paketi önbelleği"),
                Loc.T("Visual Studio, .NET ve diğer kurulumların onarım/kaldırma için sakladığı paketler."), K,
                Loc.T("Silinirse ilgili programlar kaldırılamayabilir ya da güncellenemeyebilir."))),
            ExactPath(@"%ProgramData%", new("ProgramData", Loc.T("Programların tüm kullanıcılar için ortak verileri ve ayarları."), K)),

            // ---------------- Kullanıcı profili
            ExactPath(@"%LOCALAPPDATA%\Temp", new(Loc.T("Kullanıcı geçici dosyaları"), Loc.T("Programların geçici dosyaları."), D,
                Loc.T("'Çöp Dosyalar > Kullanıcı geçici dosyaları' ile temizleyin."))),
            ExactPath(@"%LOCALAPPDATA%\Packages", new(Loc.T("Store uygulama verileri"),
                Loc.T("Microsoft Store uygulamalarının ayarları, önbellekleri ve verileri."), K,
                Loc.T("Uygulamayı kaldırınca verisi de silinir ('Programlar' sekmesi)."))),
            ExactPath(@"%LOCALAPPDATA%", new("AppData\\Local", Loc.T("Programların bu bilgisayara özel verileri ve önbellekleri."), C,
                Loc.T("İçindeki klasörlere tek tek bakın; programı kaldırdıysanız kalan klasörü silebilirsiniz."))),
            ExactPath(@"%APPDATA%", new("AppData\\Roaming", Loc.T("Programların ayarları ve kullanıcı verileri."), C)),
            UnderPath(@"%LOCALAPPDATA%\wsl", new(Loc.T("WSL (Linux) sanal diski"),
                Loc.T("Windows Alt Sistemi için Linux'un sanal diski (ext4.vhdx). İçindeki Linux dosyaları silinse bile dosya kendiliğinden küçülmez."), C,
                Loc.T("Silmeyin; 'wsl --manage <dağıtım> --set-sparse true' ya da 'Optimize-VHD' ile küçültün. Dağıtımı kaldırmak için 'wsl --unregister'."))),
            UnderPath(@"%LOCALAPPDATA%\Docker", new(Loc.T("Docker verileri"),
                Loc.T("Docker Desktop'ın imajları, konteynerleri ve sanal diski."), C, Loc.T("'docker system prune -a' ile kullanılmayan imajları temizleyin."))),
            Contains(@"\.ollama\models", null, new(Loc.T("Ollama yapay zeka modelleri"),
                Loc.T("Yerel olarak indirilmiş dil modelleri. Her biri birkaç GB olabilir."), C, Loc.T("Kullanmadığınız modelleri 'ollama rm <model>' ile silin."))),
            Contains(@"\.cache\huggingface", null, new(Loc.T("Hugging Face model önbelleği"),
                Loc.T("İndirilmiş yapay zeka modelleri ve veri setleri."), C, Loc.T("Gerekirse yeniden indirilir; 'huggingface-cli delete-cache' ile yönetin."))),
            UnderPath(@"%USERPROFILE%\.nuget\packages", new(Loc.T("NuGet paket deposu"), ".NET projelerinin indirdiği paketler.", D,
                Loc.T("Silinirse projeler bir sonraki derlemede yeniden indirir."))),
            UnderPath(@"%USERPROFILE%\.gradle", new(Loc.T("Gradle önbelleği"), Loc.T("Java/Android projelerinin bağımlılıkları."), D,
                Loc.T("'Çöp Dosyalar > Gradle' ile temizlenebilir."))),
            UnderPath(@"%LOCALAPPDATA%\npm-cache", new(Loc.T("npm önbelleği"), Loc.T("Node.js paket önbelleği."), D)),
            UnderPath(@"%LOCALAPPDATA%\pip", new(Loc.T("pip önbelleği"), Loc.T("Python paket önbelleği."), D)),
            ExactPath(@"%USERPROFILE%\Downloads", new(Loc.T("İndirilenler"), Loc.T("İnternetten indirdiğiniz dosyalar."), P,
                Loc.T("Eski kurulum dosyaları ve büyük arşivler genelde silinebilir; 'En Büyük Dosyalar' sekmesine bakın."))),
            ExactPath(@"%USERPROFILE%\OneDrive", new("OneDrive", Loc.T("Buluta eşitlenen dosyalar. Yalnızca bulutta duranlar diskte yer kaplamaz."), P,
                Loc.T("Yer açmak için dosyaya sağ tıklayıp 'Yer aç' seçin."))),
            ExactPath(@"%SystemDrive%\Users", new(Loc.T("Kullanıcılar"), Loc.T("Bu bilgisayardaki tüm kullanıcı hesaplarının klasörleri (belgeler, masaüstü, program verileri)."), P,
                Loc.T("Klasörü değil, içindeki gereksiz dosyaları temizleyin."))),
            ExactPath(@"%USERPROFILE%",new(Loc.T("Kullanıcı klasörü"), Loc.T("Belgeleriniz, masaüstünüz, indirdikleriniz ve program verileriniz."), P)),

            // ---------------- Oyun platformları
            Contains(@"\steamapps\shadercache", true, new(Loc.T("Steam gölgelendirici önbelleği"),
                Loc.T("Oyunlar için derlenmiş gölgelendiriciler. Silinirse oyun ilk açılışta yeniden derler."), D)),
            Contains(@"\steamapps\downloading", true, new(Loc.T("Steam yarım indirmeler"), Loc.T("Devam eden ya da yarıda kalmış oyun indirmeleri."), C)),
            Contains(@"\steamapps\workshop", true, new(Loc.T("Steam Atölyesi içerikleri"), Loc.T("Abone olduğunuz modlar ve haritalar."), C,
                Loc.T("Steam'den abonelikten çıkınca silinir."))),
            Contains(@"\steamapps\common", true, new(Loc.T("Steam oyunları"), Loc.T("Yüklü Steam oyunlarının dosyaları."), K,
                Loc.T("Oyunu Steam'den ya da 'Programlar' sekmesinden kaldırın; klasörü elle silmeyin."))) with { CoversContents = true },
            DirName("SteamLibrary", new(Loc.T("Steam kütüphanesi"), Loc.T("Steam oyunlarının yüklü olduğu kütüphane klasörü."), K,
                Loc.T("Oyunları Steam üzerinden kaldırın."))) with { CoversContents = true },
            Contains(@"\Epic Games\", true, new(Loc.T("Epic Games oyunları"), Loc.T("Epic Games Launcher ile yüklenen oyunlar."), K,
                Loc.T("Oyunları Epic Games Launcher'dan kaldırın."))) with { CoversContents = true },
            Contains(@"\Riot Games\", true, new(Loc.T("Riot Games oyunları"), Loc.T("Valorant, League of Legends gibi Riot oyunları."), K,
                Loc.T("Riot Client ya da 'Programlar' sekmesinden kaldırın."))) with { CoversContents = true },
            DirName("XboxGames", new(Loc.T("Xbox / Game Pass oyunları"), Loc.T("Xbox uygulamasıyla yüklenen oyunlar."), K,
                Loc.T("Xbox uygulamasından ya da 'Programlar' sekmesinden kaldırın."))) with { CoversContents = true },

            // ---------------- Geliştirici klasörleri (her yerde)
            DirName("node_modules", new(Loc.T("node_modules (Node.js bağımlılıkları)"),
                Loc.T("Bir JavaScript projesinin indirilmiş paketleri. 'npm install' ile yeniden oluşturulur."), D,
                Loc.T("Üzerinde çalışmadığınız projelerde güvenle silinebilir."))),
            DirName(".git", new(Loc.T("Git deposu"), Loc.T("Projenin tüm sürüm geçmişi."), K, Loc.T("Silinirse projenin geçmişi kaybolur."))) with { CoversContents = true },
            DirName("__pycache__", new(Loc.T("Python önbelleği"), Loc.T("Derlenmiş Python dosyaları. Otomatik yeniden oluşur."), D)),
            DirName(".venv", new(Loc.T("Python sanal ortamı"), Loc.T("Projenin Python paketleri. Yeniden oluşturulabilir."), C)),
            DirName("venv", new(Loc.T("Python sanal ortamı"), Loc.T("Projenin Python paketleri. Yeniden oluşturulabilir."), C)),
            DirName(".gradle", new(Loc.T("Gradle proje önbelleği"), Loc.T("Proje derleme önbelleği. Yeniden oluşturulur."), D)),
            // "target" sıradan bir klasör adı da olabilir: yalnızca yanında proje dosyası varsa derleme çıktısıdır.
            new((p, n, isDir) => isDir && n.Equals("target", StringComparison.OrdinalIgnoreCase) &&
                    new[] { "Cargo.toml", "pom.xml", "build.sbt" }.Any(f => File.Exists(Path.Join(Path.GetDirectoryName(p), f))), new(Loc.T("Derleme çıktısı (target)"), Loc.T("Rust/Java projesinin derleme çıktıları. Yeniden derlenerek oluşur."), C)),
        ];
    }

    private static ItemInfo? DescribeByExtension(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".iso" or ".img" => new(Loc.T("Disk imajı"), Loc.T("CD/DVD ya da USB kurulum imajı."), Verdict.Caution,
                Loc.T("Kurulumu yaptıysanız ve tekrar gerekmeyecekse silebilirsiniz.")),
            ".vhd" or ".vhdx" or ".vmdk" or ".vdi" or ".qcow2" => new(Loc.T("Sanal makine diski"),
                Loc.T("Bir sanal makinenin (Hyper-V, VirtualBox, VMware, WSL, Docker) diski."), Verdict.Caution,
                Loc.T("Sanal makineyi kendi programından silin; dosyayı elle silmek makineyi bozar.")),
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => new(Loc.T("Arşiv dosyası"), Loc.T("Sıkıştırılmış dosya arşivi."), Verdict.Personal,
                Loc.T("İçeriğini zaten çıkardıysanız arşivi silebilirsiniz.")),
            ".exe" or ".msi" or ".msix" => new(Loc.T("Program / kurulum dosyası"), Loc.T("Çalıştırılabilir dosya ya da kurulum paketi."), Verdict.Caution,
                Loc.T("İndirilenler klasöründeyse ve program kuruluysa genelde silinebilir.")),
            ".dmp" => new(Loc.T("Çökme dökümü"), Loc.T("Program çöktüğünde oluşan bellek dökümü."), Verdict.Deletable),
            ".etl" => new(Loc.T("Günlük dosyası"), Loc.T("Programların yazdığı kayıt dosyası."), Verdict.Deletable),
            ".log" => new(Loc.T("Günlük dosyası"), Loc.T("Programların yazdığı kayıt dosyası. Bazı veritabanlarında .log dosyası verinin bir parçasıdır."), Verdict.Caution,
                Loc.T("Hangi programa ait olduğunu bilmiyorsanız silmeyin; program açıkken hiç silmeyin.")),
            ".tmp" or ".temp" => new(Loc.T("Geçici dosya"), Loc.T("Programların geçici dosyası."), Verdict.Deletable),
            ".bak" or ".old" => new(Loc.T("Yedek dosya"), Loc.T("Eski bir dosyanın yedeği."), Verdict.Caution),
            ".safetensors" or ".gguf" or ".ckpt" or ".pt" or ".pth" or ".onnx" => new(Loc.T("Yapay zeka modeli"),
                Loc.T("Eğitilmiş bir yapay zeka modelinin ağırlıkları. Genelde birkaç GB'tır."), Verdict.Caution,
                Loc.T("Kullanmıyorsanız silebilirsiniz; gerekirse yeniden indirilir.")),
            ".bag" or ".mcap" or ".db3" => new(Loc.T("ROS kayıt dosyası"), Loc.T("Robot/sensör verisi kaydı (ROS bag)."), Verdict.Personal),
            ".mp4" or ".mkv" or ".mov" or ".avi" => new("Video", Loc.T("Video dosyası."), Verdict.Personal),
            ".crdownload" or ".part" => new(Loc.T("Yarım kalmış indirme"), Loc.T("Tamamlanmamış bir tarayıcı indirmesi."), Verdict.Deletable),
            _ => FileTypeCatalog.GetKey(ext) == "Oyun verisi"
                ? new(Loc.T("Oyun verisi"), Loc.T("Bir oyunun veri dosyası."), Verdict.Keep, Loc.T("Oyunu kendi başlatıcısından kaldırın."))
                : null,
        };
    }
}
