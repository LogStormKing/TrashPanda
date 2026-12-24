using System.Text.Json;
using TrashPanda.Core.Junk;
using TrashPanda.Core.Localization;
using TrashPanda.Core.Util;

namespace TrashPanda.Core.Quarantine;

/// <summary>
/// Tek bir sürücüdeki karantina klasörü. Diskteki düzen:
/// <code>
/// kök\{id}.json      öğenin kaydı (öğe taşınmadan ÖNCE yazılır)
/// kök\{id}\{ad}      öğenin kendisi
/// </code>
/// Kayıtlar güvenilmez kabul edilir (USB diskle başka bilgisayardan gelmiş ya da bozulmuş olabilir):
/// öğenin yeri kayıttan okunmaz, her zaman kök + id + addan üretilir.
/// </summary>
public sealed class QuarantineVault
{
    private const string LegacyManifest = "manifest.json";
    private const string ProbeName = "~siliniyor";
    private const int IdLength = 12;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly Lock _gate = new();
    private readonly List<QuarantineEntry> _entries;

    public string Root { get; }

    /// <summary>Süresi dolan öğeler kendiliğinden silinsin mi? USB disklerde kararı kullanıcı verir.</summary>
    public bool AutoDelete { get; }

    public QuarantineVault(string root, bool autoDelete)
    {
        Root = Path.GetFullPath(root);
        AutoDelete = autoDelete;
        try { _entries = Load(); }
        catch { _entries = []; }
    }

    public IReadOnlyList<QuarantineEntry> GetAll()
    {
        lock (_gate) return _entries.ToList();
    }

    /// <summary>Öğeyi karantinaya taşır. Kayıt yazılamazsa öğeye dokunulmaz.</summary>
    public bool Move(string path, long size, string source)
    {
        var id = Guid.NewGuid().ToString("N")[..IdLength];
        var container = Path.Join(Root, id);
        string? stored = null;
        try
        {
            if (!SafePath.IsLiteral(path)) return false;
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (!string.Equals(NormalizeOriginal(path), path, StringComparison.OrdinalIgnoreCase)) return false;
            stored = StoredPathFor(id, Path.GetFileName(path));
            if (stored is null) return false;

            if (!Directory.Exists(Root))
            {
                Directory.CreateDirectory(Root);
                try { File.SetAttributes(Root, File.GetAttributes(Root) | FileAttributes.Hidden); } catch { }
            }
            if (!IsPlainDirectory(Root)) return false;

            var isDirectory = (File.GetAttributes(path) & FileAttributes.Directory) != 0;
            var entry = new QuarantineEntry
            {
                Id = id,
                OriginalPath = path,
                Size = size,
                IsDirectory = isDirectory,
                QuarantinedAt = DateTime.Now,
                Source = source,
                StoredPath = stored,
                AutoDeletes = AutoDelete,
            };

            Directory.CreateDirectory(container);
            WriteRecord(entry);
            if (isDirectory) Directory.Move(path, stored);
            else File.Move(path, stored);

            lock (_gate) _entries.Add(entry);
            return true;
        }
        catch
        {
            // Öğe yine de taşınmış olabilir (ör. kopyalandı ama eskisi silinemedi): o zaman kaydı kalsın.
            if (stored is null || !Exists(stored)) RemoveRecord(id);
            return false;
        }
    }

    /// <summary>Öğeyi eski yerine geri taşır. Hata varsa açıklamasını döndürür.</summary>
    public string? Restore(QuarantineEntry entry)
    {
        if (entry.IsOrphan)
            return Loc.F("Eski konumu bilinmiyor. Dosya Gezgini'nden elle taşıyabilirsiniz: {0}", entry.StoredPath);
        if (!IsSafe(entry))
            return Loc.T("Karantina klasörü değiştirilmiş; güvenlik için işlem yapılmadı.");

        var target = entry.OriginalPath;
        if (Exists(target))
            return Loc.T("Orijinal konumda aynı adlı bir öğe zaten var.");

        try
        {
            if (Path.GetDirectoryName(target) is { Length: > 0 } parent) Directory.CreateDirectory(parent);
            if ((File.GetAttributes(entry.StoredPath) & FileAttributes.Directory) != 0) Directory.Move(entry.StoredPath, target);
            else File.Move(entry.StoredPath, target);
        }
        catch (Exception ex)
        {
            return ex.Message;
        }

        Forget(entry);
        return null;
    }

