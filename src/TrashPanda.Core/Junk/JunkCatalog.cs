using TrashPanda.Core.Localization;
namespace TrashPanda.Core.Junk;

/// <summary>Uygulamanın tanıdığı çöp kategorileri.</summary>
public static class JunkCatalog
{
    public static IReadOnlyList<JunkCategory> All { get; } = Build();

    private static JunkTarget T(string path) => new(path);

    private static IEnumerable<JunkTarget> Chromium(string userDataDir)
    {
        foreach (var sub in new[] { "Cache", Loc.T("Code Cache"), "GPUCache", @"Service Worker\CacheStorage", @"Service Worker\ScriptCache" })
        {
            yield return T($@"{userDataDir}\*\{sub}");
            yield return T($@"{userDataDir}\{sub}");
        }
        yield return T($@"{userDataDir}\ShaderCache");
        yield return T($@"{userDataDir}\GrShaderCache");
        yield return T($@"{userDataDir}\GraphiteDawnCache");
    }

    private static IEnumerable<JunkTarget> Electron(string appDir) =>
        new[] { "Cache", Loc.T("Code Cache"), "GPUCache", @"Service Worker\CacheStorage", "DawnGraphiteCache", "DawnWebGPUCache" }
            .Select(s => T($@"{appDir}\{s}"));

