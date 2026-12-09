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
    /// <summary>
    /// Bilgisayardaki kullanıma hazır tüm sürücüleri döndürür.
    /// CD/DVD sürücüleri atlanır; ağ sürücüleri isteğe bağlıdır.
    /// </summary>
    public static IReadOnlyList<DriveSummary> GetDrives(bool includeNetwork = false)
    {
        var list = new List<DriveSummary>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                if (d.DriveType is DriveType.CDRom or DriveType.NoRootDirectory or DriveType.Unknown) continue;
                if (d.DriveType == DriveType.Network && !includeNetwork) continue;

                list.Add(new DriveSummary(
                    d.RootDirectory.FullName,
                    d.VolumeLabel,
                    d.DriveFormat,
                    d.DriveType,
                    d.TotalSize,
                    d.TotalFreeSpace));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return list;
    }
}
