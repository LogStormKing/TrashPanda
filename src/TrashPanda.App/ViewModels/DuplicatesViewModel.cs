using TrashPanda.Core.Localization;
using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrashPanda.App.Services;
using TrashPanda.Core.Duplicates;
using TrashPanda.Core.Junk;
using TrashPanda.Core.Safety;
using TrashPanda.Core.Util;

namespace TrashPanda.App.ViewModels;

public sealed partial class DuplicateFileViewModel(DuplicateFile file, DuplicateGroupViewModel group) : ObservableObject
{
    public DuplicateFile File { get; } = file;
    public DuplicateGroupViewModel Group { get; } = group;
    public string Name => File.Name;
    public string Directory => File.Directory;
    public string FullPath => File.Path;
    public DateTime LastWriteTime => File.LastWriteTime;

    [ObservableProperty] public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value) => Group.OnSelectionChanged();

    [RelayCommand] private void ShowInExplorer() => Shell.ShowInExplorer(FullPath);
}

public sealed partial class DuplicateGroupViewModel : ObservableObject
{
    private readonly Action _selectionChanged;

    public DuplicateGroupViewModel(DuplicateGroup group, Action selectionChanged)
    {
        Size = group.Size;
        _selectionChanged = selectionChanged;
        foreach (var f in group.Files) Files.Add(new DuplicateFileViewModel(f, this));
    }

    public long Size { get; }
    public ObservableCollection<DuplicateFileViewModel> Files { get; } = [];
    public long WastedBytes => Size * Math.Max(0, Files.Count - 1);
    public string Header => Loc.F("{0} kopya · her biri {1} · boşa giden {2}", Files.Count, SizeFormatter.Format(Size), SizeFormatter.Format(WastedBytes));

    /// <summary>Gruptaki tüm kopyalar seçiliyse uyarı gösterilir (en az biri kalmalı).</summary>
    public bool AllSelected => Files.Count > 0 && Files.All(f => f.IsSelected);

    internal void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(AllSelected));
        _selectionChanged();
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(WastedBytes));
        OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(AllSelected));
    }
}

/// <summary>Kopya bulucunun ana pencereden kullandıkları.</summary>
public interface IDuplicateHost
{
    /// <summary>Üstte seçili sürücüler.</summary>
    IReadOnlyList<string> SelectedDriveRoots { get; }
    /// <summary>Silinen dosyaları diğer sayfalardan da çıkarır.</summary>
    void NotifyDeleted(IReadOnlyList<(string Path, long Size)> files, DeleteMode mode);
}

/// <summary>"Kopya Dosyalar" sekmesi.</summary>
public sealed partial class DuplicatesViewModel : ObservableObject
{
    private readonly IDuplicateHost _main;
    private readonly IDialogs _dialogs;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private DuplicateProgress? _progress;
    private bool _selectingMany;

    public DuplicatesViewModel(IDuplicateHost main, IDialogs? dialogs = null)
    {
        _main = main;
        _dialogs = dialogs ?? WindowDialogs.Instance;
        _timer.Tick += (_, _) =>
        {
            if (_progress is not { } p) return;
            ProgressText = p.Candidates > 0
                ? Loc.F("{0}: {1} aday dosya · {2} okundu", p.Stage, SizeFormatter.Count(p.Candidates), SizeFormatter.Format(p.HashedBytes))
                : $"{p.Stage}: {Loc.F("{0} dosya", SizeFormatter.Count(p.FilesSeen))}";
            CurrentPath = p.CurrentPath;
        };
    }

    public ObservableCollection<DuplicateGroupViewModel> Groups { get; } = [];

    /// <summary>Seçenekler: en küçük dosya boyutu (MB) ve sistem klasörlerini atla.</summary>
    [ObservableProperty] public partial int MinSizeIndex { get; set; } = 1;
    [ObservableProperty] public partial bool ExcludeSystem { get; set; } = true;

