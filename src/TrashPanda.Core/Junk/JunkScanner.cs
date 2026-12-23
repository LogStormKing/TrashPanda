using System.IO.Enumeration;
using TrashPanda.Core.Native;
using Microsoft.Win32;

namespace TrashPanda.Core.Junk;

/// <summary>Çöp kategorilerinin diskte ne kadar yer kapladığını ölçer.</summary>
public static class JunkScanner
{
    private static readonly EnumerationOptions TopLevel = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
    };

    private static readonly EnumerationOptions Deep = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = true,
        // Junction/symlink içine girme: başka yerdeki veriyi silmeyelim / saymayalım.
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    public static IReadOnlyList<JunkMeasurement> MeasureAll(IEnumerable<JunkCategory> categories, CancellationToken ct)
    {
        var list = categories.ToList();
        var results = new JunkMeasurement[list.Count];
        Parallel.For(0, list.Count, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 4 },
            i => results[i] = Measure(list[i], ct));
        return results;
    }

    public static JunkMeasurement Measure(JunkCategory category, CancellationToken ct)
    {
        var m = new JunkMeasurement { Category = category };

        if (category.Kind == JunkKind.RecycleBin)
        {
            var (size, count) = ShellNative.QueryRecycleBin();
            m.TotalBytes = size;
            m.FileCount = count;
            return m;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in category.Targets)
        {
            foreach (var path in ResolvePattern(target.PathPattern))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    CollectItems(target, path, m, seen, ct);
                }
                catch (UnauthorizedAccessException) { m.HadAccessDenied = true; }
                catch (IOException) { }
            }
        }

        m.TotalBytes = m.Items.Sum(i => i.Size);
        m.FileCount = m.Items.Sum(i => i.FileCount);
        m.Items.Sort((a, b) => b.Size.CompareTo(a.Size));
        return m;
    }

    private static void CollectItems(JunkTarget target, string path, JunkMeasurement m, HashSet<string> seen, CancellationToken ct)
    {
        var cutoff = target.MinAgeDays > 0 ? DateTime.UtcNow.AddDays(-target.MinAgeDays) : DateTime.MaxValue;

        if (target.DeleteSelf)
        {
            if (File.Exists(path))
            {
                var fi = new FileInfo(path);
                if (fi.LastWriteTimeUtc < cutoff && seen.Add(path))
                    m.Items.Add(new JunkItem(path, fi.Length, 1, false, target.MinAgeDays));
            }
            else if (Directory.Exists(path) && seen.Add(path))
            {
                var (size, files, denied, newest) = MeasureDirectory(path, ct);
                m.HadAccessDenied |= denied;
                if (newest < cutoff) m.Items.Add(new JunkItem(path, size, files, true, target.MinAgeDays));
            }
            return;
        }

        if (!Directory.Exists(path)) return;

        // Belirli dosya desenleri: yalnızca eşleşen dosyalar.
        if (target.FilePatterns is { Length: > 0 } patterns)
        {
            var opts = target.Recursive ? Deep : TopLevel;
            var e = new FileSystemEnumerable<JunkItem>(path,
                (ref FileSystemEntry x) => new JunkItem(x.ToFullPath(), x.Length, 1, false, target.MinAgeDays), opts)
            {
                ShouldIncludePredicate = (ref FileSystemEntry x) =>
                {
                    if (x.IsDirectory || x.LastWriteTimeUtc.UtcDateTime >= cutoff) return false;
                    foreach (var p in patterns)
                        if (FileSystemName.MatchesSimpleExpression(p, x.FileName)) return true;
                    return false;
                },
            };
            foreach (var item in e)
                if (seen.Add(item.Path)) m.Items.Add(item);
            return;
        }

        // Klasörün tüm içeriği: en üst seviyedeki her dosya/klasör bir öğe olur.
        var top = new FileSystemEnumerable<(string Path, bool IsDir, long Len, DateTime Write, bool Reparse)>(path,
            (ref FileSystemEntry x) => (x.ToFullPath(), x.IsDirectory, x.Length, x.LastWriteTimeUtc.UtcDateTime,
                (x.Attributes & FileAttributes.ReparsePoint) != 0),
            TopLevel);

        foreach (var entry in top)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.Write >= cutoff) continue;
            if (!seen.Add(entry.Path)) continue;

            if (entry.IsDir)
            {
                if (entry.Reparse)
                {
                    // Bağlantının kendisi silinir, hedefi değil; yer kaplamaz.
                    m.Items.Add(new JunkItem(entry.Path, 0, 0, true, target.MinAgeDays));
                    continue;
                }
                var (size, files, denied, newest) = MeasureDirectory(entry.Path, ct);
                m.HadAccessDenied |= denied;
                // Klasörün kendi tarihi derindeki değişiklikleri göstermez: içinde yeni bir şey varsa hâlâ kullanılıyordur.
                if (newest >= cutoff) continue;
                m.Items.Add(new JunkItem(entry.Path, size, files, true, target.MinAgeDays));
            }
            else
            {
                m.Items.Add(new JunkItem(entry.Path, entry.Len, 1, false, target.MinAgeDays));
            }
        }
    }

    /// <summary>Öğe taramadan sonra değişti mi? Yaş sınırı olan öğeler silinmeden hemen önce buna bakılır.</summary>
    internal static bool ChangedSinceScan(JunkItem item, CancellationToken ct)
    {
        if (item.MinAgeDays <= 0) return false;
        var cutoff = DateTime.UtcNow.AddDays(-item.MinAgeDays);
        var info = item.IsDirectory ? (FileSystemInfo)new DirectoryInfo(item.Path) : new FileInfo(item.Path);
        if (!info.Exists) return false;
        if (info.LastWriteTimeUtc >= cutoff) return true;
        // Bağlantının hedefine bakılmaz: yalnızca bağlantının kendisi silinir.
        return item.IsDirectory && (info.Attributes & FileAttributes.ReparsePoint) == 0
            && MeasureDirectory(item.Path, ct).Newest >= cutoff;
    }

    /// <summary>Klasörün boyutu, dosya sayısı ve içindeki (alt klasörler dahil) en son değişiklik (UTC).</summary>
    internal static (long Size, long Files, bool Denied, DateTime Newest) MeasureDirectory(string path, CancellationToken ct)
    {
        long size = 0, files = 0;
        var newest = DateTime.MinValue;
        try
        {
            var e = new FileSystemEnumerable<(bool IsDir, long Len, DateTime Write)>(path,
                (ref FileSystemEntry x) => (x.IsDirectory, x.Length, x.LastWriteTimeUtc.UtcDateTime), Deep);
            foreach (var (isDir, len, write) in e)
            {
                if (write > newest) newest = write;
                if (isDir) continue;
                size += len;
                if ((++files & 0xFFF) == 0) ct.ThrowIfCancellationRequested();
            }
            return (size, files, false, newest);
        }
        catch (UnauthorizedAccessException) { return (size, files, true, newest); }
        catch (IOException) { return (size, files, false, newest); }
    }

    /// <summary>
    /// "%LOCALAPPDATA%\Google\Chrome\User Data\*\Cache" gibi bir deseni gerçek yollara çevirir.
    /// </summary>
    public static IEnumerable<string> ResolvePattern(string pattern)
    {
        var expanded = ExpandTokens(pattern);
        if (expanded is null) return [];
        expanded = Environment.ExpandEnvironmentVariables(expanded);
        if (expanded.Contains('%')) return []; // tanımsız ortam değişkeni

        if (!expanded.Contains('*')) return [expanded];

        var parts = expanded.Split('\\');
        IEnumerable<string> current = [parts[0] + "\\"];
        for (int i = 1; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part.Length == 0) continue;
            if (part.Contains('*'))
            {
                current = current.SelectMany(dir =>
                {
                    try { return Directory.EnumerateDirectories(dir, part, TopLevel).ToList(); }
                    catch { return new List<string>(); }
                });
            }
            else
            {
                current = current.Select(dir => Path.Join(dir, part));
            }
        }
        return current.ToList();
    }

    private static string? ExpandTokens(string pattern)
    {
        if (pattern.Contains("{STEAM}"))
        {
            var steam = GetSteamPath();
            if (steam is null) return null;
            pattern = pattern.Replace("{STEAM}", steam);
        }
        if (pattern.Contains("{DOWNLOADS}"))
            pattern = pattern.Replace("{DOWNLOADS}", GetDownloadsPath());
        return pattern;
    }

    private static string? GetSteamPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var p = key?.GetValue("SteamPath") as string;
            if (string.IsNullOrWhiteSpace(p)) return null;
            p = Path.GetFullPath(p.Replace('/', '\\'));
            return Directory.Exists(p) ? p : null;
        }
        catch { return null; }
    }

    private static string GetDownloadsPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
            if (key?.GetValue("{374DE290-123F-4565-9164-39C4925E467B}", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string p
                && !string.IsNullOrWhiteSpace(p))
                return Environment.ExpandEnvironmentVariables(p);
        }
        catch { }
        return Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }
}
