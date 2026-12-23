using TrashPanda.Core.Localization;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrashPanda.App.Services;
using TrashPanda.Core.Programs;
using TrashPanda.Core.Util;

namespace TrashPanda.App.ViewModels;

public partial class ProgramRowViewModel : ObservableObject
{
    private readonly ProgramsViewModel _owner;

    public ProgramRowViewModel(InstalledProgram program, ProgramsViewModel owner)
    {
        Program = program;
        _owner = owner;
        Size = program.EstimatedBytes;
        SizeFromScan = program.SizeIsMeasured;
    }

    public InstalledProgram Program { get; }
    public string Name => Program.Name;
    public string Publisher => Program.Publisher ?? "";
    public string Version => Program.Version ?? "";
    public DateTime? InstallDate => Program.InstallDate;
    public string Scope => Program.Scope;
    public string Location => Program.InstallLocation ?? "";
    public bool HasLocation => Program.InstallLocation is not null;
    public bool CanUninstall => Program.CanUninstall;
    public bool IsStore => Program.Kind == ProgramKind.Store;
    public string KindText => IsStore ? (Program.Warning is null ? Loc.T("Microsoft Store") : Loc.T("Windows bileşeni")) : Loc.T("Masaüstü");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    public partial long Size { get; set; }

    /// <summary>true: boyut tarama sonucundan (gerçek), false: programın bildirdiği tahmini değer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    public partial bool SizeFromScan { get; set; }

    public string SizeText => Size <= 0 ? "—" : SizeFormatter.Format(Size) + (SizeFromScan ? "" : " *");

    [RelayCommand]
    private Task Uninstall() => _owner.UninstallAsync(this);

    [RelayCommand]
    private void ShowInExplorer()
    {
        if (Program.InstallLocation is { } p) Shell.ShowInExplorer(p);
    }
}

public partial class EmptyFolderViewModel : ObservableObject
{
    public EmptyFolderViewModel(EmptyFolder folder, bool isAdmin)
    {
        Folder = folder;
        NeedsAdmin = folder.RequiresAdmin && !isAdmin;
    }

    public EmptyFolder Folder { get; }
    public string Path => Folder.Path;
    public string Name => System.IO.Path.GetFileName(Folder.Path);
    public string Location => Folder.Location;
    public bool NeedsAdmin { get; }
    public bool CanSelect => !NeedsAdmin;

    public string Details =>
        (Folder.SubfolderCount > 0 ? Loc.F("{0} boş alt klasör", Folder.SubfolderCount) : Loc.T("tamamen boş")) +
        (NeedsAdmin ? Loc.T(" · yönetici yetkisi gerekir") : "");

    [ObservableProperty] public partial bool IsSelected { get; set; }

    public event EventHandler? SelectionChanged;

    partial void OnIsSelectedChanged(bool value) => SelectionChanged?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void ShowInExplorer() => Shell.ShowInExplorer(Folder.Path);
}

public partial class ProgramsViewModel : ObservableObject
{
    private Func<string, long?>? _sizeLookup;

    public ProgramsViewModel(bool isAdmin)
    {
        IsAdmin = isAdmin;
        ProgramsView = CollectionViewSource.GetDefaultView(Programs);
        ProgramsView.Filter = FilterProgram;
        ProgramsView.SortDescriptions.Add(new SortDescription(nameof(ProgramRowViewModel.Size), ListSortDirection.Descending));
    }

    public bool IsAdmin { get; }

    public ObservableCollection<ProgramRowViewModel> Programs { get; } = [];
    public ICollectionView ProgramsView { get; }
    public ObservableCollection<EmptyFolderViewModel> EmptyFolders { get; } = [];

    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial string ProgramsSummary { get; set; } = "";
    [ObservableProperty] public partial int SelectedEmptyCount { get; set; }
    [ObservableProperty] public partial bool HasEmptyFolders { get; set; }
    [ObservableProperty] public partial bool IsLoaded { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(DeleteEmptyFoldersCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial string BusyText { get; set; } = "";

    /// <summary>0 = tümü, 1 = masaüstü, 2 = Microsoft Store</summary>
    [ObservableProperty] public partial int KindFilter { get; set; }

    partial void OnSearchTextChanged(string value) => ProgramsView.Refresh();

    partial void OnKindFilterChanged(int value) => ProgramsView.Refresh();

    private bool FilterProgram(object o)
    {
        var p = (ProgramRowViewModel)o;
        if (KindFilter == 1 && p.IsStore) return false;
        if (KindFilter == 2 && !p.IsStore) return false;
        if (string.IsNullOrWhiteSpace(SearchText)) return true;
        return p.Name.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase) ||
               p.Publisher.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase);
    }

