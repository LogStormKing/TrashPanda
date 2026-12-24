using TrashPanda.Core.Localization;
using Microsoft.Win32;
using TrashPanda.Core.Drives;
using TrashPanda.Core.Scanning;
using TrashPanda.Core.Util;

namespace TrashPanda.Core.Advice;

public enum SuggestionKind { Move, Compress, Setting, Archive }

public enum SuggestionAction
{
    /// <summary>Konumu Dosya Gezgini'nde aç.</summary>
    OpenPath,
    /// <summary>Bir Windows ayar sayfasını ya da programı aç (Target).</summary>
    OpenTarget,
    /// <summary>Klasörü NTFS (WOF) ile sıkıştır.</summary>
    Compress,
}

public sealed class Suggestion
{
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required SuggestionKind Kind { get; init; }
    /// <summary>Açılacak tahmini alan (bayt). Taşımada kaynak sürücüde açılan alan.</summary>
    public long EstimatedBytes { get; init; }
    public bool EstimateIsRough { get; init; }
    public string? Path { get; init; }
    public SuggestionAction Action { get; init; } = SuggestionAction.OpenPath;
    public string ActionText { get; init; } = Loc.T("Konumu aç");
    public string? Target { get; init; }
    /// <summary>Kullanıcının kopyalayıp çalıştırabileceği komut (varsa).</summary>
    public string? Command { get; init; }
    public bool NeedsAdmin { get; init; }

    public string KindText => Kind switch
    {
        SuggestionKind.Move => Loc.T("Taşıma"),
        SuggestionKind.Compress => Loc.T("Sıkıştırma"),
        SuggestionKind.Setting => Loc.T("Ayar"),
        _ => Loc.T("Arşivleme"),
    };
}

/// <summary>Tarama sonuçlarına bakarak disk alanı açmak için taşıma, sıkıştırma ve ayar önerileri üretir.</summary>
public static class Advisor
{
    private const long GB = 1024L * 1024 * 1024;

