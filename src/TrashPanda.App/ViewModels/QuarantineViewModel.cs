using TrashPanda.Core.Localization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrashPanda.App.Services;
using TrashPanda.Core.Quarantine;
using TrashPanda.Core.Util;

namespace TrashPanda.App.ViewModels;

public sealed partial class QuarantineItemViewModel(QuarantineEntry entry, QuarantineViewModel owner) : ObservableObject
{
    public QuarantineEntry Entry { get; } = entry;
    public string Name => Entry.PartlyPurged ? Loc.F("{0} (kısmen silinmiş)", Entry.Name) : Entry.Name;
    public string OriginalPath => Entry.IsOrphan ? Loc.T("Bilinmiyor (kaydı yok)") : Entry.OriginalPath;
    public long Size => Entry.Size;
    public bool IsDirectory => Entry.IsDirectory;
    public string Source => Entry.Source;
    public DateTime QuarantinedAt => Entry.QuarantinedAt;

    public string ExpiresText
    {
        get
        {
            if (!Entry.AutoDeletes) return Loc.T("Otomatik silinmez");
            var left = Entry.QuarantinedAt.AddDays(QuarantineStore.RetentionDays) - DateTime.Now;
            return left.TotalDays >= 1 ? Loc.F("{0} gün sonra silinecek", (int)left.TotalDays)
                : left.TotalHours >= 1 ? Loc.F("{0} saat sonra silinecek", (int)left.TotalHours)
                : Loc.T("Yakında silinecek");
        }
    }

    internal void RefreshExpiry() => OnPropertyChanged(nameof(ExpiresText));

    [ObservableProperty] public partial bool IsSelected { get; set; }

    [RelayCommand] private Task Restore() => owner.RestoreAsync([this]);
    [RelayCommand] private Task Purge() => owner.PurgeAsync([this]);
    [RelayCommand] private void ShowInExplorer() => Shell.ShowInExplorer(Entry.StoredPath);
}

/// <summary>"Karantina" sekmesi: silinen öğeleri listeler, geri yükler ya da kalıcı siler.</summary>
public sealed partial class QuarantineViewModel(IQuarantine? store = null, IDialogs? dialogs = null) : ObservableObject
{
    private readonly IQuarantine _store = store ?? new LocalQuarantine();
    private readonly IDialogs _dialogs = dialogs ?? WindowDialogs.Instance;

    private int _retentionAtStart = QuarantineStore.RetentionDays;
    private int _loads;

    public ObservableCollection<QuarantineItemViewModel> Items { get; } = [];

    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string StatusText { get; set; } = "";

    public long TotalBytes => Items.Sum(i => i.Size);
    public bool HasItems => Items.Count > 0;
    public string RetentionText => Loc.F("Karantinaya alınan öğeler {0} gün saklanır, sonra otomatik olarak kalıcı silinir. ", QuarantineStore.RetentionDays) +
                                   Loc.T("Disk alanı karantina boşaltılınca açılır.") + " " +
                                   Loc.T("USB ve ağ sürücülerindeki ya da kaydı bulunamayan öğeler otomatik silinmez.");

    /// <summary>Karantinadan bir şey çıktı ya da silindi (disk alanı değişti).</summary>
    public event EventHandler? Changed;

    /// <summary>Uygulama açılırken: süresi dolanları sil, listeyi yükle.</summary>
    public async Task StartupAsync()
    {
        _retentionAtStart = QuarantineStore.RetentionDays;
        await PurgeAsync(_retentionAtStart);
        await ReloadAsync();
    }

    /// <summary>Uygulama açıkken süresi dolanları siler (saatte bir).</summary>
    /// <remarks>Ayarlarda söylendiği gibi, kısaltılan süre ancak sonraki açılışta geçerli olur.</remarks>
    public async Task PurgeExpiredAsync()
    {
        if (!IsBusy && await PurgeAsync(Math.Max(_retentionAtStart, QuarantineStore.RetentionDays)) > 0) await ReloadAsync();
    }

    private async Task<long> PurgeAsync(int retentionDays)
    {
        IsBusy = true;
        try
        {
            using var operation = RunningOperations.Begin(Loc.T("Süresi dolan karantina öğeleri siliniyor."));
            var freed = await Task.Run(() => _store.PurgeExpired(retentionDays));
            if (freed > 0)
            {
                StatusText = Loc.F("Süresi dolan karantina öğeleri silindi ({0}).", SizeFormatter.Format(freed));
                Changed?.Invoke(this, EventArgs.Empty);
            }
            return freed;
        }
        catch { return 0; }
        finally { IsBusy = false; }
    }