    /// <summary>Tarama bittiğinde program boyutlarını gerçek klasör boyutlarıyla günceller.</summary>
    public void SetSizeLookup(Func<string, long?> lookup)
    {
        _sizeLookup = lookup;
        ApplySizes();
    }

    private void ApplySizes()
    {
        if (_sizeLookup is null) return;
        foreach (var p in Programs)
        {
            if (p.IsStore) continue;
            if (p.Program.InstallLocation is { } loc && _sizeLookup(loc) is long size && size > 0)
            {
                p.Size = size;
                p.SizeFromScan = true;
            }
        }
        ProgramsView.Refresh();
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        long total = Programs.Sum(p => Math.Max(0, p.Size));
        int store = Programs.Count(p => p.IsStore);
        ProgramsSummary = Loc.F("{0} program ({1} masaüstü, {2} Store) · toplam {3}", Programs.Count, Programs.Count - store, store, SizeFormatter.Format(total));
    }

    private bool CanRefresh() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    public async Task RefreshAsync()
    {
        IsBusy = true;
        BusyText = Loc.T("Programlar ve boş klasörler okunuyor…");
        try
        {
            var (programs, empty) = await Task.Run(() =>
            {
                var list = InstalledPrograms.GetAll();
                list.AddRange(StorePrograms.GetAll());
                return (list, EmptyFolderFinder.Find(InstalledLocations(list)));
            });

            Programs.Clear();
            foreach (var p in programs) Programs.Add(new ProgramRowViewModel(p, this));
            ApplySizes();
            UpdateSummary();

            LoadEmptyFolders(empty);
            IsLoaded = true;
        }
        finally
        {
            IsBusy = false;
            BusyText = "";
        }
    }

    private static List<string> InstalledLocations(IEnumerable<InstalledProgram> programs) =>
        programs.Select(p => p.InstallLocation).OfType<string>()
            // Kök klasörleri (ör. "C:\Program Files") sahiplik olarak sayma.
            .Where(l => l.Count(ch => ch == '\\') >= 2)
            .ToList();

    private void LoadEmptyFolders(List<EmptyFolder> folders)
    {
        foreach (var f in EmptyFolders) f.SelectionChanged -= OnEmptySelectionChanged;
        EmptyFolders.Clear();
        foreach (var f in folders)
        {
            var vm = new EmptyFolderViewModel(f, IsAdmin);
            vm.SelectionChanged += OnEmptySelectionChanged;
            EmptyFolders.Add(vm);
        }
        HasEmptyFolders = EmptyFolders.Count > 0;
        UpdateEmptySelection();
    }

    private void OnEmptySelectionChanged(object? sender, EventArgs e) => UpdateEmptySelection();

