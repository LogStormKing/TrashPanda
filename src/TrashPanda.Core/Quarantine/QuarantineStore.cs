using System.Text.Json.Serialization;
using TrashPanda.Core.Drives;

namespace TrashPanda.Core.Quarantine;

/// <summary>Karantinaya alınmış bir dosya ya da klasör.</summary>
public sealed class QuarantineEntry
{
    public required string Id { get; init; }

    /// <summary>Eski konumu; kaydı bulunamayan öğelerde boş.</summary>
    public required string OriginalPath { get; init; }
    public long Size { get; init; }
    public bool IsDirectory { get; init; }
    public DateTime QuarantinedAt { get; init; }

    /// <summary>Nereden geldiği: çöp kategorisi adı, "Kopya dosyalar", "Elle silme"...</summary>
    public string Source { get; init; } = "";

    /// <summary>Öğenin karantinadaki yeri. Kayda yazılmaz ve kayıttan okunmaz; <see cref="QuarantineVault"/> üretir.</summary>
    [JsonIgnore] public string StoredPath { get; internal init; } = "";

    /// <summary>Süresi dolunca kendiliğinden silinir mi?</summary>
    [JsonIgnore] public bool AutoDeletes { get; internal init; }

    /// <summary>Kaydı bulunamadı ya da kaydına güvenilmedi.</summary>
    [JsonIgnore] public bool IsOrphan => OriginalPath.Length == 0;

    [JsonIgnore] public string Name => Path.GetFileName(StoredPath);
}

/// <summary>
/// Silinen öğeleri bir süre saklayan, geri yüklenebilir karantina.
/// Öğeler aynı sürücüdeki bir karantina klasörüne TAŞINIR (anında, kopyalama yok);
/// <see cref="RetentionDays"/> günden eskiler sabit disklerde kalıcı olarak silinir.
/// Her sürücünün klasörünü bir <see cref="QuarantineVault"/> yönetir.
/// </summary>
public static class QuarantineStore
{
    public static int RetentionDays { get; set; } = 7;
    private const string DriveFolderName = "TrashPanda.Karantina";

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, QuarantineVault> Vaults = new(StringComparer.OrdinalIgnoreCase);
    private static bool _loaded;

    private static string ProfileRoot =>
        Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TrashPanda", "Karantina");

    /// <summary>Yol bir karantina klasörü mü ya da onun içinde mi? Taramadan gizlenir ve elle silinemez.</summary>
    public static bool IsQuarantinePath(string path) =>
        (path + @"\").StartsWith(ProfileRoot + @"\", StringComparison.OrdinalIgnoreCase) ||
        (path + @"\").Contains($@"\{DriveFolderName}\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Verilen yolun taşınacağı, aynı sürücüdeki karantina kökü.</summary>
    private static string RootFor(string path)
    {
        var drive = Path.GetPathRoot(path) ?? "";
        var profileDrive = Path.GetPathRoot(ProfileRoot) ?? "";
        return string.Equals(drive, profileDrive, StringComparison.OrdinalIgnoreCase)
            ? ProfileRoot
            : Path.Join(drive, DriveFolderName);
    }

    /// <summary>Bu yol karantinaya alınırsa süresi dolunca otomatik silinir mi? (USB ve ağ sürücülerinde silinmez.)</summary>
    public static bool AutoDeletesFor(string path) => AutoDeletesRoot(RootFor(path));

    private static bool AutoDeletesRoot(string root) =>
        root.Equals(ProfileRoot, StringComparison.OrdinalIgnoreCase) || DriveBus.IsInternal(root);

    private static QuarantineVault VaultFor(string root)
    {
        if (!Vaults.TryGetValue(root, out var vault))
            Vaults[root] = vault = new QuarantineVault(root, AutoDeletesRoot(root));
        return vault;
    }

    private static List<QuarantineVault> AllVaults()
    {
        lock (Gate)
        {
            if (!_loaded)
            {
                _loaded = true;
                VaultFor(ProfileRoot);
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType is not (DriveType.Fixed or DriveType.Removable) || !d.IsReady) continue;
                        var root = Path.Join(d.RootDirectory.FullName, DriveFolderName);
                        if (Directory.Exists(root)) VaultFor(root);
                    }
                    catch { }
                }
            }
            return [.. Vaults.Values];
        }
    }

    public static IReadOnlyList<QuarantineEntry> GetAll() =>
        AllVaults().SelectMany(v => v.GetAll()).OrderByDescending(e => e.QuarantinedAt).ToList();

    /// <summary>Öğeyi karantinaya taşır. Başarılıysa true.</summary>
    public static bool Move(string path, long size, string source)
    {
        QuarantineVault vault;
        lock (Gate) vault = VaultFor(RootFor(path));
        return vault.Move(path, size, source);
    }

    /// <summary>Öğeyi eski yerine geri taşır. Hata varsa açıklamasını döndürür.</summary>
    public static string? Restore(QuarantineEntry entry) => Owner(entry).Restore(entry);

    /// <summary>Öğeyi karantinadan kalıcı olarak siler.</summary>
    public static bool Purge(QuarantineEntry entry) => Owner(entry).Purge(entry);

    private static QuarantineVault Owner(QuarantineEntry entry) =>
        AllVaults().FirstOrDefault(v => v.GetAll().Contains(entry)) ?? VaultForProfile();

    private static QuarantineVault VaultForProfile()
    {
        lock (Gate) return VaultFor(ProfileRoot);
    }

    /// <summary>Saklama süresi dolan öğeleri kalıcı olarak siler. Silinen boyutu döndürür.</summary>
    public static long PurgeExpired() => AllVaults().Sum(v => v.PurgeExpired(DateTime.Now.AddDays(-RetentionDays)));
}
