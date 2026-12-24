using System.IO.Compression;
using System.Text.Json;
using TrashPanda.Core.Scanning;

namespace TrashPanda.Core.History;

/// <summary>Bir taramanın kalıcı özeti: sürücü doluluğu, büyük klasörlerin boyutları ve dosya türleri.</summary>
public sealed class ScanSnapshot
{
    /// <summary>1: 0.1.2 ve öncesi. 2: dosya türleri dilden bağımsız adla ve yeni uzantı gruplarıyla yazılır.</summary>
    public int Version { get; set; } = 1;
    public DateTime TakenAt { get; set; }

    /// <summary>"Elle" ya da "Zamanlanmış".</summary>
    public string Trigger { get; set; } = "Elle";
    public long JunkBytes { get; set; }
    public List<DriveSnapshot> Drives { get; set; } = [];

    /// <summary>Kayıt dosyasının yolu (diskten okunurken doldurulur).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? FilePath { get; set; }

    public long TotalUsed => Drives.Sum(d => d.TotalSize - d.FreeSpace);
}

public sealed class DriveSnapshot
{
    public string Root { get; set; } = "";
    public string Name { get; set; } = "";
    public long TotalSize { get; set; }
    public long FreeSpace { get; set; }
    public long ScannedBytes { get; set; }
    public long Files { get; set; }
    public string Method { get; set; } = "";

    /// <summary>Tam yol → boyut. Yalnızca belli bir boyutun üstündeki klasörler saklanır.</summary>
    public Dictionary<string, long> Folders { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Dosya türü grubu (dilden bağımsız ad) → bayt.</summary>
    public Dictionary<string, long> Types { get; set; } = [];

    public long UsedSpace => TotalSize - FreeSpace;
}

public sealed record FolderChange(string Path, long OldSize, long NewSize)
{
    public long Delta => NewSize - OldSize;
    public bool IsNew => OldSize == 0;
    public bool IsGone => NewSize == 0;
}

public sealed class DriveComparison
{
    public required string Root { get; init; }
    public required string Name { get; init; }
    public long OldUsed { get; init; }
    public long NewUsed { get; init; }
    public long UsedDelta => NewUsed - OldUsed;

    /// <summary>Biri MFT, diğeri klasör taraması: klasör boyutları tam karşılaştırılamaz.</summary>
    public bool MethodsDiffer { get; init; }
    public List<FolderChange> Grown { get; } = [];
    public List<FolderChange> Shrunk { get; } = [];
    public List<(string Type, long Delta)> TypeChanges { get; } = [];
}

/// <summary>Tarama geçmişini %LOCALAPPDATA%\TrashPanda\Gecmis altında sıkıştırılmış JSON olarak tutar.</summary>
public static class ScanHistory
{
    public const int MaxSnapshots = 100;
    private const long MinFolderBytes = 50L * 1024 * 1024;
    private const int MaxDepth = 5;
    private const int MaxFoldersPerDrive = 5000;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static string Folder =>
        Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TrashPanda", "Gecmis");

    public static ScanSnapshot CreateSnapshot(IEnumerable<ScanResult> results, long junkBytes, string trigger)
    {
        var snap = new ScanSnapshot { Version = 2, TakenAt = DateTime.Now, JunkBytes = junkBytes, Trigger = trigger };
        foreach (var r in results)
        {
            var d = new DriveSnapshot
            {
                Root = r.Drive.RootPath,
                Name = r.Drive.DisplayName,
                TotalSize = r.Drive.TotalSize,
                FreeSpace = r.Drive.FreeSpace,
                ScannedBytes = r.Root.Size,
                Files = r.Root.FileCount,
                Method = r.Method,
            };

            // Büyükten küçüğe gez: en büyük klasörler öncelikli saklanır.
            var queue = new PriorityQueue<(DirNode Node, int Depth), long>();
            foreach (var c in r.Root.Children) queue.Enqueue((c, 1), -c.Size);
            while (queue.Count > 0 && d.Folders.Count < MaxFoldersPerDrive)
            {
                var (node, depth) = queue.Dequeue();
                if (node.Size < MinFolderBytes) break;
                d.Folders[node.FullPath] = node.Size;
                if (depth < MaxDepth)
                    foreach (var c in node.Children)
                        if (c.Size >= MinFolderBytes) queue.Enqueue((c, depth + 1), -c.Size);
            }

            foreach (var t in FileTypeCatalog.Summarize(r.Extensions))
                d.Types[t.Key] = t.Bytes;

            snap.Drives.Add(d);
        }
        return snap;
    }

    public static void Save(ScanSnapshot snap)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Join(Folder, $"{snap.TakenAt:yyyyMMdd-HHmmss}.json.gz");
        using (var fs = File.Create(path))
        using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
            JsonSerializer.Serialize(gz, snap, Json);
        snap.FilePath = path;

        // En eskileri sil.
        foreach (var old in Directory.GetFiles(Folder, "*.json.gz").OrderByDescending(f => f).Skip(MaxSnapshots))
            try { File.Delete(old); } catch { }
    }

    /// <summary>Tüm kayıtlar, en yeniden en eskiye.</summary>
    public static List<ScanSnapshot> LoadAll()
    {
        var list = new List<ScanSnapshot>();
        if (!Directory.Exists(Folder)) return list;
        foreach (var f in Directory.GetFiles(Folder, "*.json.gz").OrderByDescending(f => f))
        {
            try
            {
                using var fs = File.OpenRead(f);
                using var gz = new GZipStream(fs, CompressionMode.Decompress);
                var s = JsonSerializer.Deserialize<ScanSnapshot>(gz, Json);
                if (s is null) continue;
                s.FilePath = f;
                // Sözlüklerin büyük/küçük harf duyarsızlığı JSON'dan okununca kaybolur.
                foreach (var d in s.Drives)
                {
                    d.Folders = new Dictionary<string, long>(d.Folders, StringComparer.OrdinalIgnoreCase);
                    d.Types = d.Types.GroupBy(t => FileTypeCatalog.KeyOf(t.Key)).ToDictionary(g => g.Key, g => g.Sum(t => t.Value));
                }
                list.Add(s);
            }
            catch { /* bozuk kayıt: atla */ }
        }
        return list;
    }