    /// <param name="available">Taşınabilecek sürücüler; verilmezse bilgisayardaki sürücüler okunur.</param>
    public static List<Suggestion> Analyze(IReadOnlyList<ScanResult> results, IReadOnlyList<DriveSummary>? available = null)
    {
        var list = new List<Suggestion>();
        available ??= DriveService.GetDrives();

        foreach (var r in results)
        {
            var d = r.Drive;
            // Taşınabilecek hedef: en çok boş alanı olan başka bir yerel sürücü.
            // Tek bir klasör de taranmış olabilir (C:\Oyunlar): yol değil sürücü karşılaştırılır.
            var other = available
                .Where(x => x.Type == DriveType.Fixed && !x.Letter.Equals(DriveLetter(d), StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.FreeSpace)
                .FirstOrDefault();
            bool tight = d.TotalSize > 0 && (double)d.FreeSpace / d.TotalSize < 0.20;
            string? moveTo = other is not null && other.FreeSpace > 20 * GB ? other.Letter : null;

            AddGameSuggestions(list, r, tight, moveTo);
            AddUserFolderSuggestions(list, r, tight, moveTo);
            AddToolDataSuggestions(list, r, moveTo);
            AddSystemSettingSuggestions(list, r);
            AddOldFilesSuggestion(list, r);
        }

        return list.OrderByDescending(s => s.EstimatedBytes).ToList();
    }

    // ------------------------------------------------------------------ Yardımcılar

    private static IEnumerable<DirNode> FindByName(DirNode root, string name, int maxDepth)
    {
        var stack = new Stack<(DirNode, int)>();
        stack.Push((root, 0));
        while (stack.Count > 0)
        {
            var (n, depth) = stack.Pop();
            if (n.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && depth > 0) { yield return n; continue; }
            if (depth < maxDepth)
                foreach (var c in n.Children)
                    if (c.Size > GB / 4) stack.Push((c, depth + 1));
        }
    }

    private static string Fmt(long b) => SizeFormatter.Format(b);

    /// <summary>Taranan yer bir klasör olsa da içinde durduğu sürücü ("C:").</summary>
    private static string DriveLetter(DriveSummary d) => (Path.GetPathRoot(d.RootPath) ?? d.RootPath).TrimEnd('\\');

    // ------------------------------------------------------------------ Oyunlar

    private static void AddGameSuggestions(List<Suggestion> list, ScanResult r, bool tight, string? moveTo)
    {
        var games = new List<(DirNode Node, string Launcher)>();
        foreach (var steamapps in FindByName(r.Root, "steamapps", 4))
            if (steamapps.Children.FirstOrDefault(c => c.Name.Equals("common", StringComparison.OrdinalIgnoreCase)) is { } common)
                games.AddRange(common.Children.Select(g => (g, "Steam")));
        foreach (var epic in FindByName(r.Root, Loc.T("Epic Games"), 3))
            games.AddRange(epic.Children.Where(c => !c.Name.Equals("Launcher", StringComparison.OrdinalIgnoreCase)).Select(g => (g, Loc.T("Epic Games"))));
        foreach (var riot in FindByName(r.Root, Loc.T("Riot Games"), 2))
            games.AddRange(riot.Children.Where(c => !c.Name.StartsWith(Loc.T("Riot Client"), StringComparison.OrdinalIgnoreCase)).Select(g => (g, "Riot")));

        foreach (var (g, launcher) in games.Where(x => x.Node.Size >= 15 * GB).OrderByDescending(x => x.Node.Size).Take(6))
        {
            if (tight && moveTo is not null)
            {
                list.Add(new Suggestion
                {
                    Kind = SuggestionKind.Move,
                    Title = Loc.F("{0} oyununu {1} sürücüsüne taşıyın", g.Name, moveTo),
                    Description = launcher switch
                    {
                        "Steam" => Loc.F("{0} sürücüsü dolmak üzere. Steam'de oyuna sağ tıklayıp Özellikler > Yüklü Dosyalar > \"Kurulum klasörünü taşı\" ile {1} sürücüsündeki bir kütüphaneye taşıyabilirsiniz. Klasörü elle taşımayın; Steam bulamaz.", DriveLetter(r.Drive), moveTo),
                        "Epic Games" => Loc.F("{0} sürücüsü dolmak üzere. Epic Games'te doğrudan taşıma yok: oyunu kaldırıp {1} sürücüsüne yeniden kurun ya da klasörü taşıyıp Epic'te \"Yükle\" diyerek aynı klasörü gösterin (dosyaları doğrular, yeniden indirmez).", DriveLetter(r.Drive), moveTo),
                        _ => Loc.F("{0} sürücüsü dolmak üzere. Oyunu kendi başlatıcısından kaldırıp {1} sürücüsüne yeniden kurabilirsiniz.", DriveLetter(r.Drive), moveTo),
                    },
                    EstimatedBytes = g.Size,
                    Path = g.FullPath,
                });
            }
            else if (!Compressor.IsCompressed(g.FullPath))
            {
                list.Add(new Suggestion
                {
                    Kind = SuggestionKind.Compress,
                    Title = Loc.F("{0} klasörünü sıkıştırın", g.Name),
                    Description = Loc.T("Windows'un şeffaf dosya sıkıştırması (CompactOS / XPRESS) oyun dosyalarında genelde %10-40 yer kazandırır, oyun aynen çalışır ") +
                                  Loc.T("ve yükleme süresine etkisi çoğunlukla fark edilmez. Oyun güncellenince değişen dosyalar sıkıştırılmamış olarak yazılır; ara sıra tekrarlayın. ") +
                                  Loc.T("İstediğiniz zaman \"compact /u\" ile geri açılabilir."),
                    EstimatedBytes = g.Size / 5,
                    EstimateIsRough = true,
                    Path = g.FullPath,
                    Action = SuggestionAction.Compress,
                    ActionText = Loc.T("Sıkıştır"),
                    Command = $"compact /c /s:\"{g.FullPath}\" /i /q /exe:xpress8k",
                });
            }
        }
    }

    // ------------------------------------------------------------------ Kullanıcı klasörleri

    private static void AddUserFolderSuggestions(List<Suggestion> list, ScanResult r, bool tight, string? moveTo)
    {
        if (!tight || moveTo is null) return;
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var known = new (string Folder, string Name)[]
        {
            ("Downloads", Loc.T("İndirilenler")), ("Videos", Loc.T("Videolar")), ("Pictures", Loc.T("Resimler")), ("Documents", Loc.T("Belgeler")), ("Music", Loc.T("Müzik")),
        };
        foreach (var (folder, name) in known)
        {
            var node = r.Root.Find(Path.Join(profile, folder));
            if (node is null || node.Size < 10 * GB) continue;
            list.Add(new Suggestion
            {
                Kind = SuggestionKind.Move,
                Title = Loc.F("{0} klasörünü {1} sürücüsüne taşıyın", name, moveTo),
                Description = Loc.F("{0} klasörü {1} yer kaplıyor. Klasöre sağ tıklayıp Özellikler > Konum > Taşı ile {2} sürücüsüne alırsanız ", name, Fmt(node.Size), moveTo) +
                              Loc.T("Windows ve programlar yeni yeri otomatik kullanır."),
                EstimatedBytes = node.Size,
                Path = node.FullPath,
            });
        }
    }

    // ------------------------------------------------------------------ Geliştirici / yapay zeka araçları

    internal static void AddToolDataSuggestions(List<Suggestion> list, ScanResult r, string? moveTo)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        // Taşınacak uygun bir sürücü yoksa taşıma önerilmez.
        if (moveTo is not null) AddToolMoveSuggestions(list, r, profile, local, moveTo);

        var docker = r.Root.Find(Path.Join(local, "Docker", "wsl"));
        if (docker is { Size: >= 10 * GB })
            list.Add(new Suggestion
            {
                Kind = SuggestionKind.Setting,
                Title = Loc.T("Docker diskini küçültün"),
                Description = Loc.F("Docker Desktop'ın sanal diski {0}. \"docker system prune -a\" kullanılmayan imajları siler; ", Fmt(docker.Size)) +
                              Loc.T("Docker Desktop > Settings > Resources > Disk image location ile başka sürücüye taşıyabilirsiniz."),
                EstimatedBytes = docker.Size / 3,
                EstimateIsRough = true,
                Path = docker.FullPath,
                Command = Loc.T("docker system prune -a"),
            });
    }

