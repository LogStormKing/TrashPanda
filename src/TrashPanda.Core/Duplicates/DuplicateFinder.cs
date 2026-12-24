using TrashPanda.Core.Localization;
using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.IO.Hashing;
using TrashPanda.Core.Quarantine;
using TrashPanda.Core.Scanning;
using TrashPanda.Core.Util;

namespace TrashPanda.Core.Duplicates;

public sealed record DuplicateFile(string Path, long Size, DateTime LastWriteTime)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Directory => System.IO.Path.GetDirectoryName(Path) ?? "";
}

public sealed class DuplicateGroup
{
    public required long Size { get; init; }
    public required List<DuplicateFile> Files { get; init; }

    /// <summary>Birer kopya bırakıldığında açılacak alan.</summary>
    public long WastedBytes => Size * (Files.Count - 1);
}

public sealed class DuplicateOptions
{
    public required IReadOnlyList<string> Roots { get; init; }
    public long MinSize { get; init; } = 1024 * 1024;

    /// <summary>
    /// Windows, Program Files, ProgramData ve AppData ile sürüm kontrolü, paket ve oyun klasörleri atlansın.
    /// Oradaki kopyalar normaldir; silinirse proje ya da oyun bozulur.
    /// </summary>
    public bool ExcludeSystem { get; init; } = true;
}

public sealed class DuplicateProgress
{
    private long _files, _candidates, _hashedBytes;
    public long FilesSeen => Interlocked.Read(ref _files);
    public long Candidates => Interlocked.Read(ref _candidates);
    public long HashedBytes => Interlocked.Read(ref _hashedBytes);
    public volatile string Stage = "";
    public volatile string CurrentPath = "";

    internal void AddFile() => Interlocked.Increment(ref _files);
    internal void SetCandidates(long n) => Interlocked.Exchange(ref _candidates, n);
    internal void AddHashed(long n) => Interlocked.Add(ref _hashedBytes, n);
}

/// <summary>
/// Aynı içeriğe sahip dosyaları bulur: önce boyut, sonra dosyanın başı+sonu, en son tam içerik
/// karşılaştırılır (XxHash128). Aynı dosyaya giden sabit bağlantılar (hard link) kopya sayılmaz.
/// </summary>
public static class DuplicateFinder
{
    private const int PartialBytes = 64 * 1024;

    public static List<DuplicateGroup> Find(DuplicateOptions options, DuplicateProgress progress, CancellationToken ct)
    {
        // 1) Dosyaları boyuta göre grupla
        progress.Stage = Loc.T("Dosyalar listeleniyor");
        var bySize = new ConcurrentDictionary<long, ConcurrentBag<DuplicateFile>>();
        var excluded = options.ExcludeSystem ? SystemFolders() : [];

        Parallel.ForEach(options.Roots, new ParallelOptions { CancellationToken = ct }, root =>
        {
            var enumOptions = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                // Bağlantılar (junction) ve yalnızca bulutta duran dosyalar okunmaz.
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline,
            };
            var e = new FileSystemEnumerable<DuplicateFile>(root,
                (ref FileSystemEntry x) => new DuplicateFile(x.ToFullPath(), x.Length, x.LastWriteTimeUtc.LocalDateTime), enumOptions)
            {
                ShouldRecursePredicate = (ref FileSystemEntry x) => !IsExcludedDir(x.ToFullPath(), excluded, options.ExcludeSystem),
                ShouldIncludePredicate = (ref FileSystemEntry x) => !x.IsDirectory && x.Length >= options.MinSize && SafePath.IsLiteral(x.ToFullPath()),
            };

            int i = 0;
            foreach (var f in e)
            {
                if ((++i & 0x3FF) == 0) ct.ThrowIfCancellationRequested();
                progress.AddFile();
                progress.CurrentPath = f.Path;
                bySize.GetOrAdd(f.Size, _ => []).Add(f);
            }
        });

        var sizeGroups = bySize.Values.Where(b => b.Count > 1).Select(b => b.ToList()).ToList();
        progress.SetCandidates(sizeGroups.Sum(g => g.Count));

        // 2) Sabit bağlantıları ele, 3) başı+sonu karşılaştır, 4) tam içerik karşılaştır
        progress.Stage = Loc.T("Dosya içerikleri karşılaştırılıyor");
        var result = new ConcurrentBag<DuplicateGroup>();

