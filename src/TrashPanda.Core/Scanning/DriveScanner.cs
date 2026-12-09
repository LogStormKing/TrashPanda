using System.Diagnostics;
using System.IO.Enumeration;
using TrashPanda.Core.Drives;

namespace TrashPanda.Core.Scanning;

/// <summary>
/// Bir sürücüyü paralel olarak tarar ve klasör ağacı, en büyük dosyalar ve
/// uzantı istatistiklerini çıkarır.
/// </summary>
public sealed class DriveScanner
{
    // OneDrive gibi bulut dosyalarının "diskte değil" işaretleri.
    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;
    private const FileAttributes CloudOnlyMask = FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess;

    private static readonly EnumerationOptions Options = new()
    {
        // Klasör açılamazsa istisna fırlasın ki "erişilemedi" olarak sayabilelim
        // (alt klasörlere zaten tek tek biz iniyoruz).
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        AttributesToSkip = 0, // gizli ve sistem dosyaları da sayılsın
        ReturnSpecialDirectories = false,
    };

    private readonly int _topFileCount;
    private readonly int _parallelDepth;
    private readonly int _maxParallelism;

    public DriveScanner(int topFileCount = 200, int parallelDepth = 3, int? maxParallelism = null)
    {
        _topFileCount = topFileCount;
        _parallelDepth = parallelDepth;
        _maxParallelism = maxParallelism ?? Math.Clamp(Environment.ProcessorCount, 2, 16);
    }

    public ScanResult Scan(DriveSummary drive, ScanProgress progress, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var ctx = new ScanContext(_topFileCount, progress, ct);
        var root = new DirNode(drive.RootPath, null);

        ScanDirectory(root, drive.RootPath, 0, ctx);

        var extensions = ctx.MergeExtensions();
        return new ScanResult
        {
            Drive = drive,
            Root = root,
            LargestFiles = ctx.GetLargestFiles(),
            Extensions = extensions,
            Duration = sw.Elapsed,
            InaccessibleFolders = progress.Inaccessible,
        };
    }

    private void ScanDirectory(DirNode node, string path, int depth, ScanContext ctx)
    {
        ctx.Token.ThrowIfCancellationRequested();
        ctx.Progress.CurrentPath = path;

        var subDirs = new List<string>();
        long fileBytes = 0, cloudBytes = 0;
        int fileCount = 0;
        var lookup = ctx.LocalExtensions.Value!.GetAlternateLookup<ReadOnlySpan<char>>();

        try
        {
            var enumerable = new FileSystemEnumerable<bool>(path, (ref FileSystemEntry e) =>
            {
                var attrs = e.Attributes;
                if (e.IsDirectory)
                {
                    var name = e.FileName.ToString();
                    // Junction/symlink klasörleri başka bir yeri gösterir; içine girersek
                    // aynı veriyi iki kez sayarız. Bulut (OneDrive) klasörleri ise gerçek klasördür.
                    if ((attrs & FileAttributes.ReparsePoint) != 0 && IsLinkDirectory(Path.Join(path, name)))
                        return false;
                    if (ScanExclusions.Any && ScanExclusions.IsExcluded(Path.Join(path, name)))
                        return false;
                    subDirs.Add(name);
                    return false;
                }

                var length = e.Length;
                if ((attrs & CloudOnlyMask) != 0)
                {
                    cloudBytes += length;
                    return false;
                }

                fileBytes += length;
                fileCount++;

                var ext = Path.GetExtension(e.FileName);
                if (!lookup.TryGetValue(ext, out var acc))
                {
                    acc = new long[2];
                    lookup[ext] = acc;
                }
                acc[0] += length;
                acc[1]++;

                if (length > ctx.TopFileThreshold)
                    ctx.OfferLargeFile(Path.Join(path, e.FileName), length, e.LastWriteTimeUtc.LocalDateTime);

                return true;
            }, Options);

            foreach (var _ in enumerable) { }
        }
        catch (UnauthorizedAccessException)
        {
            node.AccessDenied = true;
            ctx.Progress.AddInaccessible();
        }
        catch (IOException)
        {
            node.AccessDenied = true;
            ctx.Progress.AddInaccessible();
        }

        ctx.Progress.AddFolder(fileCount, fileBytes);

        var children = new DirNode[subDirs.Count];
        for (int i = 0; i < children.Length; i++)
            children[i] = new DirNode(subDirs[i], node);

        if (depth < _parallelDepth && children.Length > 1)
        {
            Parallel.ForEach(children,
                new ParallelOptions { MaxDegreeOfParallelism = _maxParallelism, CancellationToken = ctx.Token },
                child => ScanDirectory(child, Path.Join(path, child.Name), depth + 1, ctx));
        }
        else
        {
            foreach (var child in children)
                ScanDirectory(child, Path.Join(path, child.Name), depth + 1, ctx);
        }

        long size = fileBytes, files = fileCount, folders = children.Length, cloud = cloudBytes;
        foreach (var c in children)
        {
            size += c.Size;
            files += c.FileCount;
            folders += c.FolderCount;
            cloud += c.CloudOnlyBytes;
        }

        Array.Sort(children, static (a, b) => b.Size.CompareTo(a.Size));

        node.Children = children;
        node.DirectFileBytes = fileBytes;
        node.DirectFileCount = fileCount;
        node.Size = size;
        node.FileCount = files;
        node.FolderCount = folders;
        node.CloudOnlyBytes = cloud;
    }

