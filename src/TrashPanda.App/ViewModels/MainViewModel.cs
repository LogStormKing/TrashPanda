using TrashPanda.Core.Localization;
using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrashPanda.App.Services;
using TrashPanda.Core.Drives;
using TrashPanda.Core.Junk;
using TrashPanda.Core.Knowledge;
using TrashPanda.Core.History;
using TrashPanda.Core.Reports;
using TrashPanda.Core.Quarantine;
using TrashPanda.App.Controls;
using TrashPanda.Core.Safety;
using TrashPanda.Core.Scanning;
using TrashPanda.Core.Util;

namespace TrashPanda.App.ViewModels;

public partial class MainViewModel : ObservableObject, IItemActions
{
    private const int LargestCount = 500;

    private readonly Dictionary<DirNode, TreeNodeViewModel> _dirVms = new(ReferenceEqualityComparer.Instance);
    private readonly DispatcherTimer _timer;

    public MainViewModel()
    {
        IsAdmin = AdminHelper.IsAdministrator();
        ApplySettings();
        Settings.Changed += (_, _) => ApplySettings();
        Settings.DrivesChanged += (_, _) => LoadDrives();
        Junk = new JunkViewModel(IsAdmin);
        Junk.Cleaned += (_, _) => RefreshDriveSpace();
        Programs = new ProgramsViewModel(IsAdmin);
        _ = Programs.RefreshAsync();
        Quarantine = new QuarantineViewModel();
        Quarantine.Changed += (_, _) => RefreshDriveSpace();
        Junk.QuarantineChanged += (_, _) => Quarantine.Reload();
        _ = Quarantine.StartupAsync();
        Duplicates = new DuplicatesViewModel(this);
        Advice.SpaceChanged += (_, _) => RefreshDriveSpace();
        _ = Health.RefreshAsync();
        _ = History.ReloadAsync();
        HookHome();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) =>
        {
            foreach (var d in Drives) d.Tick();
            var current = Drives.FirstOrDefault(d => d.IsScanning)?.Progress?.CurrentPath;
            if (current is not null) CurrentPath = current;
        };