    private static void AddToolMoveSuggestions(List<Suggestion> list, ScanResult r, string profile, string local, string target)
    {
        var ollama = r.Root.Find(Path.Join(profile, ".ollama", "models"));
        if (ollama is { Size: >= 5 * GB })
            list.Add(new Suggestion
            {
                Kind = SuggestionKind.Move,
                Title = Loc.F("Ollama modellerini {0} sürücüsüne taşıyın", target),
                Description = Loc.F("Ollama modelleri {0}. Klasörü taşıyıp OLLAMA_MODELS ortam değişkenini yeni yere ayarlayın, ardından Ollama'yı yeniden başlatın. ", Fmt(ollama.Size)) +
                              Loc.T("Kullanmadığınız modelleri \"ollama rm <model>\" ile silebilirsiniz."),
                EstimatedBytes = ollama.Size,
                Path = ollama.FullPath,
                Command = $"setx OLLAMA_MODELS \"{target}\\ollama\\models\"",
            });

        var hf = r.Root.Find(Path.Join(profile, ".cache", "huggingface"));
        if (hf is { Size: >= 5 * GB })
            list.Add(new Suggestion
            {
                Kind = SuggestionKind.Move,
                Title = Loc.F("Hugging Face önbelleğini {0} sürücüsüne taşıyın", target),
                Description = Loc.F("İndirilen modeller ve veri setleri {0}. HF_HOME ortam değişkenini başka bir sürücüye ayarlayıp klasörü oraya taşıyın. ", Fmt(hf.Size)) +
                              Loc.T("Gereksiz modelleri \"huggingface-cli delete-cache\" ile seçerek silebilirsiniz."),
                EstimatedBytes = hf.Size,
                Path = hf.FullPath,
                Command = $"setx HF_HOME \"{target}\\huggingface\"",
            });

        var avd = r.Root.Find(Path.Join(profile, ".android", "avd"));
        if (avd is { Size: >= 5 * GB })
            list.Add(new Suggestion
            {
                Kind = SuggestionKind.Move,
                Title = Loc.T("Android emülatörlerini taşıyın ya da silin"),
                Description = Loc.F("Android sanal cihazları {0}. Android Studio > Device Manager'dan kullanmadıklarınızı silin; ", Fmt(avd.Size)) +
                              Loc.T("ya da ANDROID_AVD_HOME ortam değişkeniyle başka sürücüye taşıyın."),
                EstimatedBytes = avd.Size,
                Path = avd.FullPath,
                Command = $"setx ANDROID_AVD_HOME \"{target}\\android\\avd\"",
            });

        // WSL sanal diskleri
        var wsl = r.Root.Find(Path.Join(local, "wsl"));
        if (wsl is not null)
        {
            foreach (var dist in wsl.Children.Where(c => c.Size >= 10 * GB))
            {
                var name = WslDistroName(dist.Name) ?? Loc.T("dağıtım");
                list.Add(new Suggestion
                {
                    Kind = SuggestionKind.Move,
                    Title = Loc.F("WSL ({0}) diskini {1} sürücüsüne taşıyın", name, target),
                    Description = Loc.F("WSL'in Linux diski (ext4.vhdx) {0}. Bu dosya kendiliğinden küçülmez; Linux içinde silinen dosyalar burada yer kaplamaya devam eder. ", Fmt(dist.Size)) +
                                  Loc.T("\"wsl --manage <ad> --move\" ile başka sürücüye taşıyabilir, \"--set-sparse true\" ile boş alanı geri verebilirsiniz."),
                    EstimatedBytes = dist.Size,
                    Path = dist.FullPath,
                    Command = $"wsl --shutdown && wsl --manage {name} --move \"{target}\\WSL\\{name}\"",
                });
            }
        }
    }

