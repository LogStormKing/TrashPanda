using TrashPanda.Core.Localization;
using System.Text.Json;

namespace TrashPanda.Core.Quarantine;

/// <summary>Karantinaya alınmış bir dosya ya da klasör.</summary>
public sealed class QuarantineEntry
{
    public required string Id { get; init; }
    public required string OriginalPath { get; init; }
    public required string StoredPath { get; init; }
    public long Size { get; init; }
    public bool IsDirectory { get; init; }
    public DateTime QuarantinedAt { get; init; }

    /// <summary>Nereden geldiği: çöp kategorisi adı, "Kopya dosyalar", "Elle silme"...</summary>
    public string Source { get; init; } = "";

    public string Name => Path.GetFileName(OriginalPath.TrimEnd('\\'));
}

/// <summary>
/// Silinen öğeleri bir süre saklayan, geri yüklenebilir karantina.
/// Öğeler aynı sürücüdeki bir karantina klasörüne TAŞINIR (anında, kopyalama yok);
/// <see cref="RetentionDays"/> günden eskiler kalıcı olarak silinir.
/// </summary>
public static class QuarantineStore
{
    public static int RetentionDays { get; set; } = 7;
    private const string ManifestName = "manifest.json";
    private const string DriveFolderName = "TrashPanda.Karantina";

    private static readonly Lock Gate = new();
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    // Karantina kökü -> o kökteki kayıtlar
    private static readonly Dictionary<string, List<QuarantineEntry>> Roots = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Dirty = new(StringComparer.OrdinalIgnoreCase);
    private static bool _loaded;

    private static string ProfileRoot =>
        Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TrashPanda", "Karantina");

    /// <summary>Taramadan ve listelerden gizlenmesi gereken karantina klasörleri.</summary>
    public static bool IsQuarantinePath(string path) =>
        path.StartsWith(ProfileRoot, StringComparison.OrdinalIgnoreCase) ||
        path.Contains(@"\" + DriveFolderName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Verilen yolun taşınacağı, aynı sürücüdeki karantina kökü.</summary>
    private static string RootFor(string path)
    {
        var drive = Path.GetPathRoot(path) ?? "";
        var profileDrive = Path.GetPathRoot(ProfileRoot) ?? "";
        return string.Equals(drive, profileDrive, StringComparison.OrdinalIgnoreCase)
            ? ProfileRoot
            : Path.Join(drive, DriveFolderName);
    }

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;

        var candidates = new List<string> { ProfileRoot };
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable)
                    candidates.Add(Path.Join(d.RootDirectory.FullName, DriveFolderName));
            }
            catch { }
        }

        foreach (var root in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var manifest = Path.Join(root, ManifestName);
            if (!File.Exists(manifest)) continue;
            try
            {
                var list = JsonSerializer.Deserialize<List<QuarantineEntry>>(File.ReadAllText(manifest)) ?? [];
                // Diskte artık olmayan kayıtları at.
                Roots[root] = list.Where(e => File.Exists(e.StoredPath) || Directory.Exists(e.StoredPath)).ToList();
            }
            catch
            {
                Roots[root] = [];
            }
        }
    }

    public static IReadOnlyList<QuarantineEntry> GetAll()
    {
        lock (Gate)
        {
            EnsureLoaded();
            return Roots.Values.SelectMany(l => l).OrderByDescending(e => e.QuarantinedAt).ToList();
        }
    }

    /// <summary>Öğeyi karantinaya taşır. Başarılıysa true.</summary>
    public static bool Move(string path, long size, bool isDirectory, string source)
    {
        var root = RootFor(path);
        var id = Guid.NewGuid().ToString("N")[..12];
        var name = Path.GetFileName(path.TrimEnd('\\'));
        var container = Path.Join(root, id);
        var stored = Path.Join(container, name);

        try
        {
            var created = !Directory.Exists(root);
            Directory.CreateDirectory(container);
            if (created)
            {
                try { File.SetAttributes(root, File.GetAttributes(root) | FileAttributes.Hidden); } catch { }
            }

            if (isDirectory) Directory.Move(path, stored);
            else File.Move(path, stored);
        }
        catch
        {
            try { if (Directory.Exists(container) && !Directory.EnumerateFileSystemEntries(container).Any()) Directory.Delete(container); } catch { }
            return false;
        }

        lock (Gate)
        {
            EnsureLoaded();
            if (!Roots.TryGetValue(root, out var list)) Roots[root] = list = [];
            list.Add(new QuarantineEntry
            {
                Id = id,
                OriginalPath = path,
                StoredPath = stored,
                Size = size,
                IsDirectory = isDirectory,
                QuarantinedAt = DateTime.Now,
                Source = source,
            });
            Dirty.Add(root);
        }
        return true;
    }

    /// <summary>Değişen kayıt dosyalarını diske yazar. Toplu işlemlerin sonunda çağrılır.</summary>
    public static void Flush()
    {
        lock (Gate)
        {
            foreach (var root in Dirty)
            {
                try
                {
                    var list = Roots.GetValueOrDefault(root) ?? [];
                    var manifest = Path.Join(root, ManifestName);
                    if (list.Count == 0)
                    {
                        if (File.Exists(manifest)) File.Delete(manifest);
                        continue;
                    }
                    Directory.CreateDirectory(root);
                    File.WriteAllText(manifest, JsonSerializer.Serialize(list, Json));
                }
                catch { }
            }
            Dirty.Clear();
        }
    }

    /// <summary>Öğeyi eski yerine geri taşır. Hata varsa açıklamasını döndürür.</summary>
    public static string? Restore(QuarantineEntry entry)
    {
        var target = entry.OriginalPath;
        if (File.Exists(target) || Directory.Exists(target))
            return Loc.T("Orijinal konumda aynı adlı bir öğe zaten var.");

        try
        {
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            if (entry.IsDirectory) Directory.Move(entry.StoredPath, target);
            else File.Move(entry.StoredPath, target);
        }
        catch (Exception ex)
        {
            return ex.Message;
        }

        Forget(entry);
        return null;
    }

    /// <summary>Öğeyi karantinadan kalıcı olarak siler.</summary>
    public static bool Purge(QuarantineEntry entry)
    {
        try
        {
            if (entry.IsDirectory && Directory.Exists(entry.StoredPath))
                Directory.Delete(entry.StoredPath, recursive: true);
            else if (File.Exists(entry.StoredPath))
            {
                File.SetAttributes(entry.StoredPath, FileAttributes.Normal);
                File.Delete(entry.StoredPath);
            }
        }
        catch
        {
            return false;
        }

        Forget(entry);
        return true;
    }

    /// <summary>Saklama süresi dolan öğeleri kalıcı olarak siler. Silinen boyutu döndürür.</summary>
    public static long PurgeExpired()
    {
        var cutoff = DateTime.Now.AddDays(-RetentionDays);
        long freed = 0;
        foreach (var e in GetAll().Where(e => e.QuarantinedAt < cutoff))
            if (Purge(e)) freed += e.Size;
        Flush();
        return freed;
    }

    private static void Forget(QuarantineEntry entry)
    {
        lock (Gate)
        {
            foreach (var (root, list) in Roots)
            {
                if (list.Remove(entry))
                {
                    Dirty.Add(root);
                    // Boş kalan kapsayıcı klasörü temizle.
                    try
                    {
                        var container = Path.GetDirectoryName(entry.StoredPath);
                        if (container is not null && Directory.Exists(container) &&
                            !Directory.EnumerateFileSystemEntries(container).Any())
                            Directory.Delete(container);
                    }
                    catch { }
                    break;
                }
            }
        }
    }
}
