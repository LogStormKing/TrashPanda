using TrashPanda.Core.Localization;
namespace TrashPanda.Core.Drives;

/// <summary>Bir sürücünün tarama öncesi özet bilgisi.</summary>
public sealed record DriveSummary(
    string RootPath,
    string Label,
    string Format,
    DriveType Type,
    long TotalSize,
    long FreeSpace)
{
    public long UsedSpace => TotalSize - FreeSpace;

    public double UsedRatio => TotalSize <= 0 ? 0 : (double)UsedSpace / TotalSize;

    /// <summary>"C:" gibi kısa ad.</summary>
    public string Letter => RootPath.TrimEnd('\\');

    public string TypeText => Type switch
    {
        DriveType.Fixed => Loc.T("Yerel disk"),
        DriveType.Removable => Loc.T("Çıkarılabilir disk"),
        DriveType.Network => Loc.T("Ağ sürücüsü"),
        DriveType.CDRom => "CD/DVD",
        DriveType.Ram => Loc.T("RAM disk"),
        _ => Loc.T("Diğer"),
    };

    public string DisplayName => string.IsNullOrWhiteSpace(Label) ? $"{TypeText} ({Letter})" : $"{Label} ({Letter})";
}

public static class DriveService
{
    private static readonly TimeSpan NetworkTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Bilgisayardaki kullanıma hazır tüm sürücüleri döndürür.
    /// CD/DVD sürücüleri atlanır; ağ sürücüleri isteğe bağlıdır.
    /// </summary>
    public static IReadOnlyList<DriveSummary> GetDrives(bool includeNetwork = false) => Collect(
        DriveInfo.GetDrives()
            .Where(d => d.DriveType is not (DriveType.CDRom or DriveType.NoRootDirectory or DriveType.Unknown))
            .Select(d => (d.DriveType, (Func<DriveSummary?>)(() => Read(d)))),
        includeNetwork, NetworkTimeout);

    /// <summary>
    /// Kopuk bir ağ sürücüsüne bakmak bile uzun sürer: istenmiyorsa hiç bakılmaz, isteniyorsa yanıtı sınırlı süre beklenir.
    /// </summary>
    internal static List<DriveSummary> Collect(IEnumerable<(DriveType Type, Func<DriveSummary?> Read)> drives, bool includeNetwork, TimeSpan networkTimeout)
    {
        var reads = drives.Where(d => includeNetwork || d.Type != DriveType.Network)
            .Select(d => d.Type == DriveType.Network ? Task.Run(d.Read) : Task.FromResult(d.Read())).ToArray();
        Task.WhenAll(reads).Wait(networkTimeout);
        return reads.Where(r => r.IsCompletedSuccessfully).Select(r => r.Result).OfType<DriveSummary>().ToList();
    }

    private static DriveSummary? Read(DriveInfo d)
    {
        try
        {
            return d.IsReady ? new DriveSummary(d.RootDirectory.FullName, d.VolumeLabel, d.DriveFormat, d.DriveType, d.TotalSize, d.TotalFreeSpace) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
