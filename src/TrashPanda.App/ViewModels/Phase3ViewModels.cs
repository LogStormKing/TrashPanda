using TrashPanda.Core.Localization;
using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrashPanda.App.Services;
using TrashPanda.Core.Advice;
using TrashPanda.Core.Health;
using TrashPanda.Core.History;
using TrashPanda.Core.Scanning;
using TrashPanda.Core.Schedule;
using TrashPanda.Core.Util;

namespace TrashPanda.App.ViewModels;

// ================================================================== Öneriler

public sealed partial class SuggestionViewModel(Suggestion s, AdviceViewModel owner) : ObservableObject
{
    public Suggestion Model { get; } = s;
    public string Title => Model.Title;
    public string Description => Model.Description;
    public string KindText => Model.KindText;
    public string ActionText => Model.ActionText;
    public string? Command => Model.Command;
    public bool HasCommand => Model.Command is not null;
    public bool HasAction => Model.Action != SuggestionAction.OpenPath || !string.IsNullOrEmpty(Model.Path);
    public string GainText => (Model.EstimateIsRough ? "~" : "") + SizeFormatter.Format(Model.EstimatedBytes);
    public string AdminText => Model.NeedsAdmin ? Loc.T("Yönetici yetkisi gerekir") : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAction))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty] public partial string Status { get; set; } = "";

    [RelayCommand] private Task Act() => owner.ActAsync(this);
    /// <summary>Ayrı komut: ActCommand, başlattığı sıkıştırma bitene kadar kendini devre dışı bırakır.</summary>
    [RelayCommand] private void Stop() => owner.Stop();
    public bool ShowAction => HasAction && !IsRunning;

    [RelayCommand]
    private void CopyCommand()
    {
        if (Model.Command is null) return;
        Clipboard.SetText(Model.Command);
        Status = Loc.T("Komut panoya kopyalandı.");
    }
}

/// <param name="compress">Klasörü sıkıştırır; verilmezse Windows'un compact aracı.</param>
public sealed partial class AdviceViewModel(IDialogs? dialogs = null,
    Func<string, IProgress<string>, CancellationToken, Task<Compressor.Result>>? compress = null) : ObservableObject
{
    private readonly IDialogs _dialogs = dialogs ?? WindowDialogs.Instance;
    private readonly Func<string, IProgress<string>, CancellationToken, Task<Compressor.Result>> _compress = compress ?? Compressor.CompressAsync;
    private CancellationTokenSource? _cts;

    public ObservableCollection<SuggestionViewModel> Items { get; } = [];
    public bool HasItems => Items.Count > 0;
    public long TotalBytes => Items.Sum(i => i.Model.EstimatedBytes);

    [ObservableProperty] public partial string EmptyText { get; set; } = Loc.T("Öneriler tarama sonrasında hazırlanır.");

    /// <summary>Sıkıştırma bitince sürücü alanını yenilemek için.</summary>
    public event EventHandler? SpaceChanged;

    public void Stop() => _cts?.Cancel();

    public async Task LoadAsync(IReadOnlyList<ScanResult> results)
    {
        var suggestions = await Task.Run(() => Advisor.Analyze(results));
        Items.Clear();
        foreach (var s in suggestions)
            Items.Add(new SuggestionViewModel(s, this));
        EmptyText = Items.Count == 0 ? Loc.T("Şu an önerilecek bir şey yok; diskleriniz iyi görünüyor.") : "";
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(TotalBytes));
    }

    public async Task ActAsync(SuggestionViewModel item)
    {
        var s = item.Model;
        switch (s.Action)
        {
            case SuggestionAction.OpenPath:
                if (s.Path is not null) Shell.ShowInExplorer(s.Path);
                break;

            case SuggestionAction.OpenTarget:
                if (s.Target is not null) Shell.Open(s.Target);
                break;

            case SuggestionAction.Compress:
                if (Items.Any(i => i.IsRunning))
                {
                    await _dialogs.InfoAsync(Loc.T("Bir sıkıştırma sürüyor"), Loc.T("Aynı anda tek klasör sıkıştırılabilir."));
                    return;
                }
                if (!await _dialogs.ConfirmAsync(Loc.T("Klasörü sıkıştır"),
                        Loc.F("{0}\n\nKlasördeki dosyalar Windows'un şeffaf sıkıştırmasıyla küçültülecek. Dosyalar aynen kullanılabilir, ", s.Path) +
                        Loc.T("silinen ya da değişen bir şey olmaz. Büyük klasörlerde birkaç dakika sürebilir; bu sırada oyunu/programı açmayın.\n\n") +
                        Loc.F("Geri almak için: compact /u /s:\"{0}\" /exe", s.Path),
                        Loc.T("Sıkıştır"), danger: false))
                    return;

                item.IsRunning = true;
                item.Status = Loc.T("Sıkıştırılıyor…");
                using (_cts = new CancellationTokenSource())
                using (RunningOperations.Begin(Loc.F("{0} sıkıştırılıyor.", s.Path)))
                {
                    try
                    {
                        // Bitince yazılan sonucun üstüne geç kalan bir ilerleme satırı gelmesin.
                        var progress = new Progress<string>(line => { if (item.IsRunning) item.Status = line.Length > 120 ? line[..120] + "…" : line; });
                        var r = await _compress(s.Path!, progress, _cts.Token);
                        item.IsRunning = false;
                        item.Status = Loc.F("{0} Açılan alan: {1}", r.Message, SizeFormatter.Format(r.FreedBytes));
                    }
                    catch (Exception ex)
                    {
                        item.Status = Loc.T("Sıkıştırılamadı: ") + ex.Message;
                    }
                    finally
                    {
                        item.IsRunning = false;
                        _cts = null;
                    }
                }
                SpaceChanged?.Invoke(this, EventArgs.Empty);
                break;
        }
    }
}

