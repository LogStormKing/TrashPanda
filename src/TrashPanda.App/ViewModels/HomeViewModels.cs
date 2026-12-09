using TrashPanda.Core.Localization;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrashPanda.Core.Health;
using TrashPanda.Core.Util;

namespace TrashPanda.App.ViewModels;

/// <summary>Ana sayfadaki "En iyi öneriler" satırı.</summary>
public sealed class HomeAction
{
    public required string Tag { get; init; }
    public required Brush TagBrush { get; init; }
    public required string Title { get; init; }
    public required string Gain { get; init; }
    public required string ButtonText { get; init; }
    public required ICommand Command { get; init; }

    /// <summary>Etiket metni seçili dilde gelir; Türkçe anahtarların çevirisiyle karşılaştırılır.</summary>
    public static Brush BrushFor(string kind) =>
        kind == Loc.T("Taşıma") ? Make(0x4C, 0x9A, 0xFF)
        : kind == Loc.T("Sıkıştırma") ? Make(0xA7, 0x8B, 0xFA)
        : kind == Loc.T("Çöp") ? Make(0xF0, 0x9A, 0x3E)
        : kind == Loc.T("Arşivleme") ? Make(0x3F, 0xB9, 0x8C)
        : Make(0x9C, 0xA3, 0xAF);

    private static Brush Make(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(0x33, r, g, b));
        brush.Freeze();
        return brush;
    }
}

public partial class MainViewModel
{
    /// <summary>Sol menüde seçili sayfa (TabControl sırası).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageTitle))]
    public partial int PageIndex { get; set; }

    private static readonly string[] PageTitles =
    [
        Loc.T("Ana sayfa"), Loc.T("Dosya türleri"), Loc.T("Öneriler"), Loc.T("Klasör ağacı"), Loc.T("Harita"), Loc.T("Büyük dosyalar"), Loc.T("Büyük klasörler"),
        Loc.T("Programlar"), Loc.T("Çöp dosyalar"), Loc.T("Kopya dosyalar"), Loc.T("Karantina"), Loc.T("Geçmiş"), Loc.T("Disk sağlığı"), Loc.T("Silme günlüğü"), Loc.T("Ayarlar"),
    ];

    public const int JunkPage = 8, AdvicePage = 2;

    public string PageTitle => PageIndex >= 0 && PageIndex < PageTitles.Length ? TrashPanda.Core.Localization.Loc.T(PageTitles[PageIndex]) : "";

    [RelayCommand] private void GoTo(string index) { if (int.TryParse(index, out var i)) PageIndex = i; }

    public System.Collections.ObjectModel.ObservableCollection<HomeAction> HomeActions { get; } = [];

    [ObservableProperty] public partial string HomeJunk { get; set; } = "—";
    [ObservableProperty] public partial string HomeJunkSub { get; set; } = Loc.T("tarama sonrası");
    [ObservableProperty] public partial string HomeAdvice { get; set; } = "—";
    [ObservableProperty] public partial string HomeAdviceSub { get; set; } = Loc.T("tarama sonrası");
    [ObservableProperty] public partial string HomeHealth { get; set; } = "—";
    [ObservableProperty] public partial string HomeHealthSub { get; set; } = Loc.T("okunuyor…");
    [ObservableProperty] public partial HealthLevel HomeHealthLevel { get; set; } = HealthLevel.Unknown;
    [ObservableProperty] public partial string HomeChange { get; set; } = "—";
    [ObservableProperty] public partial string HomeChangeSub { get; set; } = Loc.T("geçmiş kaydı yok");
    [ObservableProperty] public partial string HomeSubtitle { get; set; } = Loc.T("Henüz tarama yapılmadı.");

    public string Greeting => DateTime.Now.Hour switch
    {
        < 6 => Loc.T("İyi geceler"),
        < 12 => Loc.T("Günaydın"),
        < 18 => Loc.T("İyi günler"),
        _ => Loc.T("İyi akşamlar"),
    };

