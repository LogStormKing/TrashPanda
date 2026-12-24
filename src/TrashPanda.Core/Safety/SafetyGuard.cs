using TrashPanda.Core.Localization;
using TrashPanda.Core.Quarantine;
using TrashPanda.Core.Util;

namespace TrashPanda.Core.Safety;

/// <summary>Geçici dosya klasörünün (TEMP) bulunduğu yer.</summary>
public enum TempLocation
{
    Normal,
    /// <summary>Adı geçici dosya klasörüne benzemiyor: içinde kişisel dosyalar olabilir.</summary>
    Unusual,
    /// <summary>Kişisel ya da korunan bir klasör: temizlenmez.</summary>
    Refused,
}

/// <summary>
/// Silinmesi engellenen yollar. Elle silmede <see cref="GetProtectionReason"/>, kendi seçilmiş sistem klasörlerinde
/// çalışan çöp kategorilerinde daha dar olan <see cref="CanClean"/> kullanılır.
/// Yolların hem yazıldığı hali hem de diskteki gerçek yeri denetlenir.
/// </summary>
public static class SafetyGuard
{
    private static readonly string Windows = Folder(Environment.SpecialFolder.Windows);
    private static readonly string Profile = Folder(Environment.SpecialFolder.UserProfile);
    private static readonly string RealProfile = RealPath.Follow(Profile);
    private static readonly string LocalData = Folder(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string RoamingData = Folder(Environment.SpecialFolder.ApplicationData);

    /// <summary>Kullanıcı profillerinin durduğu klasör (C:\Users); profil sürücü kökündeyse null.</summary>
    private static readonly string? UsersFolder =
        Path.GetDirectoryName(RealProfile) is { } parent && Path.GetDirectoryName(parent) is not null ? parent : null;

    private static readonly string[] ProgramFiles =
        AllForms(Folder(Environment.SpecialFolder.ProgramFiles), Folder(Environment.SpecialFolder.ProgramFilesX86));

    /// <summary>Windows ve programlar: içindekiler de silinemez.</summary>
    private static readonly string[] ProtectedTrees = [.. AllForms(Windows), .. ProgramFiles];

    /// <summary>Windows'un ve hesabın kendi verileri: içindekiler de silinemez.</summary>
    private static readonly string[] SystemDataTrees = BuildSystemDataTrees();

    /// <summary>Parolalar, sertifikalar ve erişim anahtarları: içindekiler de silinemez.</summary>
    private static readonly string[] SecretTrees = BuildSecretTrees();

    /// <summary>Kişisel dosyaların ana klasörleri: kendileri silinemez, içindekileri kullanıcı seçerek silebilir.</summary>
    private static readonly string[] PersonalFolders = AllForms([.. KnownFolders.Personal()]);
    private static readonly string[] Downloads = AllForms(KnownFolders.Downloads, Path.Join(Profile, "Downloads"));

    private static readonly string[] ProtectedFolders = BuildProtectedFolders();

    /// <summary>Silinirse bir şeyi bozacak ya da kişisel dosya kaybettirecek klasörlerin tümü.</summary>
    private static readonly string[] Everything =
        [.. ProtectedTrees, .. SystemDataTrees, .. SecretTrees, .. PersonalFolders, .. Downloads, .. ProtectedFolders];

    private static readonly HashSet<string> ProtectedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "pagefile.sys", "hiberfil.sys", "swapfile.sys", "DumpStack.log.tmp", "bootmgr", "BOOTNXT",
    };

    private static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    /// <summary>Yazıldığı hali, gerçek yeri ve kendisi bağlantıysa hedefi (ör. D:'ye taşınmış Belgeler).</summary>
    private static string[] AllForms(params string?[] paths) => paths.Where(p => !string.IsNullOrEmpty(p))
        .SelectMany(p => new[] { Normalize(p!), RealPath.Resolve(p!), RealPath.Follow(p!) })
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static string[] Join(string root, params string[] names) =>
        string.IsNullOrEmpty(root) ? [] : AllForms(names.Select(n => Path.Join(root, n)).ToArray());