// ================================================================== Disk sağlığı

public sealed partial class HealthViewModel : ObservableObject
{
    public ObservableCollection<PhysicalDiskHealth> Disks { get; } = [];

    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string StatusText { get; set; } = "";

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var list = await Task.Run(DiskHealth.Read);
            Disks.Clear();
            foreach (var d in list) Disks.Add(d);
            StatusText = list.Count == 0 ? Loc.T("Disk bilgisi okunamadı.") : "";
        }
        catch (Exception ex)
        {
            StatusText = Loc.T("Disk bilgisi okunamadı: ") + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}

// ================================================================== Geçmiş ve zamanlama

public sealed class SnapshotRow(ScanSnapshot s)
{
    public ScanSnapshot Snapshot { get; } = s;
    public DateTime TakenAt => Snapshot.TakenAt;
    public string Trigger => Snapshot.Trigger;
    public string Text => $"{Snapshot.TakenAt:dd.MM.yyyy HH:mm} · {Loc.T(Snapshot.Trigger)}";
    public string Details => string.Join(" · ", Snapshot.Drives.Select(d => $"{d.Name.Split(' ')[^1]} {SizeFormatter.Format(d.UsedSpace)}")) +
                             Loc.F(" · çöp {0}", SizeFormatter.Format(Snapshot.JunkBytes));
    public override string ToString() => Text;
}

public sealed class ChangeRow
{
    public required string Path { get; init; }
    public long Delta { get; init; }
    public string DeltaText => (Delta >= 0 ? "+" : "−") + SizeFormatter.Format(Math.Abs(Delta));
    public string Note { get; init; } = "";
}

public sealed class DriveComparisonRow
{
    public required string Name { get; init; }
    public required string Summary { get; init; }
    public bool Grew { get; init; }
    public List<ChangeRow> Grown { get; init; } = [];
    public List<ChangeRow> Shrunk { get; init; } = [];
    public string TypesText { get; init; } = "";
    public bool HasTypes => TypesText.Length > 0;
    public bool HasGrown => Grown.Count > 0;
    public bool HasShrunk => Shrunk.Count > 0;
}

public sealed partial class HistoryViewModel : ObservableObject
{
    public HistoryViewModel()
    {
        var s = ScheduledScan.Load();
        ScheduleEnabled = s.Enabled;
        Frequency = s.Frequency;
        DayOfWeek = s.DayOfWeek;
        Hour = s.Hour;
        NotifyFreePercent = s.NotifyFreePercent;
        NotifyJunkGb = s.NotifyJunkGb;
        UpdateLastRun(s);
    }

    public ObservableCollection<SnapshotRow> Snapshots { get; } = [];
    public ObservableCollection<DriveComparisonRow> Comparison { get; } = [];