    /// <summary>Öğeyi kalıcı olarak siler. İçinde kullanımda olan bir dosya varsa hiçbirine dokunulmaz.</summary>
    public bool Purge(QuarantineEntry entry) => Purge(entry, out _);

    /// <param name="freed">Gerçekten açılan alan; başka yerden de bağlantısı olan dosyalar yer açmaz.</param>
    public bool Purge(QuarantineEntry entry, out long freed)
    {
        freed = 0;
        if (!IsSafe(entry)) return false;
        try
        {
            if (Exists(entry.StoredPath))
            {
                long shared = FileIdentity.SharedBytes(entry.StoredPath, entry.IsDirectory, CancellationToken.None);
                // Tür kayda değil diske göre belirlenir. Bağlantıların (junction) hedefine girilmez.
                if ((File.GetAttributes(entry.StoredPath) & FileAttributes.Directory) != 0)
                {
                    if (!CanMove(entry.StoredPath)) return false; // kilitli dosya var: öğe bütün kalsın
                    MarkPartlyPurged(entry, entry.Size);
                    Cleaner.DeleteDirectoryPermanent(entry.StoredPath);
                    if (Directory.Exists(entry.StoredPath))
                    {
                        MarkPartlyPurged(entry, JunkScanner.MeasureDirectory(entry.StoredPath, CancellationToken.None).Size);
                        return false;
                    }
                }
                else
                {
                    File.SetAttributes(entry.StoredPath, FileAttributes.Normal);
                    File.Delete(entry.StoredPath);
                }
                freed = Math.Max(0, entry.Size - shared);
            }
        }
        catch
        {
            return false;
        }

        Forget(entry);
        return true;
    }

    /// <summary>Windows, içinde açık dosya olan klasörün adını değiştirtmez: silmeye başlamadan önce böyle denenir.</summary>
    private static bool CanMove(string folder)
    {
        var probe = Path.Join(Path.GetDirectoryName(folder), ProbeName);
        try
        {
            Directory.Move(folder, probe);
            Directory.Move(probe, folder);
            return true;
        }
        catch
        {
            if (!Directory.Exists(folder) && Directory.Exists(probe)) try { Directory.Move(probe, folder); } catch { }
            return false;
        }
    }

    /// <summary>Uygulama silme sırasında kapansa bile öğe sonradan bütünmüş gibi görünmesin.</summary>
    private void MarkPartlyPurged(QuarantineEntry entry, long remaining)
    {
        entry.PartlyPurged = true;
        entry.Size = remaining;
        if (!entry.IsOrphan) WriteRecord(entry);
    }

    /// <summary><paramref name="cutoff"/> tarihinden eski öğeleri siler. Silinen boyutu döndürür.</summary>
    public long PurgeExpired(DateTime cutoff, Action<QuarantineEntry>? purged = null)
    {
        long total = 0;
        foreach (var e in GetAll().Where(e => e.AutoDeletes && e.QuarantinedAt < cutoff))
        {
            if (!Purge(e, out var freed)) continue;
            total += freed;
            purged?.Invoke(e);
        }
        return total;
    }

    // ------------------------------------------------------------------ Yol güvenliği

    private static bool IsValidId(string? id) => id is { Length: IdLength } && id.All(char.IsAsciiHexDigitLower);