    /// <param name="drivesChanged">Sürücü takıldı ya da çıkarıldı: karantinalar yeniden aranır.</param>
    public async Task ReloadAsync(bool drivesChanged = false)
    {
        var load = ++_loads;
        var entries = await Task.Run(() =>
        {
            if (drivesChanged) _store.RefreshDrives();
            return _store.GetAll();
        });
        if (load != _loads) return; // bu sırada daha yeni bir yenileme başladı

        var selected = Items.Where(i => i.IsSelected).Select(i => i.Entry).ToHashSet();
        Items.Clear();
        foreach (var e in entries)
            Items.Add(new QuarantineItemViewModel(e, this) { IsSelected = selected.Contains(e) });
        OnPropertyChanged(nameof(TotalBytes));
        OnPropertyChanged(nameof(HasItems));
    }

    /// <summary>Saklama süresi değişince ekrandaki yazıları yeniler.</summary>
    public void RefreshRetention()
    {
        OnPropertyChanged(nameof(RetentionText));
        foreach (var i in Items) i.RefreshExpiry();
    }

    [RelayCommand] private void SelectAll() { foreach (var i in Items) i.IsSelected = true; }
    [RelayCommand] private void SelectNone() { foreach (var i in Items) i.IsSelected = false; }

    [RelayCommand] private Task RestoreSelected() => RestoreAsync(Items.Where(i => i.IsSelected).ToList());
    [RelayCommand] private Task PurgeSelected() => PurgeAsync(Items.Where(i => i.IsSelected).ToList());
    [RelayCommand] private Task PurgeAll() => PurgeAsync(Items.ToList());

    public async Task RestoreAsync(List<QuarantineItemViewModel> items)
    {
        if (items.Count == 0 || IsBusy) return;
        IsBusy = true;
        var errors = new List<string>();
        var incomplete = new List<string>();
        using var operation = RunningOperations.Begin(Loc.T("Karantinadan geri yükleniyor."));
        try
        {
            foreach (var i in items)
            {
                var err = await Task.Run(() => _store.Restore(i.Entry));
                if (err is not null) errors.Add($"{i.Name}: {err}");
                else if (i.Entry.PartlyPurged) incomplete.Add(i.OriginalPath);
            }
        }
        finally
        {
            IsBusy = false;
            await ReloadAsync();
        }

        operation.Dispose();
        int ok = items.Count - errors.Count;
        StatusText = Loc.F("{0} öğe eski yerine geri yüklendi.", ok) + (errors.Count > 0 ? Loc.F(" {0} öğe geri yüklenemedi.", errors.Count) : "");
        if (errors.Count > 0)
            await _dialogs.InfoAsync(Loc.T("Bazı öğeler geri yüklenemedi"), string.Join("\n", errors.Take(10)));
        if (incomplete.Count > 0)
            await _dialogs.InfoAsync(Loc.T("Eksik geri yüklendi"),
                Loc.T("Kalıcı silme yarıda kaldığı için bu öğelerin içindeki bazı dosyalar artık yok:\n\n") + string.Join("\n", incomplete.Take(10)));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task PurgeAsync(List<QuarantineItemViewModel> items)
    {
        if (items.Count == 0 || IsBusy) return;
        long bytes = items.Sum(i => i.Size);
        var what = items.Count == 1 ? $"\"{items[0].Name}\"" : Loc.F("{0} öğe", items.Count);
        if (!await _dialogs.ConfirmAsync(Loc.T("Kalıcı olarak sil"),
                Loc.F("{0} ({1}) karantinadan KALICI olarak silinecek. Bu işlem geri alınamaz.", what, SizeFormatter.Format(bytes)),
                Loc.T("Kalıcı olarak sil"), danger: true))
            return;

        IsBusy = true;
        int failed = 0;
        long freed = 0;
        using var operation = RunningOperations.Begin(Loc.T("Karantina öğeleri kalıcı olarak siliniyor."));
        try
        {
            (freed, failed) = await Task.Run(() => _store.Purge(items.Select(i => i.Entry).ToList()));
        }
        finally
        {
            IsBusy = false;
            await ReloadAsync();
        }

        StatusText = Loc.F("{0} boşaltıldı.", SizeFormatter.Format(freed)) + (failed > 0 ? Loc.F(" {0} öğe silinemedi (kullanımda olabilir).", failed) : "");
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