    /// <summary>Grafik için: sürücü adı → (tarih, dolu bayt, toplam bayt) noktaları, eskiden yeniye.</summary>
    [ObservableProperty] public partial IReadOnlyList<Controls.UsageSeries> Series { get; set; } = [];

    [ObservableProperty] public partial SnapshotRow? OlderSnapshot { get; set; }
    [ObservableProperty] public partial SnapshotRow? NewerSnapshot { get; set; }
    [ObservableProperty] public partial string CompareText { get; set; } = "";

    public bool HasSnapshots => Snapshots.Count > 0;
    public bool CanCompare => Snapshots.Count >= 2;
    public IReadOnlyList<string> Hours { get; } = Enumerable.Range(0, 24).Select(h => $"{h:00}:00").ToList();

    partial void OnOlderSnapshotChanged(SnapshotRow? value) => Recompare();
    partial void OnNewerSnapshotChanged(SnapshotRow? value) => Recompare();

    public async Task ReloadAsync()
    {
        var all = await Task.Run(ScanHistory.LoadAll);
        Snapshots.Clear();
        foreach (var s in all) Snapshots.Add(new SnapshotRow(s));
        OnPropertyChanged(nameof(HasSnapshots));
        OnPropertyChanged(nameof(CanCompare));

        Series = all.SelectMany(s => s.Drives.Select(d => (s.TakenAt, d)))
            .GroupBy(x => x.d.Root, StringComparer.OrdinalIgnoreCase)
            .Select(g => new Controls.UsageSeries(
                g.Last().d.Name,
                g.OrderBy(x => x.TakenAt).Select(x => new Controls.UsagePoint(x.TakenAt, x.d.UsedSpace, x.d.TotalSize)).ToList()))
            .ToList();

        NewerSnapshot = Snapshots.ElementAtOrDefault(0);
        OlderSnapshot = Snapshots.ElementAtOrDefault(1);
        Recompare();
    }

    private void Recompare()
    {
        Comparison.Clear();
        if (OlderSnapshot is null || NewerSnapshot is null || ReferenceEquals(OlderSnapshot, NewerSnapshot))
        {
            CompareText = Snapshots.Count < 2
                ? Loc.T("Karşılaştırma için en az iki tarama gerekir. Her tarama otomatik olarak kaydedilir.")
                : Loc.T("Karşılaştırmak için iki farklı tarama seçin.");
            return;
        }

        var (older, newer) = OlderSnapshot.TakenAt <= NewerSnapshot.TakenAt
            ? (OlderSnapshot.Snapshot, NewerSnapshot.Snapshot)
            : (NewerSnapshot.Snapshot, OlderSnapshot.Snapshot);
        var days = (newer.TakenAt - older.TakenAt).TotalDays;
        CompareText = $"{older.TakenAt:dd.MM.yyyy HH:mm} → {newer.TakenAt:dd.MM.yyyy HH:mm} ({(days >= 1 ? Loc.F("{0:0} gün", days) : Loc.F("{0:0} saat", (newer.TakenAt - older.TakenAt).TotalHours))})";

        foreach (var c in ScanHistory.Compare(older, newer, top: 15))
        {
            string ChangeNote(FolderChange f) => f.IsNew ? Loc.T("yeni") : f.IsGone ? Loc.T("silinmiş") : $"{SizeFormatter.Format(f.OldSize)} → {SizeFormatter.Format(f.NewSize)}";
            Comparison.Add(new DriveComparisonRow
            {
                Name = c.Name,
                Grew = c.UsedDelta > 0,
                Summary = (c.UsedDelta == 0 ? Loc.T("Değişiklik yok")
                    : $"{(c.UsedDelta > 0 ? "+" : "−")}{SizeFormatter.Format(Math.Abs(c.UsedDelta))} ({SizeFormatter.Format(c.OldUsed)} → {SizeFormatter.Format(c.NewUsed)})")
                    + (c.MethodsDiffer ? Loc.T(" · Taramalar farklı yöntemle yapılmış; klasör farkları yanıltıcı olabilir.") : ""),
                Grown = c.Grown.Select(f => new ChangeRow { Path = f.Path, Delta = f.Delta, Note = ChangeNote(f) }).ToList(),
                Shrunk = c.Shrunk.Select(f => new ChangeRow { Path = f.Path, Delta = f.Delta, Note = ChangeNote(f) }).ToList(),
                TypesText = string.Join(" · ", c.TypeChanges.Take(6).Select(t =>
                    $"{Loc.T(t.Type)} {(t.Delta >= 0 ? "+" : "−")}{SizeFormatter.Format(Math.Abs(t.Delta))}")),
            });
        }
    }