    private static string? WslDistroName(string guidFolder)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Lxss\{guidFolder}");
            return key?.GetValue("DistributionName") as string;
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------ Windows ayarları

    private static void AddSystemSettingSuggestions(List<Suggestion> list, ScanResult r)
    {
        var root = r.Drive.RootPath;

        var hiber = RootFileSize(root, "hiberfil.sys");
        if (hiber >= 4 * GB)
            list.Add(new Suggestion
            {
                Kind = SuggestionKind.Setting,
                Title = Loc.T("Hazırda bekletmeyi kapatın (kullanmıyorsanız)"),
                Description = Loc.F("hiberfil.sys {0} yer kaplıyor. Bilgisayarı hiç \"Hazırda Beklet\"e almıyorsanız kapatabilirsiniz. ", Fmt(hiber)) +
                              Loc.T("Not: bu, Hızlı Başlatma'yı da kapatır; açılış birkaç saniye uzayabilir. Yönetici komut isteminde çalıştırın."),
                EstimatedBytes = hiber,
                Path = root,
                Command = Loc.T("powercfg /h off"),
                NeedsAdmin = true,
                Action = SuggestionAction.OpenTarget,
                ActionText = Loc.T("Güç ayarlarını aç"),
                Target = "ms-settings:powersleep",
            });

        var svi = r.Root.Children.FirstOrDefault(c => c.Name.Equals(Loc.T("System Volume Information"), StringComparison.OrdinalIgnoreCase));
        if (svi is not null && svi.Size >= 10 * GB)
            list.Add(new Suggestion
            {
                Kind = SuggestionKind.Setting,
                Title = Loc.F("{0} geri yükleme noktalarının alanını sınırlayın", r.Drive.Letter),
                Description = Loc.F("Sistem geri yükleme noktaları {0} kaplıyor. Sistem Koruması ayarlarından \"Yapılandır\" ile en fazla kullanımı düşürebilir ", Fmt(svi.Size)) +
                              Loc.T("ya da eski noktaları silebilirsiniz. Tamamen kapatmanız önerilmez."),
                EstimatedBytes = svi.Size / 2,
                EstimateIsRough = true,
                Path = null,
                Action = SuggestionAction.OpenTarget,
                ActionText = Loc.T("Sistem Koruması'nı aç"),
                Target = "SystemPropertiesProtection.exe",
                NeedsAdmin = true,
            });

        var winsxs = r.Root.Find(Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "WinSxS"));
        if (winsxs is { Size: >= 12 * GB })
            list.Add(new Suggestion
            {
                Kind = SuggestionKind.Setting,
                Title = Loc.T("Windows bileşen deposunu temizleyin"),
                Description = Loc.F("WinSxS {0} görünüyor (gerçek kullanım sabit bağlantılar nedeniyle daha azdır). ", Fmt(winsxs.Size)) +
                              Loc.T("Eski güncelleme bileşenlerini Windows'un kendi aracıyla güvenle temizleyebilirsiniz. Yönetici komut isteminde çalıştırın; birkaç dakika sürer."),
                EstimatedBytes = Math.Min(winsxs.Size / 6, 3 * GB),
                EstimateIsRough = true,
                Command = Loc.T("DISM /Online /Cleanup-Image /StartComponentCleanup"),
                NeedsAdmin = true,
                Action = SuggestionAction.OpenTarget,
                ActionText = Loc.T("Depolama ayarlarını aç"),
                Target = "ms-settings:storagesense",
            });
    }

    private static long RootFileSize(string root, string name)
    {
        try
        {
            foreach (var f in new DirectoryInfo(root).EnumerateFiles(name, new EnumerationOptions { AttributesToSkip = 0 }))
                return f.Length;
        }
        catch { }
        return 0;
    }

    // ------------------------------------------------------------------ Eski büyük dosyalar

    private static void AddOldFilesSuggestion(List<Suggestion> list, ScanResult r)
    {
        var cutoff = DateTime.Now.AddYears(-1);
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var old = r.LargestFiles
            .Where(f => f.Size >= GB && f.LastWriteTime.Year > 1990 && f.LastWriteTime < cutoff)
            .Where(f => !f.FullPath.StartsWith(winDir, StringComparison.OrdinalIgnoreCase) &&
                        !f.FullPath.Contains(@"\steamapps\", StringComparison.OrdinalIgnoreCase) &&
                        !f.FullPath.EndsWith(".sys", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (old.Count == 0) return;

        long total = old.Sum(f => f.Size);
        var sample = string.Join("\n", old.Take(4).Select(f => $"• {Path.GetFileName(f.FullPath)} ({Fmt(f.Size)}, {f.LastWriteTime:dd.MM.yyyy})"));
        list.Add(new Suggestion
        {
            Kind = SuggestionKind.Archive,
            Title = Loc.F("{0} üzerinde 1 yıldır değişmemiş {1} büyük dosya", r.Drive.Letter, old.Count),
            Description = Loc.F("Toplam {0}. Hâlâ gerekiyorsa harici diske ya da buluta arşivleyin, gerekmiyorsa silin. Örnekler:\n{1}", Fmt(total), sample),
            EstimatedBytes = total,
            Path = old[0].FullPath,
        });
    }
}
