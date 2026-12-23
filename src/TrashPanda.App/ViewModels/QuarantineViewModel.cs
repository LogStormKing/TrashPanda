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
    public string Name => Entry.Name;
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

    [ObservableProperty] public partial bool IsSelected { get; set; }

    [RelayCommand] private Task Restore() => owner.RestoreAsync([this]);
    [RelayCommand] private Task Purge() => owner.PurgeAsync([this]);
    [RelayCommand] private void ShowInExplorer() => Shell.ShowInExplorer(Entry.StoredPath);
}

/// <summary>"Karantina" sekmesi: silinen öğeleri listeler, geri yükler ya da kalıcı siler.</summary>
public sealed partial class QuarantineViewModel : ObservableObject
{
    public ObservableCollection<QuarantineItemViewModel> Items { get; } = [];

    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string StatusText { get; set; } = "";

    public long TotalBytes => Items.Sum(i => i.Size);
    public bool HasItems => Items.Count > 0;
    public string RetentionText => Loc.F("Karantinaya alınan öğeler {0} gün saklanır, sonra otomatik olarak kalıcı silinir. ", QuarantineStore.RetentionDays) +
                                   Loc.T("Disk alanı karantina boşaltılınca açılır.") + " " +
                                   Loc.T("USB disklerdeki ve kaydı bulunamayan öğeler otomatik silinmez.");

    /// <summary>Karantinadan bir şey çıktı ya da silindi (disk alanı değişti).</summary>
    public event EventHandler? Changed;

    /// <summary>Uygulama açılırken: süresi dolanları sil, listeyi yükle.</summary>
    public async Task StartupAsync()
    {
        IsBusy = true;
        try
        {
            var freed = await Task.Run(QuarantineStore.PurgeExpired);
            if (freed > 0)
            {
                StatusText = Loc.F("Süresi dolan karantina öğeleri silindi ({0}).", SizeFormatter.Format(freed));
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        catch { }
        finally
        {
            IsBusy = false;
            Reload();
        }
    }

    public void Reload()
    {
        Items.Clear();
        foreach (var e in QuarantineStore.GetAll())
            Items.Add(new QuarantineItemViewModel(e, this));
        OnPropertyChanged(nameof(TotalBytes));
        OnPropertyChanged(nameof(HasItems));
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
        try
        {
            foreach (var i in items)
            {
                var err = await Task.Run(() => QuarantineStore.Restore(i.Entry));
                if (err is not null) errors.Add($"{i.Name}: {err}");
            }
        }
        finally
        {
            IsBusy = false;
            Reload();
        }

        int ok = items.Count - errors.Count;
        StatusText = Loc.F("{0} öğe eski yerine geri yüklendi.", ok) + (errors.Count > 0 ? Loc.F(" {0} öğe geri yüklenemedi.", errors.Count) : "");
        if (errors.Count > 0)
            await Dialogs.InfoAsync(Loc.T("Bazı öğeler geri yüklenemedi"), string.Join("\n", errors.Take(10)));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task PurgeAsync(List<QuarantineItemViewModel> items)
    {
        if (items.Count == 0 || IsBusy) return;
        long bytes = items.Sum(i => i.Size);
        var what = items.Count == 1 ? $"\"{items[0].Name}\"" : Loc.F("{0} öğe", items.Count);
        if (!await Dialogs.ConfirmAsync(Loc.T("Kalıcı olarak sil"),
                Loc.F("{0} ({1}) karantinadan KALICI olarak silinecek. Bu işlem geri alınamaz.", what, SizeFormatter.Format(bytes)),
                Loc.T("Kalıcı olarak sil"), danger: true))
            return;

        IsBusy = true;
        int failed = 0;
        long freed = 0;
        try
        {
            foreach (var i in items)
            {
                if (await Task.Run(() => QuarantineStore.Purge(i.Entry))) freed += i.Size;
                else failed++;
            }
        }
        finally
        {
            IsBusy = false;
            Reload();
        }

        StatusText = Loc.F("{0} boşaltıldı.", SizeFormatter.Format(freed)) + (failed > 0 ? Loc.F(" {0} öğe silinemedi (kullanımda olabilir).", failed) : "");
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