    private static string[] BuildSystemDataTrees() =>
    [
        .. Join(Path.GetPathRoot(Windows) ?? "", "Boot", "EFI", "Recovery", "$WinREAgent"),
        .. Join(Folder(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Package Cache"),
    ];

    private static string[] BuildSecretTrees()
    {
        string[] secrets = [@"Microsoft\Credentials", @"Microsoft\Crypto", @"Microsoft\Protect", @"Microsoft\SystemCertificates", @"Microsoft\Vault"];
        return [.. Join(RoamingData, secrets), .. Join(LocalData, secrets), .. Join(Profile, ".ssh", ".gnupg")];
    }

    private static string[] BuildProtectedFolders() =>
    [
        .. AllForms(Folder(Environment.SpecialFolder.CommonApplicationData), Profile, Path.GetDirectoryName(Profile), RoamingData, LocalData),
        .. UsersFolder is null ? [] : Join(UsersFolder, "Public"),
        .. Join(RoamingData, "Microsoft"),
        .. Join(LocalData, "Microsoft", "Packages", "TrashPanda"), // TrashPanda: ayarlar, geçmiş ve karantina
        .. Join(Path.GetDirectoryName(LocalData) ?? "", "LocalLow"),
    ];

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool IsSameOrUnder(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static bool IsInAny(string path, string[] roots) => roots.Any(r => IsSameOrUnder(path, r));

    private static bool IsDriveRoot(string full) =>
        Path.GetPathRoot(full) is { } root && string.Equals(Path.TrimEndingDirectorySeparator(root), full, StringComparison.OrdinalIgnoreCase);

    /// <summary>Başka bir hesabın profili mi? (Public klasörünün içi ortaktır, silinebilir.) Kısa adlar yanıltmasın diye gerçek yola bakılır.</summary>
    private static bool IsOtherUserProfile(string real)
    {
        if (UsersFolder is null || real.Length <= UsersFolder.Length || !IsSameOrUnder(real, UsersFolder)) return false;
        return !IsSameOrUnder(real, RealProfile) && !IsSameOrUnder(real, Path.Join(UsersFolder, "Public"));
    }

    /// <summary>Yol korumalıysa nedenini döndürür; değilse null.</summary>
    public static string? GetProtectionReason(string path)
    {
        string full, real;
        try
        {
            if (!Path.IsPathFullyQualified(path)) return Loc.T("Geçersiz yol.");
            full = Normalize(path);
            real = RealPath.Resolve(path);
        }
        catch { return Loc.T("Geçersiz yol."); }

        if (!SafePath.IsLiteral(path))
            return Loc.T("Bu adın sonunda nokta ya da boşluk var; Windows onu başka bir öğe sanıyor. Yanlış yer silinmesin diye işlem yapılmaz.");
        if (IsOtherUserProfile(real))
            return Loc.T("Bu öğe başka bir kullanıcı hesabına ait.");

        return ReasonFor(real) ?? (full.Equals(real, StringComparison.OrdinalIgnoreCase) ? null : ReasonFor(full));
    }

    private static string? ReasonFor(string full)
    {
        if (IsDriveRoot(full)) return Loc.T("Sürücünün kök dizini silinemez.");

        var name = Path.GetFileName(full);
        if (ProtectedFileNames.Contains(name))
            return Loc.F("{0} Windows tarafından kullanılan bir sistem dosyasıdır. Silinemez; boyutu Windows ayarlarından değiştirilebilir.", name);

        if (name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Recovery", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(full) is { } parent && IsDriveRoot(Path.TrimEndingDirectorySeparator(parent)))
            return Loc.T("Bu klasör Windows tarafından yönetilir.");

        if (QuarantineStore.IsQuarantinePath(full))
            return Loc.T("Karantinadaki öğeler buradan silinemez. 'Karantina' sekmesinden geri yükleyin ya da kalıcı silin.");

        if (IsInAny(full, SecretTrees))
            return Loc.T("Burada parolalar ya da erişim anahtarları durur; TrashPanda bunlara dokunmaz.");

        if (IsInAny(full, SystemDataTrees))
            return Loc.T("Bu klasör Windows tarafından yönetilir.");

        if (ProtectedFolders.Contains(full, StringComparer.OrdinalIgnoreCase))
            return Loc.T("Bu klasör Windows ve kullanıcı profili için gereklidir.");

        if (PersonalFolders.Concat(Downloads).Contains(full, StringComparer.OrdinalIgnoreCase))
            return Loc.T("Kişisel dosyalarınızın ana klasörü tümüyle silinemez. İçindeki öğeleri tek tek silebilirsiniz.");

        if (IsInAny(full, ProtectedTrees))
            return IsInAny(full, ProgramFiles)
                ? Loc.T("Program Files içindeki dosyaları silmek programları bozar. Programı 'Uygulamalar' bölümünden kaldırın.")
                : Loc.T("Windows klasöründeki dosyalar elle silinemez. Bunun yerine 'Çöp Dosyalar' sekmesindeki güvenli temizliği kullanın.");

        // Korunan bir klasörü içeren üst klasör de silinemez (ör. AppData, Masaüstü'nü içeren OneDrive).
        if (Everything.FirstOrDefault(p => IsSameOrUnder(p, full)) is { } inner)
            return Loc.F("Bu klasör korunan bir klasörü içeriyor: {0}", inner);

        return null;
    }

    // ------------------------------------------------------------------ Çöp kategorileri

    /// <summary>
    /// Çöp kategorisi bu öğeyi silebilir mi? Kategoriler Windows ve AppData içindeki belirli klasörlerde çalışır, bu yüzden
    /// orada olmak engel değildir; ama korunan bir klasörün kendisi ya da kişisel dosyalar hiçbir zaman çöp değildir.
    /// </summary>
    /// <param name="real">Öğenin <see cref="RealPath.Resolve"/> ile bulunan gerçek yeri.</param>
    /// <param name="allowDownloads">Kategori İndirilenler klasörü için mi (eski kurulum dosyaları)?</param>
    internal static bool CanClean(string path, string real, bool allowDownloads) =>
        !TouchesRunningApp(path) && !TouchesRunningApp(real) && IsCleanable(path, real, allowDownloads);

    /// <summary>
    /// Bu programın kendi exe'si ve tek dosyalık exe'nin DLL'lerini çıkardığı geçici klasör. Uygulama günlerce açık kalınca
    /// o klasör "eski geçici dosya" gibi görünür; silinirse uygulama çalışırken bozulur.
    /// </summary>
    private static readonly string[] RunningApp = AllForms(
        [Environment.ProcessPath, .. (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? "").Split(Path.PathSeparator)]);

    /// <summary>Yol çalışan programa ait mi ya da ona ait bir şeyi içeriyor mu?</summary>
    internal static bool TouchesRunningApp(string path) => RunningApp.Any(own => IsSameOrUnder(path, own) || IsSameOrUnder(own, path));

    private static bool IsCleanable(string path, string real, bool allowDownloads)
    {
        if (!SafePath.IsLiteral(path) || IsOtherUserProfile(real)) return false;
        return !new[] { path, real }.Any(p =>
            IsDriveRoot(p) || ProtectedFileNames.Contains(Path.GetFileName(p)) || QuarantineStore.IsQuarantinePath(p) ||
            Everything.Any(e => IsSameOrUnder(e, p)) || IsInAny(p, SecretTrees) || IsInAny(p, PersonalFolders) ||
            !allowDownloads && IsInAny(p, Downloads));
    }

    /// <summary>TEMP değişkeni kullanıcı tarafından değiştirilebilir ve yanlışlıkla kişisel bir klasörü gösterebilir.</summary>
    internal static TempLocation CheckTempFolder(string path)
    {
        try
        {
            if (!SafePath.IsLiteral(path)) return TempLocation.Refused;
            var real = RealPath.Follow(path);
            var inWindowsTemp = IsInAny(real, AllForms(Path.Join(Windows, "Temp")));
            if (!IsCleanable(Path.Join(path, "x"), Path.Join(real, "x"), allowDownloads: false) || !IsCleanable(real, real, allowDownloads: false) ||
                IsInAny(real, ProtectedTrees) && !inWindowsTemp || IsInAny(real, SystemDataTrees))
                return TempLocation.Refused;
            return inWindowsTemp || IsInAny(real, AllForms(Path.Join(LocalData, "Temp"))) || Path.GetFileName(real).ToLowerInvariant() is "temp" or "tmp"
                ? TempLocation.Normal : TempLocation.Unusual;
        }
        catch { return TempLocation.Refused; }
    }
}