    private static bool IsLinkDirectory(string fullPath)
    {
        try
        {
            // Junction ve sembolik bağlantılar için hedef döner; bulut klasörleri için null.
            return new DirectoryInfo(fullPath).LinkTarget is not null;
        }
        catch
        {
            return true; // emin olamıyorsak içine girmeyelim
        }
    }

    private sealed class ScanContext(int topCount, ScanProgress progress, CancellationToken token)
    {
        private readonly PriorityQueue<FileEntry, long> _top = new();
        private readonly Lock _topLock = new();
        private long _threshold;

        public ScanProgress Progress { get; } = progress;
        public CancellationToken Token { get; } = token;

        public ThreadLocal<Dictionary<string, long[]>> LocalExtensions { get; } =
            new(() => new Dictionary<string, long[]>(StringComparer.OrdinalIgnoreCase), trackAllValues: true);

        public long TopFileThreshold => Interlocked.Read(ref _threshold);

        public void OfferLargeFile(string path, long size, DateTime lastWrite)
        {
            lock (_topLock)
            {
                if (_top.Count >= topCount && size <= _threshold) return;
                _top.Enqueue(new FileEntry(path, size, lastWrite), size);
                if (_top.Count > topCount) _top.Dequeue();
                if (_top.Count >= topCount && _top.TryPeek(out _, out var min))
                    Interlocked.Exchange(ref _threshold, min);
            }
        }

        public IReadOnlyList<FileEntry> GetLargestFiles()
        {
            lock (_topLock)
                return _top.UnorderedItems.Select(x => x.Element).OrderByDescending(f => f.Size).ToList();
        }

        public IReadOnlyList<ExtensionStat> MergeExtensions()
        {
            var merged = new Dictionary<string, ExtensionStat>(StringComparer.OrdinalIgnoreCase);
            foreach (var dict in LocalExtensions.Values)
            {
                foreach (var (ext, acc) in dict)
                {
                    var key = ext.ToLowerInvariant();
                    if (!merged.TryGetValue(key, out var stat))
                        merged[key] = stat = new ExtensionStat { Extension = key };
                    stat.Bytes += acc[0];
                    stat.Count += acc[1];
                }
            }
            LocalExtensions.Dispose();
            return merged.Values.OrderByDescending(s => s.Bytes).ToList();
        }
    }
}
