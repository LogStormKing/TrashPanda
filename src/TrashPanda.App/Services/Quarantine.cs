using TrashPanda.Core.Quarantine;

namespace TrashPanda.App.Services;

/// <summary>Karantina sekmesinin kullandığı işlemler.</summary>
public interface IQuarantine
{
    IReadOnlyList<QuarantineEntry> GetAll();
    /// <summary>Sonradan takılan ya da çıkarılan sürücüler için karantinaları yeniden arar.</summary>
    void RefreshDrives();
    long PurgeExpired(int retentionDays);
    string? Restore(QuarantineEntry entry);
    (long Freed, int Failed) Purge(IReadOnlyList<QuarantineEntry> entries);
}

/// <summary>Bu bilgisayardaki gerçek karantina.</summary>
public sealed class LocalQuarantine : IQuarantine
{
    public IReadOnlyList<QuarantineEntry> GetAll() => QuarantineStore.GetAll();
    public void RefreshDrives() => QuarantineStore.RefreshDrives();
    public long PurgeExpired(int retentionDays) => QuarantineStore.PurgeExpired(retentionDays);
    public string? Restore(QuarantineEntry entry) => QuarantineStore.Restore(entry);
    public (long Freed, int Failed) Purge(IReadOnlyList<QuarantineEntry> entries) => QuarantineStore.Purge(entries);
}
