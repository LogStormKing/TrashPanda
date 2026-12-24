using TrashPanda.Core.Localization;
using TrashPanda.Core.Drives;

namespace TrashPanda.Core.Scanning;

/// <summary>
/// Taranan bir klasör. Bellek tasarrufu için yalnızca klasörler ağaç olarak tutulur;
/// bir klasörün içindeki dosyalar gerektiğinde (ağaçta açıldığında) diskten okunur.
/// </summary>
public sealed class DirNode
{
    private static readonly DirNode[] Empty = [];

    public DirNode(string name, DirNode? parent)
    {
        Name = name;
        Parent = parent;
    }

    public string Name { get; }
    public DirNode? Parent { get; }

    /// <summary>Alt klasörler, boyuta göre büyükten küçüğe sıralı.</summary>
    public DirNode[] Children { get; internal set; } = Empty;

    /// <summary>Klasörün ve tüm alt klasörlerinin toplam boyutu (bayt).</summary>
    public long Size { get; internal set; }

    /// <summary>Yalnızca bu klasörde doğrudan bulunan dosyaların boyutu.</summary>
    public long DirectFileBytes { get; internal set; }

    public int DirectFileCount { get; internal set; }

    /// <summary>Alt klasörler dahil toplam dosya sayısı.</summary>
    public long FileCount { get; internal set; }

    /// <summary>Alt klasörler dahil toplam klasör sayısı.</summary>
    public long FolderCount { get; internal set; }

    /// <summary>Yalnızca bulutta duran (OneDrive vb.) ve diskte yer kaplamayan dosyaların boyutu.</summary>
    public long CloudOnlyBytes { get; internal set; }

    /// <summary>Erişim izni olmadığı için içi okunamadı.</summary>
    public bool AccessDenied { get; internal set; }

    public string FullPath => Parent is null ? Name : Path.Join(Parent.FullPath, Name);

    /// <summary>Bu klasörün altındaki (ya da kendisi olan) klasörü tam yoluyla bulur.</summary>
    public DirNode? Find(string fullPath)
    {
        var self = Path.TrimEndingDirectorySeparator(FullPath).TrimEnd('\\');
        // Sınır kontrolü: "D:\Oyun" araması "D:\Oyunlar" ile karışmasın.
        if (!(fullPath + '\\').StartsWith(self + '\\', StringComparison.OrdinalIgnoreCase)) return null;
        DirNode? node = this;
        foreach (var part in fullPath[Math.Min(self.Length, fullPath.Length)..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            node = node.Children.FirstOrDefault(c => c.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
            if (node is null) return null;
        }
        return node;
    }

    /// <summary>Silme sonrası boyutu bu düğümden köke kadar günceller.</summary>
    public void SubtractFromAncestors(long bytes, long files)
    {
        for (var n = this; n is not null; n = n.Parent)
        {
            n.Size = Math.Max(0, n.Size - bytes);
            n.FileCount = Math.Max(0, n.FileCount - files);
        }
    }

    public void RemoveChild(DirNode child)
    {
        Children = Children.Where(c => !ReferenceEquals(c, child)).ToArray();
        FolderCount = Math.Max(0, FolderCount - child.FolderCount - 1);
    }

    /// <summary>Doğrudan dosya silindiğinde sayaçları günceller.</summary>
    public void RemoveDirectFile(long bytes)
    {
        DirectFileBytes = Math.Max(0, DirectFileBytes - bytes);
        DirectFileCount = Math.Max(0, DirectFileCount - 1);
        SubtractFromAncestors(bytes, 1);
    }
}

public sealed record FileEntry(string FullPath, long Size, DateTime LastWriteTime)
{
    public string Name => Path.GetFileName(FullPath);
    public string Directory => Path.GetDirectoryName(FullPath) ?? "";
}

public sealed class ExtensionStat
{
    public required string Extension { get; init; }
    public long Bytes { get; set; }
    public long Count { get; set; }
}

public sealed class FileTypeStat
{
    /// <summary>Dilden bağımsız grup adı.</summary>
    public required string Key { get; init; }
    public string Category => Loc.T(Key);
    public long Bytes { get; set; }
    public long Count { get; set; }
    public List<ExtensionStat> TopExtensions { get; } = [];
}

public sealed class ScanResult
{
    public required DriveSummary Drive { get; init; }
    public required DirNode Root { get; init; }
    public required IReadOnlyList<FileEntry> LargestFiles { get; init; }
    public required IReadOnlyList<ExtensionStat> Extensions { get; init; }
    public required TimeSpan Duration { get; init; }
    public long InaccessibleFolders { get; init; }

    /// <summary>"MFT (hızlı)" ya da "Klasör taraması". Kayda Türkçe yazılır, ekranda Loc.T ile çevrilir.</summary>
    public string Method { get; init; } = "Klasör taraması";
}

/// <summary>Tarama sırasında arayüzün okuduğu canlı sayaçlar.</summary>
public sealed class ScanProgress
{
    private long _files;
    private long _folders;
    private long _bytes;
    private long _inaccessible;

    public long Files => Interlocked.Read(ref _files);
    public long Folders => Interlocked.Read(ref _folders);
    public long Bytes => Interlocked.Read(ref _bytes);
    public long Inaccessible => Interlocked.Read(ref _inaccessible);

    public volatile string CurrentPath = "";

    internal void AddFolder(long files, long bytes)
    {
        Interlocked.Increment(ref _folders);
        Interlocked.Add(ref _files, files);
        Interlocked.Add(ref _bytes, bytes);
    }

    internal void AddInaccessible() => Interlocked.Increment(ref _inaccessible);

    /// <summary>MFT taramasında sayaçları doğrudan ayarlar.</summary>
    internal void SetSnapshot(long files, long folders, long bytes)
    {
        Interlocked.Exchange(ref _files, files);
        Interlocked.Exchange(ref _folders, folders);
        Interlocked.Exchange(ref _bytes, bytes);
    }
}