    public IReadOnlyList<DeleteModeOption> Modes { get; } = DeleteModeOption.CreateAll();
    [ObservableProperty] public partial int ModeIndex { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FindCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool HasRun { get; set; }
    [ObservableProperty] public partial string ProgressText { get; set; } = "";
    [ObservableProperty] public partial string CurrentPath { get; set; } = "";
    [ObservableProperty] public partial string SummaryText { get; set; } = Loc.T("Üstte sürücüleri seçip 'Kopyaları bul' düğmesine basın.");

    public long SelectedBytes => Groups.Sum(g => g.Files.Count(f => f.IsSelected) * g.Size);
    public int SelectedCount => Groups.Sum(g => g.Files.Count(f => f.IsSelected));
    public bool HasGroups => Groups.Count > 0;

    /// <summary>Karantina süresi değişince silme yöntemindeki gün sayısını yeniler.</summary>
    public void RefreshRetention() { foreach (var m in Modes) m.Refresh(); }

    private static readonly long[] MinSizes = [100 * 1024, 1024 * 1024, 10 * 1024 * 1024, 100 * 1024 * 1024];

    private void SelectionChanged()
    {
        if (_selectingMany) return; // binlerce kutu birden değişirken toplam yalnızca sonunda hesaplanır
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedCount));
    }

    private bool CanFind() => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanFind), IncludeCancelCommand = true)]
    private async Task FindAsync(CancellationToken token)
    {
        var roots = _main.SelectedDriveRoots;
        if (roots.Count == 0)
        {
            SummaryText = Loc.T("Üstteki sürücü kartlarından en az birini seçin.");
            return;
        }

        IsRunning = true;
        Groups.Clear();
        SelectionChanged();
        OnPropertyChanged(nameof(HasGroups));
        _progress = new DuplicateProgress();
        var options = new DuplicateOptions
        {
            Roots = roots,
            MinSize = MinSizes[Math.Clamp(MinSizeIndex, 0, MinSizes.Length - 1)],
            ExcludeSystem = ExcludeSystem,
        };
        SummaryText = "";
        _timer.Start();
        var progress = _progress;
        var started = DateTime.Now;

        try
        {
            var groups = await Task.Run(() => DuplicateFinder.Find(options, progress, token), token);
            Load(groups);

            long wasted = groups.Sum(g => g.WastedBytes);
            SummaryText = groups.Count == 0
                ? Loc.F("Kopya dosya bulunamadı ({0} dosya incelendi).", SizeFormatter.Count(progress.FilesSeen))
                : Loc.F("{0} grup, {1} dosya · ", SizeFormatter.Count(groups.Count), SizeFormatter.Count(groups.Sum(g => g.Files.Count))) +
                  Loc.F("kopyalar silinirse {0} açılır · {1:0} sn", SizeFormatter.Format(wasted), (DateTime.Now - started).TotalSeconds);
            HasRun = true;
        }
        catch (OperationCanceledException)
        {
            SummaryText = Loc.T("Arama iptal edildi.");
        }
        finally
        {
            _timer.Stop();
            ProgressText = "";
            CurrentPath = "";
            IsRunning = false;
            OnPropertyChanged(nameof(HasGroups));
        }
    }

    public void Load(IReadOnlyList<DuplicateGroup> groups)
    {
        Groups.Clear();
        foreach (var g in groups)
            Groups.Add(new DuplicateGroupViewModel(g, SelectionChanged));
        SelectionChanged();
        OnPropertyChanged(nameof(HasGroups));
    }

    /// <summary>Her grupta silinebilecek kopyaları seçer; en eskisi ve bir programın yönettiği dosyalar kalır.</summary>
    [RelayCommand]
    private void SmartSelect()
    {
        var selection = new DuplicateSelection();
        SelectMany(g => selection.Suggest([.. g.Files.Select(f => f.File)]));
    }

    [RelayCommand]
    private void SelectNone() => SelectMany(_ => []);

    private void SelectMany(Func<DuplicateGroupViewModel, IReadOnlyCollection<DuplicateFile>> choose)
    {
        _selectingMany = true;
        try
        {
            foreach (var g in Groups)
            {
                var chosen = choose(g);
                foreach (var f in g.Files) f.IsSelected = chosen.Contains(f.File);
            }
        }
        finally { _selectingMany = false; }
        SelectionChanged();
    }

    [RelayCommand]
    private async Task DeleteSelectedAsync()
    {
        if (IsBusy || IsRunning) return;
        var selected = Groups.SelectMany(g => g.Files.Where(f => f.IsSelected)).ToList();
        if (selected.Count == 0) return;

        if (Groups.FirstOrDefault(g => g.AllSelected) is { } all)
        {
            await _dialogs.InfoAsync(Loc.T("Her gruptan en az bir dosya kalmalı"),
                Loc.F("Bir grupta tüm kopyalar seçili:\n\n{0}\n\nDosyanın tamamen kaybolmaması için her gruptan en az birini seçimden çıkarın.", all.Files[0].Name));
            return;
        }

        // Dosya sistemine bakar; çok sayıda dosyada pencereyi dondurmasın.
        var (protectedFile, reason, managed) = await Task.Run(() =>
        {
            foreach (var f in selected)
                if (SafetyGuard.GetProtectionReason(f.FullPath) is { } why) return (f, why, []);
            var selection = new DuplicateSelection();
            return ((DuplicateFileViewModel?)null, "", selected.Where(f => selection.ShouldKeep(f.File)).Select(f => f.FullPath).ToList());
        });
        if (protectedFile is not null)
        {
            await _dialogs.InfoAsync(Loc.T("Korunan dosya"), $"{protectedFile.FullPath}\n\n{reason}");
            return;
        }

        var mode = Modes[Math.Clamp(ModeIndex, 0, Modes.Count - 1)].Mode;
        long bytes = selected.Sum(f => f.Group.Size);
        var modeText = mode switch
        {
            DeleteMode.Quarantine => Loc.T("karantinaya alınacak (Karantina sekmesinden geri yüklenebilir)"),
            DeleteMode.RecycleBin => Loc.T("Geri Dönüşüm Kutusu'na gönderilecek"),
            _ => Loc.T("KALICI olarak silinecek (geri alınamaz)"),
        };
        var message = Loc.F("{0} kopya dosya ({1}) {2}.\n\nHer gruptan seçilmeyen dosyalar yerinde kalır.", SizeFormatter.Count(selected.Count), SizeFormatter.Format(bytes), modeText);
        if (managed.Count > 0)
            message += "\n\n⚠ " + Loc.F("{0} dosya bir projenin, oyunun ya da programın parçası; silinirse o program bozulabilir:", managed.Count) +
                       "\n" + string.Join("\n", managed.Take(5)) + (managed.Count > 5 ? "\n…" : "");
        if (!await _dialogs.ConfirmAsync(Loc.T("Kopyaları sil"), message, MainViewModel.ModeButtonText(mode), danger: managed.Count > 0 || mode == DeleteMode.Permanent) ||
            IsBusy || IsRunning)
            return;

        IsBusy = true;
        using var operation = RunningOperations.Begin(Loc.T("Kopya dosyalar siliniyor."));
        // Kalacak kopyalar baştan belirlenir: silme sürerken bir kutunun işareti kaldırılsa bile son kopya silinmesin.
        var keptFiles = selected.Select(f => f.Group).Distinct().ToDictionary(g => g, g => g.Files.Where(x => !x.IsSelected).Select(x => x.File).ToList());
        var deleted = new List<(string Path, long Size)>();
        long freed = 0;
        int failed = 0, changed = 0;
        try
        {
            foreach (var f in selected)
            {
                // Aramadan sonra dosya değişmiş ya da kalacak kopya kaybolmuş olabilir: o zaman bu bir kopya değildir.
                var kept = keptFiles[f.Group];
                if (!await Task.Run(() => DuplicateFinder.IsUnchanged(f.File) && kept.Any(DuplicateFinder.IsUnchanged)))
                {
                    changed++;
                    continue;
                }
                var path = f.FullPath;
                var size = f.Group.Size;
                var r = await Task.Run(() => Cleaner.DeletePath(path, size, false, mode, "Kopya dosyalar"));
                if (r.FailedItems == 0)
                {
                    freed += r.FreedBytes;
                    deleted.Add((path, size));
                    f.Group.Files.Remove(f);
                    f.Group.Refresh();
                }
                else failed++;
            }

            foreach (var g in Groups.Where(g => g.Files.Count < 2).ToList())
                Groups.Remove(g);
        }
        finally
        {
            IsBusy = false;
            if (deleted.Count > 0) _main.NotifyDeleted(deleted, mode);
            SelectionChanged();
            OnPropertyChanged(nameof(HasGroups));
        }

        SummaryText = (mode == DeleteMode.Quarantine ? Loc.F("{0} kopya karantinaya alındı.", SizeFormatter.Format(freed)) : Loc.F("{0} kopya silindi.", SizeFormatter.Format(freed))) +
                      (failed > 0 ? Loc.F(" {0} dosya silinemedi (kullanımda olabilir).", failed) : "") +
                      (changed > 0 ? Loc.F(" {0} dosya, kendisi ya da kalan kopyası değiştiği için silinmedi; yeniden arayın.", changed) : "");
    }
}
