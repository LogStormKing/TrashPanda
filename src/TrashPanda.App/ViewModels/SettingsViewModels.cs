using TrashPanda.Core.Localization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrashPanda.App.Services;
using TrashPanda.Core.Logging;
using TrashPanda.Core.Quarantine;
using TrashPanda.Core.Settings;
using TrashPanda.Core.Util;

namespace TrashPanda.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private bool _loading;

    public SettingsViewModel()
    {
        Model = AppSettings.Load();
        _loading = true;
        foreach (var p in Model.ExcludedFolders) Excluded.Add(p);
        ThemeIndex = Model.Theme switch { "Light" => 1, "System" => 2, _ => 0 };
        LanguageIndex = Model.Language == "en" ? 1 : 0;
        QuarantineDays = Model.QuarantineDays;
        IncludeRemovable = Model.IncludeRemovable;
        IncludeNetwork = Model.IncludeNetwork;
        CloseToTray = Model.CloseToTray;
        WatchFreeSpace = Model.WatchFreeSpace;
        WatchFreePercent = Model.WatchFreePercent;
        try { ExplorerMenuEnabled = ExplorerMenu.IsRegistered(); } catch { }
        _loading = false;
    }

    public AppSettings Model { get; }

    /// <summary>Herhangi bir ayar değişip kaydedilince.</summary>
    public event EventHandler? Changed;
    /// <summary>Sürücü listesini etkileyen ayar değişince.</summary>
    public event EventHandler? DrivesChanged;

    public ObservableCollection<string> Excluded { get; } = [];
    public bool HasExcluded => Excluded.Count > 0;

    public string[] Themes { get; } = [Loc.T("Koyu"), Loc.T("Açık"), Loc.T("Windows'a uy")];
    public string[] Languages { get; } = [Loc.T("Türkçe"), "English"];

    [ObservableProperty] public partial int ThemeIndex { get; set; }
    [ObservableProperty] public partial int LanguageIndex { get; set; }
    [ObservableProperty] public partial double QuarantineDays { get; set; }
    [ObservableProperty] public partial bool IncludeRemovable { get; set; }
    [ObservableProperty] public partial bool IncludeNetwork { get; set; }
    [ObservableProperty] public partial bool CloseToTray { get; set; }
    [ObservableProperty] public partial bool WatchFreeSpace { get; set; }
    [ObservableProperty] public partial double WatchFreePercent { get; set; }
    [ObservableProperty] public partial bool ExplorerMenuEnabled { get; set; }
    [ObservableProperty] public partial string Status { get; set; } = "";
    [ObservableProperty] public partial bool LanguageRestartNeeded { get; set; }

    partial void OnThemeIndexChanged(int value)
    {
        if (_loading) return;
        Model.Theme = value switch { 1 => "Light", 2 => "System", _ => "Dark" };
        AppTheme.Apply(Model.Theme);
        Save();
    }

    partial void OnLanguageIndexChanged(int value)
    {
        if (_loading) return;
        Model.Language = value == 1 ? "en" : "tr";
        LanguageRestartNeeded = Model.Language != TrashPanda.Core.Localization.Loc.Current;
        Save();
    }

    partial void OnQuarantineDaysChanged(double value) { if (!_loading) { Model.QuarantineDays = (int)Math.Round(value); Save(); _ = WarnAboutExpiringAsync(); } }

    /// <summary>Süre kısaltılınca eski öğeler sonraki açılışta silinir; önceden haber ver.</summary>
    private async Task WarnAboutExpiringAsync()
    {
        var days = Model.QuarantineDays;
        var cutoff = DateTime.Now.AddDays(-days);
        var expiring = await Task.Run(() => QuarantineStore.GetAll().Count(e => e.AutoDeletes && e.QuarantinedAt < cutoff));
        if (days != Model.QuarantineDays) return; // bu sırada yeniden değişti
        Status = expiring > 0 ? Loc.F("Bu süreye göre karantinadaki {0} öğe, uygulama bir sonraki açılışında kalıcı silinecek.", expiring) : "";
    }

    partial void OnIncludeRemovableChanged(bool value) { if (!_loading) { Model.IncludeRemovable = value; Save(); DrivesChanged?.Invoke(this, EventArgs.Empty); } }
    partial void OnIncludeNetworkChanged(bool value) { if (!_loading) { Model.IncludeNetwork = value; Save(); DrivesChanged?.Invoke(this, EventArgs.Empty); } }
    partial void OnCloseToTrayChanged(bool value) { if (!_loading) { Model.CloseToTray = value; Save(); } }
    partial void OnWatchFreeSpaceChanged(bool value) { if (!_loading) { Model.WatchFreeSpace = value; Save(); } }
    partial void OnWatchFreePercentChanged(double value) { if (!_loading) { Model.WatchFreePercent = (int)Math.Round(value); Save(); } }

    partial void OnExplorerMenuEnabledChanged(bool value)
    {
        if (_loading) return;
        try
        {
            if (value) ExplorerMenu.Register(); else ExplorerMenu.Unregister();
            Status = value ? Loc.T("Dosya Gezgini menüsü eklendi. Bir klasöre ya da sürücüye sağ tıklayıp \"TrashPanda ile analiz et\" seçebilirsiniz.")
                           : Loc.T("Dosya Gezgini menüsü kaldırıldı.");
        }
        catch (Exception ex)
        {
            Status = Loc.T("Dosya Gezgini menüsü değiştirilemedi: ") + ex.Message;
        }
    }

    [RelayCommand]
    private void AddExcluded()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Taramada atlanacak klasörü seçin"), Multiselect = true };
        if (dlg.ShowDialog() != true) return;
        foreach (var f in dlg.FolderNames)
        {
            var p = Path.TrimEndingDirectorySeparator(f);
            if (p.Length <= 3) { Status = Loc.T("Sürücünün tamamı hariç tutulamaz; sürücü kartındaki kutuyu kaldırın."); continue; }
            if (!Excluded.Contains(p, StringComparer.OrdinalIgnoreCase)) Excluded.Add(p);
        }
        SyncExcluded();
    }

    [RelayCommand]
    private void RemoveExcluded(string path)
    {
        Excluded.Remove(path);
        SyncExcluded();
    }

    private void SyncExcluded()
    {
        Model.ExcludedFolders = [.. Excluded];
        OnPropertyChanged(nameof(HasExcluded));
        Save();
    }

    private void Save()
    {
        try
        {
            Model.Save();
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Status = Loc.T("Ayarlar kaydedilemedi: ") + ex.Message;
        }
    }
}