    /// <summary>kök\id\ad yolunu üretir; sonuç tam olarak o klasörün içinde değilse null.</summary>
    private string? StoredPathFor(string id, string name)
    {
        if (!IsValidId(id) || string.IsNullOrWhiteSpace(name) || name[^1] is '.' or ' ' || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        var container = Path.Join(Root, id);
        var stored = Path.Join(container, name);
        // Windows sondaki nokta ve boşlukları atar ("..." klasörün kendisi olur), "CON" gibi adları aygıta çevirir.
        return string.Equals(Path.GetDirectoryName(Path.GetFullPath(stored)), container, StringComparison.OrdinalIgnoreCase) ? stored : null;
    }

    /// <summary>
    /// Kayıttaki eski konumu doğrular. Öğeler hep kendi sürücüsünde saklandığı için sonuç her zaman
    /// karantinanın sürücüsündedir (USB diskin harfi değişmiş olabilir). Geçersizse null.
    /// </summary>
    private string? NormalizeOriginal(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('/') || !Path.IsPathFullyQualified(path) ||
            path.StartsWith(@"\\?\") || path.StartsWith(@"\\.\")) return null;
        var relative = path[(Path.GetPathRoot(path)?.Length ?? 0)..].Trim('\\');
        if (relative.Split('\\').Any(s => s is "" or "." or "..")) return null;
        return Path.Join(Path.GetPathRoot(Root), relative);
    }

    private static bool IsPlainDirectory(string path)
    {
        try
        {
            var a = File.GetAttributes(path);
            return (a & FileAttributes.Directory) != 0 && (a & FileAttributes.ReparsePoint) == 0;
        }
        catch { return false; }
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>
    /// Kayıt bu karantinaya ait mi ve kök ile kapsayıcı klasör hâlâ gerçek klasör mü (junction değil)?
    /// Her işlemden hemen önce bakılır. Kökün üstündeki klasörlere bakılmaz: AppData'yı junction ile
    /// başka yere taşımak kullanıcının meşru seçimi olabilir.
    /// </summary>
    private bool IsSafe(QuarantineEntry entry)
    {
        lock (_gate) if (!_entries.Contains(entry)) return false;
        return IsPlainDirectory(Root) && IsPlainDirectory(Path.Join(Root, entry.Id));
    }

    // ------------------------------------------------------------------ Kayıtlar

    private string RecordPath(string id) => Path.Join(Root, id + ".json");

    /// <summary>Önce geçici dosyaya yazar, sonra yerine koyar: çökmede yarım kayıt kalmaz.</summary>
    private void WriteRecord(QuarantineEntry entry)
    {
        var temp = Path.Join(Root, $"{entry.Id}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(fs, entry, Json);
                fs.Flush(flushToDisk: true);
            }
            File.Move(temp, RecordPath(entry.Id), overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch { }
            throw;
        }
    }

    /// <summary>Kaydı ve boş kaldıysa kapsayıcı klasörü siler.</summary>
    private void RemoveRecord(string id)
    {
        try { File.Delete(RecordPath(id)); } catch { }
        try { Directory.Delete(Path.Join(Root, id), recursive: false); } catch { }
    }

    private void Forget(QuarantineEntry entry)
    {
        lock (_gate) _entries.Remove(entry);
        RemoveRecord(entry.Id);
    }

    private List<QuarantineEntry> Load()
    {
        var result = new List<QuarantineEntry>();
        if (!IsPlainDirectory(Root)) return result;

        // Paralel: ilk okumada virüs tarayıcı her dosyayı yavaşlatır, binlerce kayıtta saniyeler sürer.
        var records = Directory.EnumerateFiles(Root, "*.json").AsParallel().WithDegreeOfParallelism(8)
            .Select(ReadRecord).OfType<QuarantineEntry>().ToDictionary(e => e.Id);
        MigrateLegacyManifest(records);

        foreach (var container in Directory.EnumerateDirectories(Root))
        {
            var id = Path.GetFileName(container);
            if (!IsValidId(id) || !IsPlainDirectory(container)) continue;
            try
            {
                if (records.GetValueOrDefault(id) is { } record && Attach(record, container) is { } entry) result.Add(entry);
                else result.AddRange(FindOrphans(id, container));
            }
            catch { }
        }

        if (AutoDelete) RemoveStaleRecords(records.Keys.Except(result.Select(e => e.Id)));
        return result;
    }

    /// <summary>Bozuksa ya da kimliği dosya adıyla uyuşmuyorsa null: öğe o zaman kayıtsız olarak listelenir.</summary>
    private static QuarantineEntry? ReadRecord(string file)
    {
        var id = Path.GetFileNameWithoutExtension(file);
        if (!IsValidId(id)) return null;
        try { return JsonSerializer.Deserialize<QuarantineEntry>(File.ReadAllText(file)) is { } e && e.Id == id ? e : null; }
        catch { return null; }
    }

    /// <summary>Diskten okunan kaydı doğrular ve gerçek öğeye bağlar; olmuyorsa null.</summary>
    private QuarantineEntry? Attach(QuarantineEntry record, string container)
    {
        if (NormalizeOriginal(record.OriginalPath) is not { } original) return null;
        if (StoredPathFor(record.Id, Path.GetFileName(original)) is not { } stored) return null;
        // Uygulama tam silmeyi denerken kapandıysa öğe geçici adıyla kalmıştır.
        var probe = Path.Join(container, ProbeName);
        if (!Exists(stored) && Directory.Exists(probe)) Directory.Move(probe, stored);
        if (!Exists(stored)) return null;
        return new QuarantineEntry
        {
            Id = record.Id,
            OriginalPath = original,
            Size = Math.Max(0, record.Size),
            PartlyPurged = record.PartlyPurged,
            IsDirectory = Directory.Exists(stored),
            QuarantinedAt = record.QuarantinedAt == default ? Directory.GetCreationTime(container) : record.QuarantinedAt,
            Source = record.Source ?? "",
            StoredPath = stored,
            AutoDeletes = AutoDelete,
        };
    }

    /// <summary>Kaydı olmayan ya da kaydına güvenilmeyen öğeler. Otomatik silinmezler.</summary>
    private static IEnumerable<QuarantineEntry> FindOrphans(string id, string container)
    {
        foreach (var path in Directory.EnumerateFileSystemEntries(container))
        {
            var attributes = File.GetAttributes(path);
            var isDirectory = (attributes & FileAttributes.Directory) != 0;
            var isLink = (attributes & FileAttributes.ReparsePoint) != 0;
            yield return new QuarantineEntry
            {
                Id = id,
                OriginalPath = "",
                Size = !isDirectory ? new FileInfo(path).Length
                    : isLink ? 0 : JunkScanner.MeasureDirectory(path, CancellationToken.None).Size,
                IsDirectory = isDirectory,
                QuarantinedAt = Directory.GetCreationTime(container),
                StoredPath = path,
            };
        }
    }

    /// <summary>Kayıt yazıldıktan sonra taşıma hiç yapılmadıysa kalan kayıtlar. Başka bir pencere o anda taşıyor olabilir: bir gün beklenir.</summary>
    private void RemoveStaleRecords(IEnumerable<string> ids)
    {
        foreach (var id in ids.ToList())
        {
            var container = Path.Join(Root, id);
            if (Directory.Exists(container) && Directory.EnumerateFileSystemEntries(container).Any()) continue;
            if (File.GetLastWriteTime(RecordPath(id)) < DateTime.Now.AddDays(-1)) RemoveRecord(id);
        }
    }

    /// <summary>v0.1.0'ın tek dosyalık listesini öğe başına kayda çevirir; eskisi yedek olarak kalır.</summary>
    private void MigrateLegacyManifest(Dictionary<string, QuarantineEntry> records)
    {
        var manifest = Path.Join(Root, LegacyManifest);
        if (!File.Exists(manifest)) return;
        try
        {
            foreach (var e in JsonSerializer.Deserialize<List<QuarantineEntry>>(File.ReadAllText(manifest)) ?? [])
            {
                if (!IsValidId(e?.Id) || !records.TryAdd(e!.Id, e)) continue;
                WriteRecord(e);
            }
            File.Move(manifest, Path.Join(Root, "manifest.eski.json"), overwrite: true);
        }
        catch { /* bozuk ya da salt okunur: öğeler kayıtsız olarak listelenir */ }
    }
}
