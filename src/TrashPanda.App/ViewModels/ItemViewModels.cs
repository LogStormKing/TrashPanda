using TrashPanda.Core.Localization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrashPanda.App.Services;
using TrashPanda.Core.Drives;
using TrashPanda.Core.Junk;
using TrashPanda.Core.Knowledge;
using TrashPanda.Core.Scanning;
using TrashPanda.Core.Util;

namespace TrashPanda.App.ViewModels;

/// <summary>Silme işlemlerini yürüten taraf (MainViewModel).</summary>
public interface IItemActions
{
    Task DeleteAsync(DeletableItemViewModel item, DeleteMode mode);
    void RegisterDirectory(DirNode node, TreeNodeViewModel vm);
}

/// <summary>Ağaçta ya da listelerde sağ tıkla silinebilen her öğe.</summary>
public abstract partial class DeletableItemViewModel(IItemActions actions) : ObservableObject
{
    protected IItemActions Actions { get; } = actions;

    public abstract string FullPath { get; }
    public abstract bool IsDirectory { get; }
    public virtual bool CanDelete => true;

    [ObservableProperty]
    public partial long Size { get; set; }

    private ItemInfo? _known;
    private bool _knownLoaded;

    /// <summary>"Bu nedir?" açıklaması (varsa).</summary>
    public ItemInfo? Known
    {
        get
        {
            if (!_knownLoaded)
            {
                _known = string.IsNullOrEmpty(FullPath) ? null : KnownItems.Describe(FullPath, IsDirectory);
                _knownLoaded = true;
            }
            return _known;
        }
    }

    public string KnownTitle => Known is { } k ? $"{k.Title} · {k.VerdictText}" : "";

    [RelayCommand]
    private Task Quarantine() => Actions.DeleteAsync(this, DeleteMode.Quarantine);

    [RelayCommand]
    private Task Recycle() => Actions.DeleteAsync(this, DeleteMode.RecycleBin);

    [RelayCommand]
    private Task DeletePermanent() => Actions.DeleteAsync(this, DeleteMode.Permanent);

    [RelayCommand]
    private void ShowInExplorer() => Shell.ShowInExplorer(FullPath);
}

// ------------------------------------------------------------------ Sürücüler

public partial class DriveItemViewModel : ObservableObject
{
    public DriveItemViewModel(DriveSummary summary)
    {
        Summary = summary;
        IsSelected = summary.Type is DriveType.Fixed or DriveType.Removable;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsedPercent), nameof(UsageText), nameof(FreeText))]
    public partial DriveSummary Summary { get; set; }

    [ObservableProperty] public partial bool IsSelected { get; set; }
    [ObservableProperty] public partial bool IsScanning { get; set; }
    [ObservableProperty] public partial double ScanPercent { get; set; }
    [ObservableProperty] public partial string Status { get; set; } = Loc.T("Taranmadı");
    [ObservableProperty] public partial string TopContents { get; set; } = "";

    public ScanProgress? Progress { get; set; }
    public ScanResult? Result { get; set; }

    public string DisplayName => Summary.DisplayName;
    public string Details => $"{Summary.TypeText} · {Summary.Format}";
    public double UsedPercent => Summary.UsedRatio * 100;
    public string UsageText => Loc.F("{0} / {1} dolu", SizeFormatter.Format(Summary.UsedSpace), SizeFormatter.Format(Summary.TotalSize));
    public string FreeText => Loc.F("{0} boş (%{1:0})", SizeFormatter.Format(Summary.FreeSpace), 100 - UsedPercent);

    /// <summary>
    /// Sürücü listesini yeniler. Yerinde duran sürücülerin seçimi ve tarama sonucu korunur; Dosya Gezgini'nden
    /// analiz edilen klasör de listede kalır.
    /// </summary>
    public static void Merge(System.Collections.ObjectModel.ObservableCollection<DriveItemViewModel> current, IReadOnlyList<DriveSummary> found)
    {
        // Aynı harfe başka bir disk takılmış olabilir: boyutu ya da biçimi farklıysa aynı sürücü değildir.
        static bool Same(DriveSummary a, DriveSummary b) =>
            a.RootPath.Equals(b.RootPath, StringComparison.OrdinalIgnoreCase) && a.TotalSize == b.TotalSize && a.Format == b.Format && a.Label == b.Label;

        foreach (var gone in current.Where(c => c.Summary.Format != MainViewModel.FolderFormat && !found.Any(f => Same(c.Summary, f))).ToList())
            current.Remove(gone);

        var index = current.Count(c => c.Summary.Format == MainViewModel.FolderFormat);
        foreach (var d in found)
        {
            if (current.FirstOrDefault(c => Same(c.Summary, d)) is { } known)
            {
                known.Summary = d;
                current.Move(current.IndexOf(known), index++);
            }
            else current.Insert(index++, new DriveItemViewModel(d));
        }
    }

    /// <summary>Tarama sırasında zamanlayıcı tarafından çağrılır.</summary>
    public void Tick()
    {
        if (Progress is null || !IsScanning) return;
        var used = Math.Max(1, Summary.UsedSpace);
        ScanPercent = Math.Min(99, Progress.Bytes * 100.0 / used);
        Status = Loc.F("{0} dosya · {1}", SizeFormatter.Count(Progress.Files), SizeFormatter.Format(Progress.Bytes));
    }

    /// <summary>Doluluğu diskten okur. Kopuk bir ağ sürücüsü beklemeyi uzatmasın diye birkaç saniye sonra vazgeçer.</summary>
    public async Task RefreshSpaceAsync()
    {
        var root = Path.GetPathRoot(Summary.RootPath) ?? Summary.RootPath;
        var read = Task.Run(() =>
        {
            try
            {
                var d = new DriveInfo(root);
                return d.IsReady ? (d.TotalSize, d.TotalFreeSpace) : ((long, long)?)null;
            }
            catch { return null; }
        });
        if (await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(5))) == read && await read is var (total, free))
            Summary = Summary with { TotalSize = total, FreeSpace = free };
    }
}