public sealed class DeletionRow(DeletionEntry e)
{
    public DeletionEntry Entry { get; } = e;
    public string TimeText => Entry.Time.ToString("dd.MM.yyyy HH:mm");
    public string Source => Loc.T(Entry.Source);
    public string Mode => Loc.T(Entry.Mode);
    public string What => Entry.Path.Length > 0 ? Entry.Path : Loc.F("{0} öğe", SizeFormatter.Count(Entry.Items));
    public string BytesText => SizeFormatter.Format(Entry.Bytes);
    public long Bytes => Entry.Bytes;
    public string FailedText => Entry.Failed > 0 ? Loc.F("{0} silinemedi", Entry.Failed) : "";
}

public sealed partial class DeletionLogViewModel : ObservableObject, IDisposable
{
    private readonly System.Windows.Threading.Dispatcher _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
    private bool _queued;
    private int _loads;

    public DeletionLogViewModel()
    {
        DeletionLog.Changed += OnLogChanged;
        _ = ReloadAsync();
    }

    public void Dispose() => DeletionLog.Changed -= OnLogChanged;

    private void OnLogChanged(object? sender, EventArgs e) => _dispatcher.BeginInvoke(async () =>
    {
        // Yüzlerce dosya art arda silinirken günlük her seferinde yeniden okunmasın.
        if (_queued) return;
        _queued = true;
        await Task.Delay(300);
        _queued = false;
        await ReloadAsync();
    });

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRows))]
    public partial IReadOnlyList<DeletionRow> Rows { get; set; } = [];
    public bool HasRows => Rows.Count > 0;

    [ObservableProperty] public partial string TotalText { get; set; } = "";
    [ObservableProperty] public partial string MonthText { get; set; } = "";

    private async Task ReloadAsync()
    {
        var load = ++_loads;
        var all = await Task.Run(DeletionLog.ReadAll);
        if (load != _loads) return;
        Rows = all.Take(2000).Select(e => new DeletionRow(e)).ToList();
        TotalText = SizeFormatter.Format(DeletionLog.FreedBytes(all));
        var since = DateTime.Now.AddDays(-30);
        MonthText = SizeFormatter.Format(DeletionLog.FreedBytes(all.Where(e => e.Time >= since)));
    }

    [RelayCommand]
    private async Task Clear()
    {
        if (!await Dialogs.ConfirmAsync(Loc.T("Günlüğü temizle"), Loc.T("Silme günlüğündeki tüm kayıtlar silinecek. Silinen dosyalar bundan etkilenmez."), Loc.T("Temizle")))
            return;
        DeletionLog.Clear();
    }
}
