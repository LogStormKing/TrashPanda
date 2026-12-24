using CommunityToolkit.Mvvm.ComponentModel;
using TrashPanda.Core.Junk;
using TrashPanda.Core.Localization;
using TrashPanda.Core.Quarantine;

namespace TrashPanda.App.ViewModels;

/// <summary>"Silme yöntemi" listesindeki bir seçenek.</summary>
public sealed class DeleteModeOption(DeleteMode mode, Func<string> text) : ObservableObject
{
    public DeleteMode Mode { get; } = mode;
    public string Text => text();

    /// <summary>Ayarlardaki karantina süresi değişince yazıyı yeniler. Seçim değişmesin diye liste yeniden kurulmaz.</summary>
    public void Refresh() => OnPropertyChanged(nameof(Text));

    public static IReadOnlyList<DeleteModeOption> CreateAll() =>
    [
        new(DeleteMode.Quarantine, () => Loc.F("Karantinaya al ({0} gün geri alınabilir)", QuarantineStore.RetentionDays)),
        new(DeleteMode.RecycleBin, () => Loc.T("Çöp Kutusu'na gönder")),
        new(DeleteMode.Permanent, () => Loc.T("Kalıcı sil (yer hemen açılır)")),
    ];
}