// ------------------------------------------------------------------ Klasör ağacı

public partial class TreeNodeViewModel : DeletableItemViewModel
{
    private const int MaxFilesShown = 1000;

    private readonly string _fullPath;
    private readonly bool _isDirectory;
    private bool _loaded;

    /// <summary>Klasör düğümü.</summary>
    public TreeNodeViewModel(DirNode dir, TreeNodeViewModel? parent, IItemActions actions, string? displayName = null)
        : base(actions)
    {
        Dir = dir;
        Parent = parent;
        _fullPath = dir.FullPath;
        _isDirectory = true;
        Name = displayName ?? dir.Name;
        IsRoot = parent is null;
        Size = dir.Size;
        Info = BuildDirInfo(dir);
        actions.RegisterDirectory(dir, this);

        if (dir.Children.Length > 0 || dir.DirectFileCount > 0)
            Children.Add(Placeholder(Loc.T("Yükleniyor…"), this, actions));
    }

    /// <summary>Dosya ya da bilgi satırı düğümü.</summary>
    private TreeNodeViewModel(string fullPath, string name, long size, string info, bool isPlaceholder,
        TreeNodeViewModel parent, IItemActions actions) : base(actions)
    {
        _fullPath = fullPath;
        _isDirectory = false;
        Name = name;
        Size = size;
        Info = info;
        IsPlaceholder = isPlaceholder;
        Parent = parent;
    }

    private static TreeNodeViewModel Placeholder(string text, TreeNodeViewModel parent, IItemActions actions, long size = 0) =>
        new("", text, size, "", true, parent, actions);

    public DirNode? Dir { get; }
    public TreeNodeViewModel? Parent { get; }
    public string Name { get; }
    public bool IsRoot { get; }
    public bool IsPlaceholder { get; }
    public override string FullPath => _fullPath;
    public override bool IsDirectory => _isDirectory;
    public override bool CanDelete => !IsPlaceholder && !IsRoot;
    public bool IsFile => !_isDirectory && !IsPlaceholder;

    [ObservableProperty] public partial ObservableCollection<TreeNodeViewModel> Children { get; set; } = [];
    [ObservableProperty] public partial double Percent { get; set; }
    [ObservableProperty] public partial string Info { get; set; }
    [ObservableProperty] public partial bool IsExpanded { get; set; }

    private static string BuildDirInfo(DirNode d)
    {
        var s = Loc.F("{0} dosya", SizeFormatter.Count(d.FileCount));
        if (d.AccessDenied) s += Loc.T(" · erişim yok");
        if (d.CloudOnlyBytes > 0) s += Loc.F(" · {0} bulutta", SizeFormatter.Format(d.CloudOnlyBytes));
        return s;
    }

    partial void OnIsExpandedChanged(bool value)
    {
        if (value && !_loaded && Dir is not null)
            _ = LoadChildrenAsync();
    }