        Parallel.ForEach(sizeGroups.OrderByDescending(g => g.First().Size),
            new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 4 }, group =>
            {
                var unique = RemoveHardLinks(group);
                if (unique.Count < 2) return;

                foreach (var partial in GroupByHash(unique, full: false, progress, ct))
                {
                    var candidates = partial;
                    // Küçük dosyalarda baş+son zaten tüm içeriği kapsar.
                    var fullGroups = candidates[0].Size <= PartialBytes * 2
                        ? [candidates]
                        : GroupByHash(candidates, full: true, progress, ct);

                    foreach (var g in fullGroups)
                        result.Add(new DuplicateGroup
                        {
                            Size = g[0].Size,
                            Files = g.OrderBy(f => f.LastWriteTime).ToList(),
                        });
                }
            });

        progress.Stage = Loc.T("Tamamlandı");
        return result.OrderByDescending(g => g.WastedBytes).ToList();
    }

    private static List<List<DuplicateFile>> GroupByHash(List<DuplicateFile> files, bool full,
        DuplicateProgress progress, CancellationToken ct)
    {
        var groups = new Dictionary<UInt128, List<DuplicateFile>>();
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            progress.CurrentPath = f.Path;
            var hash = full ? HashFull(f.Path, progress, ct) : HashPartial(f.Path, f.Size, progress);
            if (hash is null) continue; // okunamadı
            if (!groups.TryGetValue(hash.Value, out var list)) groups[hash.Value] = list = [];
            list.Add(f);
        }
        return groups.Values.Where(g => g.Count > 1).ToList();
    }

    private static FileStream? Open(string path)
    {
        try
        {
            return new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.ReadWrite | FileShare.Delete,
                BufferSize = 0,
                Options = FileOptions.SequentialScan,
            });
        }
        catch { return null; }
    }

    private static UInt128? HashPartial(string path, long size, DuplicateProgress progress)
    {
        using var fs = Open(path);
        if (fs is null) return null;
        try
        {
            var hasher = new XxHash128();
            var buffer = new byte[PartialBytes];
            int read = fs.ReadAtLeast(buffer, (int)Math.Min(PartialBytes, size), throwOnEndOfStream: false);
            hasher.Append(buffer.AsSpan(0, read));
            if (size > PartialBytes * 2)
            {
                fs.Seek(-PartialBytes, SeekOrigin.End);
                read = fs.ReadAtLeast(buffer, PartialBytes, throwOnEndOfStream: false);
                hasher.Append(buffer.AsSpan(0, read));
            }
            else if (size > PartialBytes)
            {
                read = fs.ReadAtLeast(buffer, PartialBytes, throwOnEndOfStream: false);
                hasher.Append(buffer.AsSpan(0, read));
            }
            progress.AddHashed(Math.Min(size, PartialBytes * 2));
            return hasher.GetCurrentHashAsUInt128();
        }
        catch { return null; }
    }

    private static UInt128? HashFull(string path, DuplicateProgress progress, CancellationToken ct)
    {
        using var fs = Open(path);
        if (fs is null) return null;
        try
        {
            var hasher = new XxHash128();
            var buffer = new byte[1024 * 1024];
            int read;
            while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                hasher.Append(buffer.AsSpan(0, read));
                progress.AddHashed(read);
            }
            return hasher.GetCurrentHashAsUInt128();
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    /// <summary>Dosya aramadan beri aynı mı? Kopya silinmeden önce hem silinecek hem kalacak dosya için bakılır.</summary>
    public static bool IsUnchanged(DuplicateFile file)
    {
        try
        {
            var info = new FileInfo(file.Path);
            return info.Exists && info.Length == file.Size && info.LastWriteTime == file.LastWriteTime;
        }
        catch { return false; }
    }

    // ------------------------------------------------------------------ Sabit bağlantılar

    /// <summary>Aynı fiziksel dosyaya giden yolları (hard link) tek kayda indirir.</summary>
    private static List<DuplicateFile> RemoveHardLinks(List<DuplicateFile> files)
    {
        var seen = new HashSet<(uint, ulong)>();
        var result = new List<DuplicateFile>(files.Count);
        foreach (var f in files)
        {
            try
            {
                using var h = File.OpenHandle(f.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                // Bağlantı sayısına bakılmaz: tek bağlantılı dosyaya da iki yoldan ulaşılabilir (iç içe seçilen
                // klasörler, subst, ağ paylaşımı). Kimliği 0 dönen ağ sürücüleri ayırt edilemez.
                if (FileIdentity.Read(h) is { Id: not 0 } id && !seen.Add((id.Volume, id.Id))) continue;
                result.Add(f);
            }
            catch
            {
                // Açılamayan dosya karşılaştırılamaz; listeye alma.
            }
        }
        return result;
    }

    // ------------------------------------------------------------------ Hariç klasörler

    /// <summary>İçindeki dosyaları bir programın yönettiği klasörler: sürüm kontrolü, indirilen paketler, oyunlar.</summary>
    private static readonly HashSet<string> ManagedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".svn", ".hg", ".vs", "node_modules", ".venv", "venv", "site-packages", "__pycache__",
        ".gradle", ".nuget", ".m2", ".cargo", ".rustup",
        "SteamLibrary", "steamapps", "Epic Games", "Riot Games", "GOG Games", "XboxGames", "WindowsApps",
    };

    /// <summary>Klasör, bir programın yönettiği klasörlerden birinin içinde mi (ya da kendisi mi)?</summary>
    internal static bool IsInManagedFolder(string folder) => folder.Split('\\').Any(ManagedFolders.Contains);

    private static string[] SystemFolders()
    {
        static string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        return new[]
        {
            F(Environment.SpecialFolder.Windows),
            F(Environment.SpecialFolder.ProgramFiles),
            F(Environment.SpecialFolder.ProgramFilesX86),
            F(Environment.SpecialFolder.CommonApplicationData),
            F(Environment.SpecialFolder.ApplicationData),
            F(Environment.SpecialFolder.LocalApplicationData),
            Path.Join(Path.GetDirectoryName(F(Environment.SpecialFolder.LocalApplicationData)), "LocalLow"),
        }.Where(p => !string.IsNullOrEmpty(p)).Select(p => p.TrimEnd('\\')).ToArray();
    }

    private static bool IsExcludedDir(string path, string[] excluded, bool skipManaged)
    {
        var name = Path.GetFileName(path);
        if (skipManaged && ManagedFolders.Contains(name)) return true;
        if (name.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) ||
            QuarantineStore.IsQuarantinePath(path) ||
            ScanExclusions.IsExcluded(path))
            return true;

        foreach (var ex in excluded)
            if (path.Equals(ex, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