    private void HookHome()
    {
        Health.Disks.CollectionChanged += (_, _) => RefreshHome();
        History.Snapshots.CollectionChanged += (_, _) => RefreshHome();
        Junk.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(JunkViewModel.TotalBytes)) RefreshHome(); };
        Advice.Items.CollectionChanged += (_, _) => RefreshHome();
    }

    public void RefreshHome()
    {
        // Çöp
        if (Junk.HasData)
        {
            HomeJunk = SizeFormatter.Format(Junk.TotalBytes);
            HomeJunkSub = Loc.F("{0} kategoride", Junk.Categories.Count(c => c.Measurement.TotalBytes > 0));
        }

        // Öneriler
        if (Advice.HasItems)
        {
            HomeAdvice = "~" + SizeFormatter.Format(Advice.TotalBytes);
            HomeAdviceSub = Loc.F("{0} öneri, silmeden", Advice.Items.Count);
        }
        else if (HasResults)
        {
            HomeAdvice = "0 B";
            HomeAdviceSub = Loc.T("öneri yok");
        }

        // Disk sağlığı
        if (Health.Disks.Count > 0)
        {
            var worst = Health.Disks.Select(d => d.Overall).OrderByDescending(l => l switch
            {
                HealthLevel.Bad => 3, HealthLevel.Warning => 2, HealthLevel.Good => 1, _ => 0,
            }).First();
            HomeHealthLevel = worst;
            HomeHealth = worst switch
            {
                HealthLevel.Good => Loc.T("İyi"), HealthLevel.Warning => Loc.T("Dikkat"), HealthLevel.Bad => Loc.T("Kötü"), _ => Loc.T("Bilinmiyor"),
            };
            var maxWear = Health.Disks.Max(d => d.Wear);
            HomeHealthSub = Loc.F("{0} disk", Health.Disks.Count) + (maxWear is { } w ? Loc.F(" · en çok %{0} yıpranma", w) : "");
        }

        // Geçmiş: son tarama ve 7 günlük değişim
        var snaps = History.Snapshots;
        if (snaps.Count > 0)
        {
            var last = snaps[0].Snapshot;
            var method = last.Drives.Select(d => d.Method).FirstOrDefault(m => m.Length > 0) ?? "";
            HomeSubtitle = Loc.F("Son tarama {0}", Ago(last.TakenAt)) + (method.Length > 0 ? $" · {Loc.T(method)}" : "");
            var baseline = snaps.Skip(1).FirstOrDefault(s => s.TakenAt <= last.TakenAt.AddDays(-7)) ?? (snaps.Count > 1 ? snaps[^1] : null);
            if (baseline is not null)
            {
                long Used(Core.History.ScanSnapshot s) => s.Drives.Sum(d => d.UsedSpace);
                long delta = Used(last) - Used(baseline.Snapshot);
                HomeChange = (delta >= 0 ? "+" : "−") + SizeFormatter.Format(Math.Abs(delta));
                var days = Math.Max(1, (int)Math.Round((last.TakenAt - baseline.TakenAt).TotalDays));
                HomeChangeSub = (last.TakenAt - baseline.TakenAt).TotalHours < 24 ? Loc.T("bugün içinde") : Loc.F("son {0} günde", days);
            }
            else
            {
                HomeChange = "—";
                HomeChangeSub = Loc.T("karşılaştırma için 2 tarama gerekir");
            }
        }

        // En iyi öneriler: en büyük iki öneri + en büyük çöp kategorisi
        HomeActions.Clear();
        foreach (var s in Advice.Items.OrderByDescending(i => i.Model.EstimatedBytes).Take(Junk.HasData ? 3 : 4))
        {
            HomeActions.Add(new HomeAction
            {
                Tag = s.KindText,
                TagBrush = HomeAction.BrushFor(s.KindText),
                Title = s.Title,
                Gain = s.GainText,
                ButtonText = Loc.T("Göster"),
                Command = new RelayCommand(() => PageIndex = AdvicePage),
            });
        }
        var junkTop = Junk.Categories.Where(c => c.Measurement.TotalBytes > 0).OrderByDescending(c => c.Measurement.TotalBytes).FirstOrDefault();
        if (junkTop is not null)
        {
            HomeActions.Add(new HomeAction
            {
                Tag = Loc.T("Çöp"),
                TagBrush = HomeAction.BrushFor(Loc.T("Çöp")),
                Title = junkTop.Measurement.Category.Name,
                Gain = SizeFormatter.Format(junkTop.Measurement.TotalBytes),
                ButtonText = Loc.T("Temizle"),
                Command = new RelayCommand(() => PageIndex = JunkPage),
            });
        }
        OnPropertyChanged(nameof(HasHomeActions));
    }

    public bool HasHomeActions => HomeActions.Count > 0;

    private static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalMinutes < 2) return Loc.T("az önce");
        if (d.TotalHours < 1) return Loc.F("{0} dk önce", (int)d.TotalMinutes);
        if (t.Date == DateTime.Today) return Loc.F("bugün {0:HH:mm}", t);
        if (t.Date == DateTime.Today.AddDays(-1)) return Loc.F("dün {0:HH:mm}", t);
        return $"{t:dd.MM.yyyy HH:mm}";
    }
}