    private async Task LoadChildrenAsync()
    {
        _loaded = true;
        var dir = Dir!;
        var path = FullPath;

        var files = dir.DirectFileCount > 0
            ? await Task.Run(() => DirectoryContents.ListFiles(path))
            : [];

        var items = new List<TreeNodeViewModel>(dir.Children.Length + Math.Min(files.Count, MaxFilesShown) + 1);
        foreach (var child in dir.Children)
            items.Add(new TreeNodeViewModel(child, this, Actions));

        int shown = Math.Min(files.Count, MaxFilesShown);
        for (int i = 0; i < shown; i++)
        {
            var f = files[i];
            var info = f.CloudOnly ? Loc.T("yalnızca bulutta") : f.LastWriteTime.ToString("dd.MM.yyyy");
            items.Add(new TreeNodeViewModel(f.FullPath, Path.GetFileName(f.FullPath), f.Size, info, false, this, Actions));
        }
        if (files.Count > shown)
        {
            long rest = 0;
            for (int i = shown; i < files.Count; i++) rest += files[i].Size;
            items.Add(Placeholder(Loc.F("… ve {0} küçük dosya daha", SizeFormatter.Count(files.Count - shown)), this, Actions, rest));
        }

        items.Sort((a, b) => b.Size.CompareTo(a.Size));
        Children = new ObservableCollection<TreeNodeViewModel>(items);
        RecalcPercents();
    }

    public void RecalcPercents()
    {
        foreach (var c in Children)
            c.Percent = Size > 0 ? c.Size * 100.0 / Size : 0;
    }

    /// <summary>Model (DirNode) değiştikten sonra bu düğümden köke kadar görünümü günceller.</summary>
    public void RefreshUpwards()
    {
        for (var n = this; n is not null; n = n.Parent)
        {
            if (n.Dir is not null)
            {
                n.Size = n.Dir.Size;
                n.Info = BuildDirInfo(n.Dir);
            }
            n.RecalcPercents();
        }
    }

    public void RemoveFileChild(string path)
    {
        var child = Children.FirstOrDefault(c => c.IsFile && string.Equals(c.FullPath, path, StringComparison.OrdinalIgnoreCase));
        if (child is not null) Children.Remove(child);
    }
}

// ------------------------------------------------------------------ Listeler

public sealed partial class FileRowViewModel : DeletableItemViewModel
{
    public FileRowViewModel(FileEntry entry, IItemActions actions) : base(actions)
    {
        Entry = entry;
        Size = entry.Size;
    }

    public FileEntry Entry { get; }
    public override string FullPath => Entry.FullPath;
    public override bool IsDirectory => false;
    public string Name => Entry.Name;
    public string Directory => Entry.Directory;
    public string Extension => Path.GetExtension(Entry.FullPath).ToLowerInvariant();
    public string Category => FileTypeCatalog.GetCategory(Extension);
    public DateTime LastWriteTime => Entry.LastWriteTime;
}

public sealed partial class FolderRowViewModel : DeletableItemViewModel
{
    public FolderRowViewModel(DirNode node, IItemActions actions) : base(actions)
    {
        Node = node;
        _path = node.FullPath;
        Refresh();
    }

    private readonly string _path;

    public DirNode Node { get; }
    public override string FullPath => _path;
    public override bool IsDirectory => true;
    public string Name => Node.Name;

    [ObservableProperty] public partial long FileCount { get; set; }

    public void Refresh()
    {
        Size = Node.Size;
        FileCount = Node.FileCount;
    }
}

public sealed class FileTypeRowViewModel
{
    public required string Category { get; init; }
    public long Bytes { get; init; }
    public long Count { get; init; }
    public double Percent { get; init; }
    public required string TopExtensions { get; init; }
}

// ------------------------------------------------------------------ Çöp kategorileri

public partial class JunkCategoryViewModel : ObservableObject
{
    public JunkCategoryViewModel(JunkMeasurement m, bool isAdmin)
    {
        Measurement = m;
        var c = m.Category;
        NeedsAdmin = c.RequiresAdmin && !isAdmin;
        CanSelect = m.TotalBytes > 0 && !NeedsAdmin;
        IsSelected = CanSelect && m.Risk == RiskLevel.Safe;

        Note = m.Note is { Length: > 0 } note ? note
            : NeedsAdmin
            ? Loc.T("Yönetici yetkisi gerekiyor (gösterilen boyut eksik olabilir)")
            : m.TotalBytes == 0 ? Loc.T("Temizlenecek bir şey yok")
            : m.HadAccessDenied ? Loc.T("Bazı dosyalara erişilemedi")
            : "";
    }

    public JunkMeasurement Measurement { get; }
    public JunkCategory Category => Measurement.Category;
    public string Group => Category.Group;
    public string Name => Category.Name;
    public string Description => Category.Description;
    public RiskLevel Risk => Measurement.Risk;
    public long Size => Measurement.TotalBytes;
    public long FileCount => Measurement.FileCount;
    public bool NeedsAdmin { get; }
    public bool CanSelect { get; }
    public string Note { get; }
    public bool HasNote => Note.Length > 0;

    [ObservableProperty] public partial bool IsSelected { get; set; }

    public event EventHandler? SelectionChanged;

    partial void OnIsSelectedChanged(bool value) => SelectionChanged?.Invoke(this, EventArgs.Empty);
}
