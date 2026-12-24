using TrashPanda.Core.Localization;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrashPanda.App.Services;
using TrashPanda.Core.Junk;
using TrashPanda.Core.Util;

namespace TrashPanda.App.ViewModels;

public partial class JunkViewModel : ObservableObject
{
    private readonly IDialogs _dialogs;
    private readonly Func<IReadOnlyList<JunkMeasurement>> _measure;

    /// <param name="measure">Çöpü ölçer; verilmezse tüm katalog.</param>
    public JunkViewModel(bool isAdmin, IDialogs? dialogs = null, Func<IReadOnlyList<JunkMeasurement>>? measure = null)
    {
        IsAdmin = isAdmin;
        _dialogs = dialogs ?? WindowDialogs.Instance;
        _measure = measure ?? (() => JunkScanner.MeasureAll(JunkCatalog.All, CancellationToken.None));
        CategoriesView = CollectionViewSource.GetDefaultView(Categories);
        CategoriesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(JunkCategoryViewModel.Group)));
    }

    public bool IsAdmin { get; }

    public ObservableCollection<JunkCategoryViewModel> Categories { get; } = [];

    /// <summary>Kategorilerin gruplanmış görünümü (Windows, Tarayıcılar...).</summary>
    public ICollectionView CategoriesView { get; }

    [ObservableProperty] public partial long SelectedBytes { get; set; }
    [ObservableProperty] public partial int SelectedCount { get; set; }
    [ObservableProperty] public partial long TotalBytes { get; set; }
    [ObservableProperty] public partial bool HasData { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CleanCommand), nameof(RefreshCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial string BusyText { get; set; } = "";

    public IReadOnlyList<DeleteModeOption> Modes { get; } = DeleteModeOption.CreateAll();
    [ObservableProperty] public partial int ModeIndex { get; set; }

    private DeleteMode SelectedMode => Modes[Math.Clamp(ModeIndex, 0, Modes.Count - 1)].Mode;

    /// <summary>Temizlik başlayınca ve bitince artar: bir ölçüm sürerken değiştiyse o ölçüm eskimiştir.</summary>
    public int CleanVersion { get; private set; }

    /// <summary>Disk taramasıyla birlikte ölçülen listeyi gösterir ve gösterilen ölçümü döndürür.</summary>
    /// <param name="version">Ölçüm başlarken <see cref="CleanVersion"/> değeri.</param>
    public async Task<IReadOnlyList<JunkMeasurement>> LoadScannedAsync(IReadOnlyList<JunkMeasurement> measured, int version)
    {
        // Süren temizlik bitince listeyi kendisi yeniler; temizlenmiş öğeler eski ölçümle geri gelmesin.
        while (version != CleanVersion && !IsBusy)
        {
            version = CleanVersion;
            measured = await Task.Run(_measure);
        }
        if (!IsBusy) Load(measured);
        return measured;
    }

    /// <summary>Seçilen kategorilerin onayda gösterilen listesi ve uyarıları.</summary>
    private static string Describe(IEnumerable<JunkCategoryViewModel> selected) => string.Join("\n", selected.Select(c =>
        $"• {c.Name} ({SizeFormatter.Format(c.Size)})" + (c.Category.Warning is { } w ? $"\n   ⚠ {w}" : "")));

    /// <summary>Temizlik bittiğinde (sürücü boş alanlarını yenilemek için).</summary>
    public event EventHandler? Cleaned;

    /// <summary>Karantinaya öğe eklendi.</summary>
    public event EventHandler? QuarantineChanged;

    public void Load(IReadOnlyList<JunkMeasurement> measurements)
    {
        foreach (var c in Categories) c.SelectionChanged -= OnSelectionChanged;
        Categories.Clear();

        // Gruplar katalogdaki sırada, grup içinde büyükten küçüğe.
        var groupOrder = JunkCatalog.All.Select(c => c.Group).Distinct().ToList();
        foreach (var m in measurements
                     .OrderBy(m => groupOrder.IndexOf(m.Category.Group))
                     .ThenByDescending(m => m.TotalBytes))
        {
            var vm = new JunkCategoryViewModel(m, IsAdmin);
            vm.SelectionChanged += OnSelectionChanged;
            Categories.Add(vm);
        }

        TotalBytes = Categories.Where(c => !c.NeedsAdmin).Sum(c => c.Size);
        HasData = true;
        UpdateSelection();
    }

    private void OnSelectionChanged(object? sender, EventArgs e) => UpdateSelection();

    private void UpdateSelection()
    {
        var selected = Categories.Where(c => c.IsSelected).ToList();
        SelectedBytes = selected.Sum(c => c.Size);
        SelectedCount = selected.Count;
        CleanCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void SelectSafe()
    {
        foreach (var c in Categories) c.IsSelected = c.CanSelect && c.Risk == RiskLevel.Safe;
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var c in Categories) c.IsSelected = c.CanSelect;
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var c in Categories) c.IsSelected = false;
    }

    private bool CanRefresh() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    public async Task RefreshAsync()
    {
        IsBusy = true;
        BusyText = Loc.T("Çöp dosyalar hesaplanıyor…");
        try
        {
            var results = await Task.Run(_measure);
            Load(results);
        }
        finally
        {
            IsBusy = false;
            BusyText = "";
        }
    }

    private bool CanClean() => !IsBusy && SelectedCount > 0;

    [RelayCommand(CanExecute = nameof(CanClean))]
    private async Task CleanAsync()
    {
        var selected = Categories.Where(c => c.IsSelected).ToList();
        if (selected.Count == 0) return;

        var mode = SelectedMode;
        var names = Describe(selected);
        var modeText = mode switch
        {
            DeleteMode.Quarantine => Loc.F("Dosyalar karantinaya alınacak: {0} gün boyunca 'Karantina' sekmesinden geri yüklenebilir, sonra otomatik silinir. Yer, karantina boşaltılınca açılır.", TrashPanda.Core.Quarantine.QuarantineStore.RetentionDays),
            DeleteMode.RecycleBin => Loc.T("Dosyalar Geri Dönüşüm Kutusu'na gönderilecek. Not: Çöp Kutusu boşaltılana kadar disk alanı tam olarak açılmaz."),
            _ => Loc.T("Dosyalar KALICI olarak silinecek. Bu işlem geri alınamaz."),
        };

        // Kutu her yöntemde boşaltılır: "geri yüklenebilir" sözü onun için geçerli değildir.
        var emptiesBin = selected.Any(c => c.Category.Kind == JunkKind.RecycleBin);
        if (emptiesBin && mode != DeleteMode.Permanent)
            modeText += "\n\n⚠ " + Loc.T("Geri Dönüşüm Kutusu ise kalıcı olarak boşaltılır; içindekiler geri getirilemez.");

        var ok = await _dialogs.ConfirmAsync(
            Loc.T("Temizliği onayla"),
            Loc.F("Toplam {0} temizlenecek:\n\n{1}\n\n{2}", SizeFormatter.Format(SelectedBytes), names, modeText),
            MainViewModel.ModeButtonText(mode),
            danger: emptiesBin || mode == DeleteMode.Permanent || selected.Any(c => c.Category.Warning is not null));
        if (!ok || IsBusy) return;

        IsBusy = true;
        CleanVersion++;
        using var operation = RunningOperations.Begin(Loc.T("Çöp dosyalar temizleniyor."));
        try
        {
            // Geri Dönüşüm Kutusu en başta boşaltılır; yoksa az önce kutuya gönderilenler de silinirdi.
            var ordered = selected
                .OrderBy(c => c.Category.Kind == JunkKind.RecycleBin ? 0 : 1)
                .Select(c => c.Measurement)
                .ToList();

            var progress = new Progress<string>(name => BusyText = Loc.F("Temizleniyor: {0}", name));
            var result = await Task.Run(() => Cleaner.Clean(ordered, mode, progress, CancellationToken.None));

            var msg = mode == DeleteMode.Quarantine
                ? Loc.F("{0} karantinaya alındı ({1} öğe).", SizeFormatter.Format(result.FreedBytes), SizeFormatter.Count(result.DeletedItems))
                : Loc.F("{0} temizlendi ({1} öğe).", SizeFormatter.Format(result.FreedBytes), SizeFormatter.Count(result.DeletedItems));
            if (result.FailedItems > 0)
                msg += Loc.F("\n\n{0} öğe kullanımda olduğu ya da izin olmadığı için tamamen silinemedi. ", SizeFormatter.Count(result.FailedItems)) +
                       Loc.T("İlgili programları kapatıp tekrar deneyebilirsiniz.");

            if (result.SkippedItems > 0)
                msg += Loc.F("\n\n{0} öğe taramadan sonra değiştiği, tam okunamadığı ya da hariç tutulduğu için silinmedi.", SizeFormatter.Count(result.SkippedItems));

            BusyText = Loc.T("Yeniden hesaplanıyor…");
            var fresh = await Task.Run(_measure);
            Load(fresh);
            Cleaned?.Invoke(this, EventArgs.Empty);
            if (mode == DeleteMode.Quarantine) QuarantineChanged?.Invoke(this, EventArgs.Empty);

            IsBusy = false;
            operation.Dispose();
            await _dialogs.InfoAsync(Loc.T("Temizlik tamamlandı"), msg);
        }
        finally
        {
            CleanVersion++;
            IsBusy = false;
            BusyText = "";
        }
    }

    /// <summary>Karantina süresi değişince silme yöntemindeki gün sayısını yeniler.</summary>
    public void RefreshRetention() { foreach (var m in Modes) m.Refresh(); }
}