        LoadDrives();
    }

    public bool IsAdmin { get; }
    public string AdminText => IsAdmin ? Loc.T("Yönetici olarak çalışıyor") : Loc.T("Normal kullanıcı (bazı sistem klasörleri okunamaz)");

    public JunkViewModel Junk { get; }

    public ProgramsViewModel Programs { get; }
    public QuarantineViewModel Quarantine { get; }
    public DuplicatesViewModel Duplicates { get; }
    public AdviceViewModel Advice { get; } = new();
    public SettingsViewModel Settings { get; } = new();
    public DeletionLogViewModel DeletionLog { get; } = new();

    /// <summary>Tepsi simgesi ve boş alan izleyicisi (pencere oluşturunca atanır).</summary>
    public TrashPanda.App.Services.TrayService? Tray { get; set; }

    private void ApplySettings()
    {
        var s = Settings.Model;
        ScanExclusions.Set(s.ExcludedFolders);
        QuarantineStore.RetentionDays = s.QuarantineDays;
        Tray?.Apply(s.CloseToTray, s.WatchFreeSpace, s.WatchFreePercent);
    }
    public HealthViewModel Health { get; } = new();
    public HistoryViewModel History { get; } = new();

    private List<ScanResult> _lastResults = [];
    private long _lastJunkBytes;

    /// <summary>Kopya bulucu ve diğer modüllerin kullanacağı, seçili sürücü kökleri.</summary>
    public IReadOnlyList<string> SelectedDriveRoots => Drives.Where(d => d.IsSelected).Select(d => d.Summary.RootPath).ToList();

    public string ScanMethodHint => IsAdmin
        ? Loc.T("Hızlı tarama (MFT) etkin")
        : Loc.T("Yönetici olarak başlatılırsa NTFS sürücüler çok daha hızlı (MFT) taranır");

    public ObservableCollection<DriveItemViewModel> Drives { get; } = [];
    public ObservableCollection<TreeNodeViewModel> TreeRoots { get; } = [];
    public ObservableCollection<FileRowViewModel> LargestFiles { get; } = [];
    public ObservableCollection<FolderRowViewModel> LargestFolders { get; } = [];
    public ObservableCollection<FileTypeRowViewModel> FileTypes { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    public partial bool IsScanning { get; set; }

    [ObservableProperty] public partial bool HasResults { get; set; }
    [ObservableProperty] public partial string StatusText { get; set; } = Loc.T("Taramak istediğiniz sürücüleri seçip \"Tara\" düğmesine basın.");
    [ObservableProperty] public partial string CurrentPath { get; set; } = "";
    [ObservableProperty] public partial string SummaryText { get; set; } = "";
    [ObservableProperty] public partial bool IsBusy { get; set; }

    // ------------------------------------------------------------------ Sürücüler

    [RelayCommand]
    private void LoadDrives()
    {
        if (IsScanning) return;
        Drives.Clear();
        var s = Settings.Model;
        foreach (var d in DriveService.GetDrives(s.IncludeNetwork))
        {
            if (d.Type == DriveType.Removable && !s.IncludeRemovable) continue;
            Drives.Add(new DriveItemViewModel(d));
        }
    }

    private void RefreshDriveSpace()
    {
        foreach (var d in Drives) d.RefreshSpace();
    }

    [RelayCommand]
    private async Task RestartAsAdmin()
    {
        if (!Shell.RestartAsAdmin())
            await Dialogs.InfoAsync(Loc.T("Yönetici izni"), Loc.T("Yönetici izni verilmedi. Uygulama normal kullanıcı olarak çalışmaya devam ediyor."));
    }

    // ------------------------------------------------------------------ Tarama

    private bool CanScan() => !IsScanning;

    [RelayCommand(CanExecute = nameof(CanScan), IncludeCancelCommand = true)]
    private async Task ScanAsync(CancellationToken token)
    {
        var selected = Drives.Where(d => d.IsSelected).ToList();
        if (selected.Count == 0)
        {
            StatusText = Loc.T("En az bir sürücü seçin.");
            return;
        }

        IsScanning = true;
        ClearResults();
        foreach (var d in Drives)
        {
            d.Result = null;
            d.ScanPercent = 0;
            d.Status = d.IsSelected ? Loc.T("Sırada…") : Loc.T("Taranmadı");
        }
        StatusText = Loc.F("{0} sürücü taranıyor…", selected.Count);
        _timer.Start();

        var started = DateTime.Now;
        var scanner = new DriveScanner(topFileCount: LargestCount);
        var junkTask = Task.Run(() => JunkScanner.MeasureAll(JunkCatalog.All, token), token);

        try
        {
            // Tüm sürücüler aynı anda taranır.
            await Task.WhenAll(selected.Select(d => ScanDriveAsync(d, scanner, token)));
            var junk = await junkTask;

            var results = selected.Where(d => d.Result is not null).Select(d => d.Result!).ToList();
            BuildResults(results);
            Junk.Load(junk);
            Programs.SetSizeLookup(path => FindDirNode(path)?.Size);

            // Faz 3: öneriler ve geçmiş kaydı
            _lastResults = results;
            _lastJunkBytes = junk.Sum(m => m.TotalBytes);
            Advice.Load(results);
            foreach (var d in selected.Where(d => d.Result is not null))
                d.TopContents = string.Join(" · ", FileTypeCatalog.Summarize(d.Result!.Extensions).Take(2)
                    .Select(t => $"{t.Category} {SizeFormatter.Format(t.Bytes)}"));
            RefreshHome();
            try
            {
                // Klasör analizi tüm sürücüyü temsil etmez; geçmişe yazılmaz.
                if (results.Any(r => r.Drive.Format == FolderFormat)) throw new OperationCanceledException(Loc.T("klasör"));
                var junkBytes = _lastJunkBytes;
                await Task.Run(() => ScanHistory.Save(ScanHistory.CreateSnapshot(results, junkBytes, "Elle")));
                await History.ReloadAsync();
            }
            catch { /* geçmiş kaydı başarısız olsa da tarama sonucu gösterilir */ }
            ExportReportCommand.NotifyCanExecuteChanged();

            var elapsed = DateTime.Now - started;
            StatusText = Loc.F("Tarama tamamlandı ({0:0.0} sn).", elapsed.TotalSeconds);
        }
        catch (OperationCanceledException)
        {
            StatusText = Loc.T("Tarama iptal edildi.");
            foreach (var d in selected.Where(d => d.Result is null))
            {
                d.Status = Loc.T("İptal edildi");
                d.IsScanning = false;
            }
        }
        finally
        {
            _timer.Stop();
            CurrentPath = "";
            IsScanning = false;
        }
    }

    private static async Task ScanDriveAsync(DriveItemViewModel d, DriveScanner scanner, CancellationToken token)
    {
        d.Progress = new ScanProgress();
        d.IsScanning = true;
        d.Status = Loc.T("Taranıyor…");
        var progress = d.Progress;
        var result = await Task.Run(() =>
        {
            if (MftScanner.CanUse(d.Summary))
            {
                try { return MftScanner.Scan(d.Summary, progress, LargestCount, token); }
                catch (OperationCanceledException) { throw; }
                catch { /* MFT okunamadı: klasör taramasına geç */ }
            }
            return scanner.Scan(d.Summary, progress, token);
        }, token);
        d.Result = result;
        d.IsScanning = false;
        d.ScanPercent = 100;
        d.Status = Loc.F("{0} dosya · {1:0.0} sn · {2}", SizeFormatter.Count(result.Root.FileCount), result.Duration.TotalSeconds, Loc.T(result.Method)) +
                   (result.InaccessibleFolders > 0 ? Loc.F(" · {0} klasöre erişilemedi", SizeFormatter.Count(result.InaccessibleFolders)) : "");
    }

    private void ClearResults()
    {
        _dirVms.Clear();
        TreeRoots.Clear();
        LargestFiles.Clear();
        LargestFolders.Clear();
        FileTypes.Clear();
        MapDrives.Clear();
        MapRoot = null;
        SelectedTreeNode = null;
        SummaryText = "";
        HasResults = false;
    }

    private void BuildResults(List<ScanResult> results)
    {
        if (results.Count == 0) return;

        // Klasör ağacı: her sürücü bir kök.
        foreach (var r in results)
        {
            var root = new TreeNodeViewModel(r.Root, null, this, $"{r.Drive.DisplayName}");
            root.Percent = r.Drive.UsedSpace > 0 ? Math.Min(100, r.Root.Size * 100.0 / r.Drive.UsedSpace) : 0;
            TreeRoots.Add(root);
        }
        if (TreeRoots.Count == 1) TreeRoots[0].IsExpanded = true;

        // En büyük dosyalar (tüm sürücüler birlikte).
        foreach (var f in results.SelectMany(r => r.LargestFiles).OrderByDescending(f => f.Size).Take(LargestCount))
            LargestFiles.Add(new FileRowViewModel(f, this));

        // En büyük klasörler.
        foreach (var node in FindLargestFolders(results.Select(r => r.Root), LargestCount))
            LargestFolders.Add(new FolderRowViewModel(node, this));
        ResetFilters();

        // Dosya türleri.
        var extensions = FileTypeCatalog.Merge(results.Select(r => r.Extensions));
        var types = FileTypeCatalog.Summarize(extensions);
        long total = Math.Max(1, types.Sum(t => t.Bytes));
        foreach (var t in types)
        {
            FileTypes.Add(new FileTypeRowViewModel
            {
                Category = t.Category,
                Bytes = t.Bytes,
                Count = t.Count,
                Percent = t.Bytes * 100.0 / total,
                TopExtensions = string.Join(", ", t.TopExtensions.Select(e =>
                    $"{(e.Extension.Length == 0 ? Loc.T("(uzantısız)") : e.Extension)} {SizeFormatter.Format(e.Bytes)}")),
            });
        }

        // Harita
        foreach (var r in results)
            MapDrives.Add(new MapDrive(r.Drive.DisplayName, r.Root));
        SelectedMapDrive = MapDrives.FirstOrDefault();

        long files = results.Sum(r => r.Root.FileCount);
        long folders = results.Sum(r => r.Root.FolderCount);
        long bytes = results.Sum(r => r.Root.Size);
        SummaryText = Loc.F("{0} sürücüde {1} dosya, {2} klasör, toplam {3}", results.Count, SizeFormatter.Count(files), SizeFormatter.Count(folders), SizeFormatter.Format(bytes));
        HasResults = true;
    }

    private static List<DirNode> FindLargestFolders(IEnumerable<DirNode> roots, int count)
    {
        var heap = new PriorityQueue<DirNode, long>();
        var stack = new Stack<DirNode>();
        foreach (var r in roots)
            foreach (var c in r.Children) stack.Push(c);

        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (heap.Count < count) heap.Enqueue(n, n.Size);
            else if (n.Size > heap.Peek().Size) heap.EnqueueDequeue(n, n.Size);
            else continue; // bu klasör küçükse alt klasörleri de küçüktür

            foreach (var c in n.Children) stack.Push(c);
        }

        return heap.UnorderedItems.Select(x => x.Element).OrderByDescending(n => n.Size).ToList();
    }

    // ------------------------------------------------------------------ Silme

    public void RegisterDirectory(DirNode node, TreeNodeViewModel vm) => _dirVms[node] = vm;

    // ------------------------------------------------------------------ Rapor

    private bool CanExport() => _lastResults.Count > 0;

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportReport()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("Raporu kaydet"),
            FileName = Loc.F("TrashPanda raporu {0:yyyy-MM-dd HHmm}", DateTime.Now),
            Filter = Loc.T("HTML rapor (*.html)|*.html|CSV tablo (*.csv)|*.csv"),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog() != true) return;

        var data = new ReportData
        {
            Results = _lastResults,
            JunkBytes = _lastJunkBytes,
            JunkCategories = Junk.Categories.Select(c => (c.Name, c.Size)).ToList(),
            Suggestions = Advice.Items.Select(i => i.Model).ToList(),
            Disks = Health.Disks.ToList(),
        };
        var path = dlg.FileName;
        bool csv = dlg.FilterIndex == 2 || path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);
        try
        {
            await Task.Run(() => { if (csv) ReportWriter.WriteCsv(path, data); else ReportWriter.WriteHtml(path, data); });
            StatusText = Loc.F("Rapor kaydedildi: {0}", path);
            Shell.Open(path);
        }
        catch (Exception ex)
        {
            await Dialogs.InfoAsync(Loc.T("Rapor kaydedilemedi"), ex.Message);
        }
    }

    public static string ModeButtonText(DeleteMode mode) => mode switch
    {
        DeleteMode.Quarantine => "Karantinaya al",
        DeleteMode.RecycleBin => Loc.T("Çöp Kutusu'na gönder"),
        _ => Loc.T("Kalıcı olarak sil"),
    };

    /// <summary>Kopya bulucu gibi modüllerin silme sonrası ağacı ve listeleri güncellemesi için.</summary>
    public void NotifyDeleted(string path, bool isDir, long freed)
    {
        ApplyDeletion(path, isDir, fully: true, freed);
        RefreshDriveSpace();
    }

    // ------------------------------------------------------------------ Klasör ağacı: seçili öğe ve "Bu nedir?"

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedInfo), nameof(HasSelectedInfo), nameof(HasSelection))]
    public partial TreeNodeViewModel? SelectedTreeNode { get; set; }

    public ItemInfo? SelectedInfo => SelectedTreeNode is { IsPlaceholder: false } n ? n.Known : null;
    public bool HasSelectedInfo => SelectedInfo is not null;
    public bool HasSelection => SelectedTreeNode is { IsPlaceholder: false };

    // ------------------------------------------------------------------ Harita (treemap)

    public sealed record MapDrive(string Name, DirNode Root)
    {
        public override string ToString() => Name;
    }

    public ObservableCollection<MapDrive> MapDrives { get; } = [];
    public ObservableCollection<DirNode> MapBreadcrumbs { get; } = [];

    [ObservableProperty] public partial MapDrive? SelectedMapDrive { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MapTitle), nameof(MapInfoText), nameof(HasMapInfo))]
    public partial DirNode? MapRoot { get; set; }

    [ObservableProperty] public partial int MapVersion { get; set; }

    public string MapTitle => MapRoot is null ? "" : Loc.F("{0}  ·  {1}  ·  {2} dosya", MapRoot.FullPath, SizeFormatter.Format(MapRoot.Size), SizeFormatter.Count(MapRoot.FileCount));
    public string MapInfoText => MapRoot is not null && KnownItems.Describe(MapRoot.FullPath, true) is { } i ? $"{i.Title}: {i.Description}" : "";
    public bool HasMapInfo => MapInfoText.Length > 0;

    partial void OnSelectedMapDriveChanged(MapDrive? value) => NavigateMap(value?.Root);

    partial void OnMapRootChanged(DirNode? value)
    {
        MapBreadcrumbs.Clear();
        var chain = new List<DirNode>();
        for (var n = value; n is not null; n = n.Parent) chain.Add(n);
        chain.Reverse();
        foreach (var n in chain) MapBreadcrumbs.Add(n);
        MapUpCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    public void NavigateMap(DirNode? node) => MapRoot = node;

    private bool CanMapUp() => MapRoot?.Parent is not null;

    [RelayCommand(CanExecute = nameof(CanMapUp))]
    private void MapUp() => MapRoot = MapRoot?.Parent;

    /// <summary>Haritada sağ tık menüsünden gelen işlem.</summary>
    public async Task MapActionAsync(DirNode node, TreemapAction action)
    {
        if (action == TreemapAction.ShowInExplorer)
        {
            Shell.ShowInExplorer(node.FullPath);
            return;
        }
        var mode = action switch
        {
            TreemapAction.Quarantine => DeleteMode.Quarantine,
            TreemapAction.Recycle => DeleteMode.RecycleBin,
            _ => DeleteMode.Permanent,
        };
        await DeleteAsync(new FolderRowViewModel(node, this), mode);
        // Gösterilen klasör silindiyse bir üste çık.
        if (ReferenceEquals(MapRoot, node) && node.Parent is { } parent && !parent.Children.Contains(node))
            MapRoot = parent;
    }

    public async Task DeleteAsync(DeletableItemViewModel item, DeleteMode mode)
    {
        if (!item.CanDelete || IsBusy) return;

        var reason = SafetyGuard.GetProtectionReason(item.FullPath);
        if (reason is not null)
        {
            await Dialogs.InfoAsync(Loc.T("Bu öğe korunuyor"), reason);
            return;
        }

        var name = Path.GetFileName(item.FullPath);
        var kind = item.IsDirectory ? Loc.T("klasörü") : Loc.T("dosyası");
        var message = mode switch
        {
            DeleteMode.Quarantine => Loc.F("\"{0}\" {1} ({2}) karantinaya alınacak.\n\n{3}\n\n", name, kind, SizeFormatter.Format(item.Size), item.FullPath) +
                                     (QuarantineStore.AutoDeletesFor(item.FullPath)
                                         ? Loc.F("{0} gün boyunca 'Karantina' sekmesinden geri yüklenebilir; sonra otomatik silinir.", QuarantineStore.RetentionDays)
                                         : Loc.T("'Karantina' sekmesinden geri yüklenebilir. Bu sürücüdeki öğeler otomatik silinmez.")),
            DeleteMode.RecycleBin => Loc.F("\"{0}\" {1} ({2}) Geri Dönüşüm Kutusu'na gönderilecek.\n\n{3}\n\nNot: Çöp Kutusu boşaltılana kadar disk alanı açılmaz.", name, kind, SizeFormatter.Format(item.Size), item.FullPath),
            _ => Loc.F("\"{0}\" {1} ({2}) KALICI olarak silinecek. Bu işlem geri alınamaz.\n\n{3}", name, kind, SizeFormatter.Format(item.Size), item.FullPath),
        };

        // "Elle silmeyin" denen öğelerde (ör. .git, Steam oyunları) neden silinmemesi gerektiği onayda da yazılır.
        var keep = KnownItems.Describe(item.FullPath, item.IsDirectory) is { Verdict: Verdict.Keep } info ? info : null;
        if (keep is not null)
            message += $"\n\n⚠ {keep.VerdictText}: {keep.Title}. {keep.Description} {keep.Advice}".TrimEnd();

        if (!await Dialogs.ConfirmAsync(Loc.T("Silmeyi onayla"), message, ModeButtonText(mode), danger: keep is not null || mode == DeleteMode.Permanent))
            return;

        IsBusy = true;
        StatusText = Loc.F("Siliniyor: {0}", item.FullPath);
        try
        {
            var path = item.FullPath;
            var size = item.Size;
            var isDir = item.IsDirectory;
            var result = await Task.Run(() => Cleaner.DeletePath(path, size, isDir, mode));
            bool fully = result.FailedItems == 0;

            ApplyDeletion(path, isDir, fully, result.FreedBytes);
            RefreshDriveSpace();

            if (mode == DeleteMode.Quarantine) Quarantine.Reload();
            StatusText = fully
                ? (mode == DeleteMode.Quarantine
                    ? Loc.F("{0} karantinaya alındı ({1}).", name, SizeFormatter.Format(result.FreedBytes))
                    : Loc.F("{0} silindi ({1}).", name, SizeFormatter.Format(result.FreedBytes)))
                : Loc.F("{0} kısmen silindi.", name);

            if (!fully)
                await Dialogs.InfoAsync(Loc.T("Tamamen silinemedi"),
                    Loc.T("Bazı dosyalar kullanımda olduğu ya da izin olmadığı için silinemedi.\n\n") +
                    Loc.F("Silinen: {0}", SizeFormatter.Format(result.FreedBytes)));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Silinen öğeyi ağaçtan ve listelerden çıkarır, boyutları günceller.</summary>
    private void ApplyDeletion(string path, bool isDir, bool fully, long freed)
    {
        TreeNodeViewModel? refreshFrom = null;

        if (isDir)
        {
            var node = FindDirNode(path);
            if (node?.Parent is { } parent)
            {
                if (fully)
                {
                    parent.SubtractFromAncestors(node.Size, node.FileCount);
                    parent.RemoveChild(node);
                    if (_dirVms.Remove(node, out var vm))
                        vm.Parent?.Children.Remove(vm);
                }
                else
                {
                    node.SubtractFromAncestors(freed, 0);
                }
                refreshFrom = FindNearestVm(fully ? parent : node);
            }
        }
        else
        {
            var dirNode = FindDirNode(Path.GetDirectoryName(path) ?? "");
            if (dirNode is not null)
            {
                if (fully) dirNode.RemoveDirectFile(freed);
                else dirNode.SubtractFromAncestors(freed, 0);

                if (fully && _dirVms.TryGetValue(dirNode, out var dirVm))
                    dirVm.RemoveFileChild(path);
                refreshFrom = FindNearestVm(dirNode);
            }
        }

        refreshFrom?.RefreshUpwards();
        MapVersion++;
        OnPropertyChanged(nameof(MapTitle));

        if (fully)
        {
            var prefix = path.TrimEnd('\\') + "\\";
            foreach (var row in LargestFiles.Where(f =>
                         string.Equals(f.FullPath, path, StringComparison.OrdinalIgnoreCase) ||
                         f.FullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
                LargestFiles.Remove(row);

            foreach (var row in LargestFolders.Where(f =>
                         string.Equals(f.FullPath, path, StringComparison.OrdinalIgnoreCase) ||
                         f.FullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
                LargestFolders.Remove(row);
        }
        foreach (var row in LargestFolders) row.Refresh();
    }

    private TreeNodeViewModel? FindNearestVm(DirNode? node)
    {
        for (var n = node; n is not null; n = n.Parent)
            if (_dirVms.TryGetValue(n, out var vm)) return vm;
        return null;
    }

    private DirNode? FindDirNode(string path)
    {
        var root = Drives.Select(d => d.Result?.Root)
            .FirstOrDefault(r => r is not null && path.StartsWith(r.Name, StringComparison.OrdinalIgnoreCase));
        if (root is null) return null;

        var relative = path[root.Name.Length..].Trim('\\');
        if (relative.Length == 0) return root;

        var node = root;
        foreach (var part in relative.Split('\\'))
        {
            node = node.Children.FirstOrDefault(c => string.Equals(c.Name, part, StringComparison.OrdinalIgnoreCase));
            if (node is null) return null;
        }
        return node;
    }
}