    private void UpdateEmptySelection()
    {
        SelectedEmptyCount = EmptyFolders.Count(f => f.IsSelected);
        DeleteEmptyFoldersCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void SelectAllEmpty()
    {
        foreach (var f in EmptyFolders) f.IsSelected = f.CanSelect;
    }

    [RelayCommand]
    private void SelectNoEmpty()
    {
        foreach (var f in EmptyFolders) f.IsSelected = false;
    }

    private bool CanDeleteEmpty() => !IsBusy && SelectedEmptyCount > 0;

    [RelayCommand(CanExecute = nameof(CanDeleteEmpty))]
    private async Task DeleteEmptyFoldersAsync()
    {
        var selected = EmptyFolders.Where(f => f.IsSelected).ToList();
        if (selected.Count == 0) return;

        var preview = string.Join("\n", selected.Take(12).Select(f => "• " + f.Path));
        if (selected.Count > 12) preview += Loc.F("\n… ve {0} klasör daha", selected.Count - 12);

        if (!await Dialogs.ConfirmAsync(Loc.T("Boş klasörleri sil"),
                Loc.F("{0} boş klasör silinecek:\n\n{1}\n\n", selected.Count, preview) +
                Loc.T("Bu klasörlerde hiç dosya yok; silmeden hemen önce tekrar kontrol edilir. ") +
                Loc.T("İçine dosya girmiş bir klasör silinmez."),
                Loc.T("Sil"), danger: true))
            return;

        IsBusy = true;
        BusyText = Loc.T("Boş klasörler siliniyor…");
        try
        {
            var paths = selected.Select(f => f.Path).ToList();
            var failed = await Task.Run(() => paths.Where(p => !EmptyFolderFinder.DeleteIfStillEmpty(p)).ToList());
            TrashPanda.Core.Logging.DeletionLog.Add(new TrashPanda.Core.Logging.DeletionEntry
            {
                Source = "Boş program klasörleri", Mode = "Kalıcı", Items = paths.Count - failed.Count, Failed = failed.Count,
            });

            var locations = InstalledLocations(Programs.Select(p => p.Program));
            var fresh = await Task.Run(() => EmptyFolderFinder.Find(locations));
            LoadEmptyFolders(fresh);

            IsBusy = false;
            var msg = Loc.F("{0} boş klasör silindi.", paths.Count - failed.Count);
            if (failed.Count > 0)
                msg += Loc.F("\n\n{0} klasör silinemedi (içine dosya girmiş, kullanımda ya da izin yok):\n", failed.Count) +
                       string.Join("\n", failed.Take(8).Select(p => "• " + p));
            await Dialogs.InfoAsync(Loc.T("Boş klasörler"), msg);
        }
        finally
        {
            IsBusy = false;
            BusyText = "";
        }
    }

    private async Task UninstallStoreAsync(ProgramRowViewModel row)
    {
        if (!await Dialogs.ConfirmAsync(Loc.T("Store uygulamasını kaldır"),
                Loc.F("\"{0}\" ({1}) bu kullanıcı için kaldırılacak.\n\n", row.Name, row.SizeText.TrimEnd('*', ' ')) +
                Loc.T("Uygulamanın verileri de silinir. Gerekirse Microsoft Store'dan yeniden yükleyebilirsiniz.") +
                (row.Program.Warning is { } w ? "\n\n⚠ " + w : ""),
                Loc.T("Kaldır"), danger: true))
            return;

        IsBusy = true;
        BusyText = Loc.F("{0} kaldırılıyor…", row.Name);
        string? error;
        try
        {
            error = await StorePrograms.RemoveAsync(row.Program.PackageFullName!);
        }
        finally
        {
            IsBusy = false;
            BusyText = "";
        }

        if (error is null)
        {
            Programs.Remove(row);
            UpdateSummary();
            LogRemoved(row, "Store paket yöneticisi");
            await Dialogs.InfoAsync(Loc.T("Kaldırıldı"), Loc.F("\"{0}\" kaldırıldı.", row.Name));
        }
        else
        {
            await Dialogs.InfoAsync(Loc.T("Kaldırılamadı"), Loc.F("\"{0}\" kaldırılamadı:\n\n{1}\n\nBazı Windows bileşenleri kaldırılamaz.", row.Name, error));
        }
    }

    public async Task UninstallAsync(ProgramRowViewModel row)
    {
        if (!row.CanUninstall)
        {
            await Dialogs.InfoAsync(Loc.T("Kaldırılamıyor"), Loc.T("Bu program bir kaldırma komutu bildirmemiş. Windows Ayarlar > Uygulamalar bölümünden kaldırmayı deneyin."));
            return;
        }

        if (row.IsStore)
        {
            await UninstallStoreAsync(row);
            return;
        }

        if (!await Dialogs.ConfirmAsync(Loc.T("Programı kaldır"),
                Loc.F("\"{0}\" programının kendi kaldırma aracı açılacak.\n\n", row.Name) +
                Loc.T("Kaldırma işlemini açılan pencerede tamamlayın. Bittiğinde liste ve boş klasörler otomatik yenilenir; ") +
                Loc.T("programdan geriye boş klasör kaldıysa aşağıdaki listede görünür.") +
                (IsAdmin ? "\n\n⚠ " + Loc.T("TrashPanda yönetici olarak çalıştığı için kaldırma aracı da yönetici yetkisiyle açılır.") : ""),
                Loc.T("Kaldırma aracını aç"), danger: true))
            return;

        System.Diagnostics.Process? process;
        try
        {
            process = InstalledPrograms.StartUninstall(row.Program);
        }
        catch (Exception ex)
        {
            await Dialogs.InfoAsync(Loc.T("Kaldırma başlatılamadı"),
                (ex is System.ComponentModel.Win32Exception { NativeErrorCode: 1223 })
                    ? Loc.T("Yönetici izni verilmedi.")
                    : Loc.F("Kaldırma aracı açılamadı:\n{0}", ex.Message));
            return;
        }

        if (process is null) return;
        BusyText = Loc.F("{0} kaldırılıyor… (açılan pencereyi takip edin)", row.Name);
        IsBusy = true;
        try
        {
            await process.WaitForExitAsync();
        }
        catch { }
        finally
        {
            IsBusy = false;
        }

        // Bazı kaldırıcılar işi başka bir işleme devredip hemen kapanır; kısa bir süre bekleyip yenile.
        await Task.Delay(1500);
        await RefreshAsync();
        if (!Programs.Any(p => p.Name == row.Name))
            LogRemoved(row, "Programın kaldırıcısı");
    }

    private static void LogRemoved(ProgramRowViewModel row, string mode) =>
        TrashPanda.Core.Logging.DeletionLog.Add(new TrashPanda.Core.Logging.DeletionEntry
        {
            Source = "Program kaldırma", Mode = mode, Path = row.Name, Items = 1, Bytes = Math.Max(0, row.Size),
        });
}