    private static List<JunkCategory> Build()
    {
        string BrowserNote = Loc.T(" Şifreler, geçmiş, çerezler ve yer imleri silinmez. Tarayıcı açıksa kullanılan dosyalar atlanır.");

        return
        [
            // ---------------- Windows ----------------
            new()
            {
                Id = "user-temp", Group = "Windows", Name = Loc.T("Kullanıcı geçici dosyaları"),
                Description = Loc.T("Programların çalışırken oluşturduğu ve çoğu zaman silmeyi unuttuğu geçici dosyalar (%TEMP%). Son 24 saatte değişenler korunur."),
                Targets = [T("%TEMP%") with { MinAgeDays = 1, CheckLocation = true }],
            },
            new()
            {
                Id = "win-temp", Group = "Windows", Name = Loc.T("Windows geçici dosyaları"),
                Description = Loc.T("Windows ve servislerin geçici dosyaları (C:\\Windows\\Temp). Son 24 saatte değişenler korunur."),
                RequiresAdmin = true,
                Targets = [T(@"%WINDIR%\Temp") with { MinAgeDays = 1 }],
            },
            new()
            {
                Id = "wu-cache", Group = "Windows", Name = Loc.T("Windows Update indirme önbelleği"),
                Description = Loc.T("Zaten yüklenmiş güncellemelerin indirme dosyaları. Gerekirse Windows yeniden indirir."),
                RequiresAdmin = true,
                StopServices = ["wuauserv", "bits"], BlockedReason = WindowsUpdateState.BlockedReason,
                Targets = [T(@"%WINDIR%\SoftwareDistribution\Download")],
            },
            new()
            {
                Id = "delivery-opt", Group = "Windows", Name = Loc.T("Teslim İyileştirme önbelleği"),
                Description = Loc.T("Windows güncellemelerini diğer bilgisayarlarla paylaşmak için tutulan dosyalar. Silmek güvenlidir."),
                RequiresAdmin = true,
                Targets = [T(@"%WINDIR%\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache")],
            },
            new()
            {
                Id = "thumb-cache", Group = "Windows", Name = Loc.T("Küçük resim ve simge önbelleği"),
                Description = Loc.T("Dosya Gezgini'nin önizleme resimleri. Silinirse ilk açılışta yeniden oluşturulur. Gezgin açıkken bazıları kilitli olabilir."),
                Targets =
                [
                    T(@"%LOCALAPPDATA%\Microsoft\Windows\Explorer") with { FilePatterns = ["thumbcache_*.db", "iconcache_*.db"], Recursive = false },
                ],
            },
            new()
            {
                Id = "wer", Group = "Windows", Name = Loc.T("Windows hata raporları"),
                Description = Loc.T("Çöken programlar için oluşturulan ve Microsoft'a gönderilmek üzere bekleyen raporlar."),
                Targets =
                [
                    T(@"%PROGRAMDATA%\Microsoft\Windows\WER\ReportArchive"),
                    T(@"%PROGRAMDATA%\Microsoft\Windows\WER\ReportQueue"),
                    T(@"%PROGRAMDATA%\Microsoft\Windows\WER\Temp"),
                    T(@"%LOCALAPPDATA%\Microsoft\Windows\WER\ReportArchive"),
                    T(@"%LOCALAPPDATA%\Microsoft\Windows\WER\ReportQueue"),
                ],
            },
            new()
            {
                Id = "crash-dumps", Group = "Windows", Name = Loc.T("Çökme dökümleri"),
                Description = Loc.T("Mavi ekran ve program çökmelerinde oluşan bellek dökümleri. Yalnızca hata ayıklama için gerekir."),
                RequiresAdmin = true,
                Targets =
                [
                    T(@"%LOCALAPPDATA%\CrashDumps"),
                    T(@"%WINDIR%\Minidump"),
                    T(@"%WINDIR%\MEMORY.DMP") with { DeleteSelf = true },
                    T(@"%WINDIR%\LiveKernelReports") with { FilePatterns = ["*.dmp"] },
                ],
            },
            new()
            {
                Id = "win-logs", Group = "Windows", Name = Loc.T("Windows günlük dosyaları"),
                Description = Loc.T("Windows bileşen ve kurulum günlükleri. 7 günden eski olanlar silinir."),
                RequiresAdmin = true,
                Targets =
                [
                    T(@"%WINDIR%\Logs\CBS") with { FilePatterns = ["*.log", "*.cab"], MinAgeDays = 7 },
                    T(@"%WINDIR%\Logs\DISM") with { FilePatterns = ["*.log"], MinAgeDays = 7 },
                    T(@"%WINDIR%\Logs\WindowsUpdate") with { FilePatterns = ["*.etl"], MinAgeDays = 7 },
                ],
            },
            new()
            {
                Id = "recycle-bin", Group = "Windows", Name = Loc.T("Geri Dönüşüm Kutusu"),
                Description = Loc.T("Tüm sürücülerdeki Geri Dönüşüm Kutusu. Boşaltılınca içindeki dosyalar geri getirilemez."),
                Risk = RiskLevel.Caution, Kind = JunkKind.RecycleBin,
            },
            new()
            {
                Id = "windows-old", Group = "Windows", Name = Loc.T("Windows.old (eski Windows kurulumu)"),
                Description = Loc.T("Büyük Windows güncellemesinden sonra kalan eski sürüm. Silinirse önceki Windows sürümüne geri dönülemez. İçindeki Users klasöründe eski belge ve resimleriniz kalmış olabilir."),
                Warning = Loc.T("Windows.old\\Users klasöründe eski kurulumdan kalan kişisel dosyalarınız olabilir. Silmeden önce o klasöre bakın."),
                Risk = RiskLevel.Caution, RequiresAdmin = true,
                Targets = [T(@"%SYSTEMDRIVE%\Windows.old") with { DeleteSelf = true }],
            },

            // ---------------- Tarayıcılar ----------------
            new()
            {
                Id = "chrome", Group = Loc.T("Tarayıcılar"), Name = Loc.T("Google Chrome önbelleği"),
                Description = Loc.T("Web sitelerinin hızlı açılması için saklanan dosyalar.") + BrowserNote,
                Targets = [.. Chromium(@"%LOCALAPPDATA%\Google\Chrome\User Data")],
            },
            new()
            {
                Id = "edge", Group = Loc.T("Tarayıcılar"), Name = Loc.T("Microsoft Edge önbelleği"),
                Description = Loc.T("Web sitelerinin hızlı açılması için saklanan dosyalar.") + BrowserNote,
                Targets = [.. Chromium(@"%LOCALAPPDATA%\Microsoft\Edge\User Data")],
            },
            new()
            {
                Id = "brave", Group = Loc.T("Tarayıcılar"), Name = Loc.T("Brave önbelleği"),
                Description = Loc.T("Web sitelerinin hızlı açılması için saklanan dosyalar.") + BrowserNote,
                Targets = [.. Chromium(@"%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data")],
            },
            new()
            {
                Id = "opera", Group = Loc.T("Tarayıcılar"), Name = Loc.T("Opera / Opera GX önbelleği"),
                Description = Loc.T("Web sitelerinin hızlı açılması için saklanan dosyalar.") + BrowserNote,
                Targets =
                [
                    .. Chromium(@"%LOCALAPPDATA%\Opera Software\Opera Stable"),
                    .. Chromium(@"%LOCALAPPDATA%\Opera Software\Opera GX Stable"),
                ],
            },
            new()
            {
                Id = "firefox", Group = Loc.T("Tarayıcılar"), Name = Loc.T("Mozilla Firefox önbelleği"),
                Description = Loc.T("Web sitelerinin hızlı açılması için saklanan dosyalar.") + BrowserNote,
                Targets =
                [
                    T(@"%LOCALAPPDATA%\Mozilla\Firefox\Profiles\*\cache2"),
                    T(@"%LOCALAPPDATA%\Mozilla\Firefox\Profiles\*\startupCache"),
                    T(@"%LOCALAPPDATA%\Mozilla\Firefox\Profiles\*\thumbnails"),
                ],
            },

            // ---------------- Oyun ve grafik ----------------
            new()
            {
                Id = "d3d-cache", Group = Loc.T("Oyun ve Grafik"), Name = Loc.T("DirectX gölgelendirici önbelleği"),
                Description = Loc.T("Oyunlar için önceden derlenmiş grafik gölgelendiricileri. Silinirse oyunlar ilk açılışta biraz yavaş yüklenebilir."),
                Targets = [T(@"%LOCALAPPDATA%\D3DSCache")],
            },
            new()
            {
                Id = "nvidia-cache", Group = Loc.T("Oyun ve Grafik"), Name = Loc.T("NVIDIA gölgelendirici önbelleği"),
                Description = Loc.T("NVIDIA sürücüsünün oyunlar için tuttuğu gölgelendirici önbelleği. Gerektiğinde yeniden oluşturulur."),
                Targets =
                [
                    T(@"%LOCALAPPDATA%\NVIDIA\DXCache"),
                    T(@"%LOCALAPPDATA%\NVIDIA\GLCache"),
                    T(@"%LOCALAPPDATA%\NVIDIA Corporation\NV_Cache"),
                    T(@"%PROGRAMDATA%\NVIDIA Corporation\NV_Cache"),
                ],
            },
            new()
            {
                Id = "amd-cache", Group = Loc.T("Oyun ve Grafik"), Name = Loc.T("AMD gölgelendirici önbelleği"),
                Description = Loc.T("AMD sürücüsünün oyunlar için tuttuğu gölgelendirici önbelleği. Gerektiğinde yeniden oluşturulur."),
                Targets =
                [
                    T(@"%LOCALAPPDATA%\AMD\DxCache"),
                    T(@"%LOCALAPPDATA%\AMD\DxcCache"),
                    T(@"%LOCALAPPDATA%\AMD\GLCache"),
                    T(@"%LOCALAPPDATA%\AMD\VkCache"),
                ],
            },
            new()
            {
                Id = "steam-web", Group = Loc.T("Oyun ve Grafik"), Name = Loc.T("Steam web önbelleği ve günlükleri"),
                Description = Loc.T("Steam mağaza sayfalarının önbelleği ve günlük dosyaları. Oyunlarınıza dokunulmaz."),
                Targets =
                [
                    T(@"%LOCALAPPDATA%\Steam\htmlcache"),
                    T(@"{STEAM}\appcache\httpcache"),
                    T(@"{STEAM}\logs"),
                    T(@"{STEAM}\dumps"),
                ],
            },
            new()
            {
                Id = "steam-shader", Group = Loc.T("Oyun ve Grafik"), Name = Loc.T("Steam gölgelendirici önbelleği"),
                Description = Loc.T("Steam oyunları için indirilen/derlenen gölgelendiriciler. Silinirse oyunlar ilk açılışta takılabilir ve yeniden derler."),
                Risk = RiskLevel.Caution,
                Targets = [T(@"{STEAM}\steamapps\shadercache")],
            },

            // ---------------- Uygulamalar ----------------
            new()
            {
                Id = "discord", Group = Loc.T("Uygulamalar"), Name = Loc.T("Discord önbelleği"),
                Description = Loc.T("Discord'un resim ve sayfa önbelleği. Mesajlarınız silinmez."),
                Targets = [.. Electron(@"%APPDATA%\discord")],
            },
            new()
            {
                Id = "teams-classic", Group = Loc.T("Uygulamalar"), Name = Loc.T("Microsoft Teams (klasik) önbelleği"),
                Description = Loc.T("Klasik Teams uygulamasının önbelleği. Sohbetleriniz sunucuda durur, silinmez."),
                Targets = [.. Electron(@"%APPDATA%\Microsoft\Teams"), T(@"%APPDATA%\Microsoft\Teams\tmp")],
            },
            new()
            {
                Id = "vscode", Group = Loc.T("Uygulamalar"), Name = Loc.T("Visual Studio Code önbelleği"),
                Description = Loc.T("VS Code'un önbellek dosyaları ve indirilmiş eklenti paketleri. Ayarlarınız ve eklentileriniz silinmez."),
                Targets = [.. Electron(@"%APPDATA%\Code"), T(@"%APPDATA%\Code\CachedData"), T(@"%APPDATA%\Code\CachedExtensionVSIXs")],
            },
            new()
            {
                Id = "spotify", Group = Loc.T("Uygulamalar"), Name = Loc.T("Spotify önbelleği"),
                Description = Loc.T("Çalınan şarkıların önbelleği. Çevrimdışı indirilmiş şarkılar varsa yeniden indirmeniz gerekebilir."),
                Risk = RiskLevel.Caution,
                Targets = [T(@"%LOCALAPPDATA%\Spotify\Storage"), T(@"%LOCALAPPDATA%\Spotify\Data")],
            },

            // ---------------- Geliştirici ----------------
            new()
            {
                Id = "npm", Group = Loc.T("Geliştirici"), Name = Loc.T("npm önbelleği"),
                Description = Loc.T("Node.js paket yöneticisinin indirme önbelleği. Gerektiğinde yeniden indirilir."),
                Targets = [T(@"%LOCALAPPDATA%\npm-cache")],
            },
            new()
            {
                Id = "yarn", Group = Loc.T("Geliştirici"), Name = Loc.T("Yarn önbelleği"),
                Description = Loc.T("Yarn paket yöneticisinin indirme önbelleği. Gerektiğinde yeniden indirilir."),
                Targets = [T(@"%LOCALAPPDATA%\Yarn\Cache")],
            },
            new()
            {
                Id = "pip", Group = Loc.T("Geliştirici"), Name = Loc.T("pip önbelleği"),
                Description = Loc.T("Python paket yöneticisinin indirme önbelleği. Gerektiğinde yeniden indirilir."),
                Targets = [T(@"%LOCALAPPDATA%\pip\cache")],
            },
            new()
            {
                Id = "nuget", Group = Loc.T("Geliştirici"), Name = Loc.T("NuGet paket deposu"),
                Description = Loc.T(".NET projelerinin indirdiği paketler. Silinirse projeler bir sonraki derlemede paketleri yeniden indirir."),
                Risk = RiskLevel.Caution,
                Targets = [T(@"%USERPROFILE%\.nuget\packages")],
            },
            new()
            {
                Id = "gradle", Group = Loc.T("Geliştirici"), Name = Loc.T("Gradle önbelleği"),
                Description = Loc.T("Java/Android projelerinin indirdiği bağımlılıklar. Bir sonraki derlemede yeniden indirilir."),
                Risk = RiskLevel.Caution,
                Targets = [T(@"%USERPROFILE%\.gradle\caches")],
            },

            // ---------------- Kullanıcı ----------------
            new()
            {
                Id = "old-installers", Group = Loc.T("Kullanıcı"), Name = Loc.T("İndirilenler'deki eski kurulum dosyaları"),
                Description = Loc.T("İndirilenler klasöründe 30 günden eski .exe / .msi kurulum dosyaları. Programlar zaten kuruluysa genelde gereksizdir."),
                Risk = RiskLevel.Caution,
                Targets = [T("{DOWNLOADS}") with { FilePatterns = ["*.exe", "*.msi", "*.msix"], Recursive = false, MinAgeDays = 30, AllowDownloads = true }],
            },
        ];
    }
}