    public static void Delete(ScanSnapshot snap)
    {
        if (snap.FilePath is { } p && File.Exists(p)) File.Delete(p);
    }

    private static bool MethodsDiffer(DriveSnapshot a, DriveSnapshot b) =>
        a.Method.Length > 0 && b.Method.Length > 0 && a.Method.StartsWith("MFT") != b.Method.StartsWith("MFT");

    /// <summary>
    /// En yeni taramadaki kullanımın, en az bir hafta önceki (yoksa en eski) taramaya göre değişimi.
    /// Yalnızca iki taramada da bulunan sürücüler sayılır; ortak sürücü yoksa null.
    /// </summary>
    /// <param name="snapshots">En yeniden en eskiye.</param>
    public static (long Delta, ScanSnapshot Baseline)? RecentChange(IReadOnlyList<ScanSnapshot> snapshots)
    {
        if (snapshots.Count < 2) return null;
        var last = snapshots[0];
        List<(DriveSnapshot Old, DriveSnapshot New)> Common(ScanSnapshot s) => last.Drives
            .Join(s.Drives, d => d.Root, d => d.Root, (n, o) => (o, n), StringComparer.OrdinalIgnoreCase).ToList();

        var usable = snapshots.Skip(1).Where(s => Common(s).Count > 0).ToList();
        if (usable.Count == 0) return null;
        var baseline = usable.FirstOrDefault(s => s.TakenAt <= last.TakenAt.AddDays(-7)) ?? usable[^1];
        return (Common(baseline).Sum(p => p.New.UsedSpace - p.Old.UsedSpace), baseline);
    }

    /// <summary>İki tarama arasında her sürücüde ne büyüdü, ne küçüldü.</summary>
    public static List<DriveComparison> Compare(ScanSnapshot older, ScanSnapshot newer, int top = 25)
    {
        var result = new List<DriveComparison>();
        foreach (var nd in newer.Drives)
        {
            var od = older.Drives.FirstOrDefault(d => string.Equals(d.Root, nd.Root, StringComparison.OrdinalIgnoreCase));
            if (od is null) continue;

            var cmp = new DriveComparison { Root = nd.Root, Name = nd.Name, OldUsed = od.UsedSpace, NewUsed = nd.UsedSpace, MethodsDiffer = MethodsDiffer(od, nd) };

            var changes = new List<FolderChange>();
            foreach (var path in od.Folders.Keys.Union(nd.Folders.Keys, StringComparer.OrdinalIgnoreCase))
            {
                long o = od.Folders.GetValueOrDefault(path), n = nd.Folders.GetValueOrDefault(path);
                // Eşiğin altına düşen/üstüne çıkan klasörler kayıtta yok sayılır: yanlış "yeni/silindi" deme.
                if (o == 0 && !IsReallyNew(path, od)) continue;
                if (n == 0 && !IsReallyNew(path, nd)) continue;
                if (Math.Abs(n - o) >= 10L * 1024 * 1024) changes.Add(new FolderChange(path, o, n));
            }

            cmp.Grown.AddRange(MostSpecific(changes.Where(c => c.Delta > 0).OrderByDescending(c => c.Delta).ToList()).Take(top));
            cmp.Shrunk.AddRange(MostSpecific(changes.Where(c => c.Delta < 0).OrderBy(c => c.Delta).ToList()).Take(top));

            // Uzantıların grupları sürümler arasında değiştiyse fark gerçek değildir.
            foreach (var type in older.Version == newer.Version ? od.Types.Keys.Union(nd.Types.Keys) : [])
            {
                long delta = nd.Types.GetValueOrDefault(type) - od.Types.GetValueOrDefault(type);
                if (Math.Abs(delta) >= 100L * 1024 * 1024) cmp.TypeChanges.Add((type, delta));
            }
            cmp.TypeChanges.Sort((a, b) => Math.Abs(b.Delta).CompareTo(Math.Abs(a.Delta)));
            result.Add(cmp);
        }
        return result;
    }

    /// <summary>
    /// Kayıtta olmayan bir klasör gerçekten yok muydu? Üst klasörü kayıtlı ve derinlik sınırının içindeyse evet;
    /// aksi halde yalnızca eşiğin altında kaldığı için kaydedilmemiştir.
    /// </summary>
    private static bool IsReallyNew(string path, DriveSnapshot other)
    {
        var parent = Path.GetDirectoryName(path);
        if (parent is null) return true;
        if (string.Equals(parent.TrimEnd('\\'), other.Root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return true;
        int depth = path[other.Root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries).Length;
        return depth <= MaxDepth && other.Folders.TryGetValue(parent, out var size) && size >= MinFolderBytes * 2;
    }

    /// <summary>Değişimin çoğu tek bir alt klasörden geliyorsa üst klasörü değil, o alt klasörü göster.</summary>
    private static IEnumerable<FolderChange> MostSpecific(List<FolderChange> sorted)
    {
        foreach (var c in sorted)
        {
            var prefix = c.Path.TrimEnd('\\') + "\\";
            bool explainedByChild = sorted.Any(x => x.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                                                    Math.Abs(x.Delta) >= Math.Abs(c.Delta) * 0.8);
            if (!explainedByChild) yield return c;
        }
    }
}
