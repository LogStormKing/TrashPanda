namespace TrashPanda.Core.Junk;

public enum RiskLevel
{
    /// <summary>Silmek güvenli; gerekirse program yeniden oluşturur.</summary>
    Safe,
    /// <summary>Silinebilir ama bir yan etkisi var (geri alınamaz, yeniden indirme vb.).</summary>
    Caution,
}

public enum JunkKind
{
    /// <summary>Belirtilen klasörlerin içeriği / eşleşen dosyalar.</summary>
    Paths,
    /// <summary>Tüm sürücülerdeki Geri Dönüşüm Kutusu.</summary>
    RecycleBin,
}

/// <summary>
/// Bir çöp kategorisinin hedef yolu.
/// Yol, ortam değişkenleri (%LOCALAPPDATA%), tek seviyeli joker (*) ve
/// {STEAM} / {DOWNLOADS} gibi özel işaretler içerebilir.
/// </summary>
public sealed record JunkTarget(string PathPattern)
{
    /// <summary>Doluysa yalnızca bu desenlere uyan dosyalar alınır (ör. "*.log").</summary>
    public string[]? FilePatterns { get; init; }

    /// <summary>Desen kullanıldığında alt klasörlere de bakılsın mı?</summary>
    public bool Recursive { get; init; } = true;

    /// <summary>Bu kadar günden yeni öğeler korunur.</summary>
    public int MinAgeDays { get; init; }

    /// <summary>true ise klasörün içi değil, klasörün/dosyanın kendisi silinir.</summary>
    public bool DeleteSelf { get; init; }

    /// <summary>Yeri kullanıcının değiştirebildiği bir ayardan gelir (TEMP): önce kişisel bir klasör olmadığına bakılır.</summary>
    public bool CheckLocation { get; init; }

    /// <summary>Hedef İndirilenler klasörüdür; diğer kategoriler oraya dokunamaz.</summary>
    public bool AllowDownloads { get; init; }
}

public sealed class JunkCategory
{
    public required string Id { get; init; }
    public required string Group { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public RiskLevel Risk { get; init; } = RiskLevel.Safe;
    public bool RequiresAdmin { get; init; }
    public JunkKind Kind { get; init; } = JunkKind.Paths;
    public IReadOnlyList<JunkTarget> Targets { get; init; } = [];

    /// <summary>Temizlik onayında ayrıca gösterilen uyarı.</summary>
    public string? Warning { get; init; }

    /// <summary>Temizlik sürerken durdurulup sonra yeniden başlatılan Windows servisleri.</summary>
    public IReadOnlyList<string> StopServices { get; init; } = [];

    /// <summary>Kategori şu an temizlenemiyorsa nedenini döndürür (ör. yarım kalan güncelleme).</summary>
    public Func<string?>? BlockedReason { get; init; }
}

/// <summary>Silinecek tek bir öğe (dosya ya da klasör).</summary>
/// <param name="MinAgeDays">Bu kadar günden yeni içerik silinmez; silmeden hemen önce yeniden bakılır.</param>
public sealed record JunkItem(string Path, long Size, long FileCount, bool IsDirectory, int MinAgeDays);

public sealed class JunkMeasurement
{
    public required JunkCategory Category { get; init; }
    public List<JunkItem> Items { get; } = [];
    public long TotalBytes { get; set; }
    public long FileCount { get; set; }

    /// <summary>Erişim izni olmadığı için ölçülemeyen yer vardı.</summary>
    public bool HadAccessDenied { get; set; }

    /// <summary>Klasörün alışılmadık bir yerde olması gibi, kullanıcının bilmesi gereken durum.</summary>
    public string? Note { get; set; }

    /// <summary>Kategorinin riski; klasörün yeri şüpheliyse her zaman <see cref="RiskLevel.Caution"/>.</summary>
    public RiskLevel Risk { get; set; }
}

public enum DeleteMode
{
    RecycleBin,
    Permanent,
    /// <summary>Uygulamanın kendi karantinasına taşı (ayarlardaki süre boyunca geri alınabilir).</summary>
    Quarantine,
}

public sealed class CleanResult
{
    public long FreedBytes { get; set; }
    public long DeletedItems { get; set; }
    public long FailedItems { get; set; }

    /// <summary>Taramadan sonra değiştiği, tam okunamadığı ya da hariç tutulduğu için dokunulmayan öğeler.</summary>
    public long SkippedItems { get; set; }
    public List<string> FailedPaths { get; } = [];
}