    [RelayCommand]
    private async Task DeleteSnapshot(SnapshotRow? row)
    {
        if (row is null) return;
        try { ScanHistory.Delete(row.Snapshot); } catch { }
        await ReloadAsync();
    }

    // ------------------------------------------------------------------ Zamanlama

    [ObservableProperty] public partial bool ScheduleEnabled { get; set; }
    [ObservableProperty] public partial int Frequency { get; set; }
    [ObservableProperty] public partial int DayOfWeek { get; set; }
    [ObservableProperty] public partial int Hour { get; set; }
    [ObservableProperty] public partial double NotifyFreePercent { get; set; }
    [ObservableProperty] public partial double NotifyJunkGb { get; set; }
    [ObservableProperty] public partial string ScheduleStatus { get; set; } = "";
    [ObservableProperty] public partial string LastRunText { get; set; } = "";

    public bool IsWeekly => Frequency == 1;
    partial void OnFrequencyChanged(int value) => OnPropertyChanged(nameof(IsWeekly));

    private void UpdateLastRun(ScheduleSettings s) =>
        LastRunText = s.LastRun is { } t ? Loc.F("Son zamanlanmış tarama: {0:dd.MM.yyyy HH:mm} — {1}", t, s.LastResult) : Loc.T("Henüz zamanlanmış tarama yapılmadı.");

    [RelayCommand]
    private async Task SaveSchedule()
    {
        var s = ScheduledScan.Load();
        s.Enabled = ScheduleEnabled;
        s.Frequency = Frequency;
        s.DayOfWeek = DayOfWeek;
        s.Hour = Hour;
        s.NotifyFreePercent = (int)Math.Clamp(NotifyFreePercent, 1, 50);
        s.NotifyJunkGb = (int)Math.Clamp(NotifyJunkGb, 1, 500);

        ScheduleStatus = Loc.T("Kaydediliyor…");
        string? err;
        try { err = await Task.Run(() => ScheduledScan.Apply(s, Environment.ProcessPath ?? "")); }
        catch (Exception ex) { err = ex.Message; }
        ScheduleStatus = err is not null
            ? Loc.T("Kaydedilemedi; Görev Zamanlayıcı hatası: ") + err
            : s.Enabled
                ? Loc.F("Kaydedildi. TrashPanda {0} saat {1:00}:00'da arka planda tarayacak; bilgisayar o saatte kapalıysa sonraki açılışta.", FrequencyText(), Hour)
                : Loc.T("Zamanlanmış tarama kapatıldı.");
    }

    private string FrequencyText()
    {
        string[] days = [Loc.T("Pazartesi"), Loc.T("Salı"), Loc.T("Çarşamba"), Loc.T("Perşembe"), Loc.T("Cuma"), Loc.T("Cumartesi"), Loc.T("Pazar")];
        return Frequency switch { 0 => Loc.T("her gün"), 2 => Loc.T("her ayın 1'inde"), _ => Loc.F("her {0}", days[Math.Clamp(DayOfWeek, 0, 6)].ToLower(Loc.IsEnglish ? System.Globalization.CultureInfo.InvariantCulture : System.Globalization.CultureInfo.GetCultureInfo("tr-TR"))) };
    }

    [RelayCommand]
    private async Task RunNow()
    {
        ScheduleStatus = Loc.T("Arka plan taraması çalışıyor…");
        try
        {
            var s = ScheduledScan.Load();
            var r = await Task.Run(() => ScheduledScan.Run(s, CancellationToken.None));
            ScheduleStatus = r.Alerts.Count > 0 ? Loc.T("Bildirilecek durumlar: ") + string.Join(" ", r.Alerts) : Loc.T("Tamamlandı, bildirilecek bir durum yok. ") + r.Summary;
            UpdateLastRun(ScheduledScan.Load());
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            ScheduleStatus = Loc.T("Tarama başarısız: ") + ex.Message;
        }
    }
}
