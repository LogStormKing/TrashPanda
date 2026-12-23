using TrashPanda.Core.Localization;
using TrashPanda.Core.Quarantine;

namespace TrashPanda.Core.Safety;

/// <summary>
/// Klasör ağacından ya da "en büyük dosyalar" listesinden elle silmeyi engellenen
/// kritik sistem yolları. (Çöp kategorileri kendi seçilmiş yollarını kullanır.)
/// </summary>
public static class SafetyGuard
{
    /// <summary>Kullanıcı profillerinin durduğu klasör (C:\Users); profil sürücü kökündeyse null.</summary>
    private static readonly string? UsersFolder = FindUsersFolder();

    private static readonly string[] ProtectedTrees = BuildProtectedTrees();

    private static readonly HashSet<string> ProtectedExact = BuildProtectedExact();

    private static readonly HashSet<string> ProtectedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "pagefile.sys", "hiberfil.sys", "swapfile.sys", "DumpStack.log.tmp", "bootmgr", "BOOTNXT",
    };

    /// <summary>Windows'un ve hesabın kendi verileri: içindekiler de silinemez.</summary>
    private static readonly string[] SystemDataTrees = BuildSystemDataTrees();

    private static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    private static string? FindUsersFolder()
    {
        var parent = Path.GetDirectoryName(Folder(Environment.SpecialFolder.UserProfile));
        return string.IsNullOrEmpty(parent) || Path.GetDirectoryName(parent) is null ? null : Normalize(parent);
    }

    private static string[] BuildSystemDataTrees()
    {
        var list = new List<string>();
        void Add(string root, params string[] names)
        {
            if (!string.IsNullOrEmpty(root)) list.AddRange(names.Select(n => Normalize(Path.Join(root, n))));
        }

        Add(Path.GetPathRoot(Folder(Environment.SpecialFolder.Windows)) ?? "", "Boot", "EFI", "Recovery", "$WinREAgent");
        Add(Folder(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Package Cache");
        // Kayıtlı parolalar, sertifikalar ve bunları açan anahtarlar.
        string[] secrets = [@"Microsoft\Credentials", @"Microsoft\Crypto", @"Microsoft\Protect", @"Microsoft\SystemCertificates", @"Microsoft\Vault"];
        Add(Folder(Environment.SpecialFolder.ApplicationData), secrets);
        Add(Folder(Environment.SpecialFolder.LocalApplicationData), secrets);
        return [.. list];
    }

    private static bool IsSameOrUnder(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>Başka bir hesabın profili mi? (Public klasörünün içi ortaktır, silinebilir.)</summary>
    private static bool IsOtherUserProfile(string full)
    {
        if (UsersFolder is null || full.Length <= UsersFolder.Length || !IsSameOrUnder(full, UsersFolder)) return false;
        return !IsSameOrUnder(full, Normalize(Folder(Environment.SpecialFolder.UserProfile)))
            && !IsSameOrUnder(full, Path.Join(UsersFolder, "Public"));
    }

    private static string[] BuildProtectedTrees()
    {
        var list = new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        };
        return list.Where(p => !string.IsNullOrEmpty(p)).Select(Normalize).Distinct().ToArray();
    }

    private static HashSet<string> BuildProtectedExact()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? p) { if (!string.IsNullOrEmpty(p)) set.Add(Normalize(p)); }

        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)); // ProgramData
        Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        Add(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))); // C:\Users
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        if (UsersFolder is not null) Add(Path.Join(UsersFolder, "Public"));

        var local = Folder(Environment.SpecialFolder.LocalApplicationData);
        Add(Path.Join(Folder(Environment.SpecialFolder.ApplicationData), "Microsoft"));
        Add(Path.Join(local, "Microsoft"));
        Add(Path.Join(local, "Packages"));
        Add(Path.Join(Path.GetDirectoryName(local), "LocalLow"));
        Add(Path.Join(local, "TrashPanda")); // ayarlar, geçmiş ve karantina
        return set;
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>Yol korumalıysa nedenini döndürür; değilse null.</summary>
    public static string? GetProtectionReason(string path)
    {
        string full;
        try { full = Normalize(path); }
        catch { return Loc.T("Geçersiz yol."); }

        var root = Path.GetPathRoot(full);
        if (root is not null && string.Equals(Path.TrimEndingDirectorySeparator(root), full, StringComparison.OrdinalIgnoreCase))
            return Loc.T("Sürücünün kök dizini silinemez.");

        var name = Path.GetFileName(full);
        if (ProtectedFileNames.Contains(name))
            return Loc.F("{0} Windows tarafından kullanılan bir sistem dosyasıdır. Silinemez; boyutu Windows ayarlarından değiştirilebilir.", name);

        if (name.Equals(Loc.T("System Volume Information"), StringComparison.OrdinalIgnoreCase) ||
            name.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Recovery", StringComparison.OrdinalIgnoreCase) && root is not null && string.Equals(Path.GetDirectoryName(full), Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase))
            return Loc.T("Bu klasör Windows tarafından yönetilir.");

        if (QuarantineStore.IsQuarantinePath(full))
            return Loc.T("Karantinadaki öğeler buradan silinemez. 'Karantina' sekmesinden geri yükleyin ya da kalıcı silin.");

        if (IsOtherUserProfile(full))
            return Loc.T("Bu öğe başka bir kullanıcı hesabına ait.");

        if (SystemDataTrees.Any(t => IsSameOrUnder(full, t)))
            return Loc.T("Bu klasör Windows tarafından yönetilir.");

        if (ProtectedExact.Contains(full))
            return Loc.T("Bu klasör Windows ve kullanıcı profili için gereklidir.");

        foreach (var tree in ProtectedTrees)
        {
            if (full.Equals(tree, StringComparison.OrdinalIgnoreCase) ||
                full.StartsWith(tree + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return tree.Contains(Loc.T("Program Files"), StringComparison.OrdinalIgnoreCase)
                    ? Loc.T("Program Files içindeki dosyaları silmek programları bozar. Programı 'Uygulamalar' bölümünden kaldırın.")
                    : Loc.T("Windows klasöründeki dosyalar elle silinemez. Bunun yerine 'Çöp Dosyalar' sekmesindeki güvenli temizliği kullanın.");
        }

        // Korunan bir klasörü içeren üst klasör de silinemez (ör. AppData, Masaüstü'nü içeren OneDrive).
        var prefix = full + Path.DirectorySeparatorChar;
        if (ProtectedExact.Concat(ProtectedTrees).Concat(SystemDataTrees).FirstOrDefault(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) is { } inner)
            return Loc.F("Bu klasör korunan bir klasörü içeriyor: {0}", inner);

        return null;
    }
}
