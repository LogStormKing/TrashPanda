using TrashPanda.Core.Localization;
using System.Management;
using TrashPanda.Core.Util;

namespace TrashPanda.Core.Health;

public enum HealthLevel { Good, Warning, Bad, Unknown }

/// <summary>Fiziksel bir diskin sağlık bilgisi (Windows Depolama / SMART).</summary>
public sealed class PhysicalDiskHealth
{
    public int Number { get; init; }
    public string Model { get; init; } = "";
    public string Serial { get; init; } = "";
    public long Size { get; init; }
    public string MediaType { get; init; } = "";
    public string BusType { get; init; } = "";
    public HealthLevel Health { get; init; }
    /// <summary>Rozetteki yazı. Rengi gibi genel değerlendirmeden gelir; Windows "sağlıklı" dese de disk arıza bildiriyor olabilir.</summary>
    public string HealthText => Overall switch
    {
        HealthLevel.Good => Loc.T("Sağlıklı"),
        HealthLevel.Warning => Loc.T("Uyarı"),
        HealthLevel.Bad => Loc.T("Sağlıksız"),
        _ => Loc.T("Bilinmiyor"),
    };
    public string OperationalText { get; init; } = "";
    public List<string> DriveLetters { get; init; } = [];

    /// <summary>Güvenilirlik sayaçları okunabildi mi (yönetici yetkisi gerekir).</summary>
    public bool HasCounters { get; init; }
    public int? Temperature { get; init; }
    public int? TemperatureMax { get; init; }
    /// <summary>SSD yıpranma yüzdesi (0 = yeni, 100 = ömrünü doldurmuş).</summary>
    public int? Wear { get; init; }
    public long? PowerOnHours { get; init; }
    public string? PowerOnHoursText => PowerOnHours is { } h ? Loc.F("{0:N0} saat", h) : null;
    public long? ReadErrors { get; init; }
    public long? WriteErrors { get; init; }
    public long? UncorrectedErrors { get; init; }
    /// <summary>Diske bugüne kadar yazılan toplam veri (NVMe sağlık kaydı).</summary>
    public long? BytesWritten { get; init; }
    public string? BytesWrittenText => BytesWritten is { } b ? SizeFormatter.Format(b) : null;
    public int? AvailableSpare { get; init; }
    public int? AvailableSpareThreshold { get; init; }
    public long? PowerCycles { get; init; }
    public long? UnsafeShutdowns { get; init; }
    public byte CriticalWarning { get; init; }
    /// <summary>Sayaçların kaynağı: "NVMe sağlık kaydı", "Windows sayaçları" ya da boş.</summary>
    public string CounterSource { get; init; } = "";
    public string CounterSourceText => Loc.F("Kaynak: {0}", CounterSource);

    /// <summary>Kullanıcıya gösterilecek uyarılar.</summary>
    public List<string> Notes { get; } = [];
    public HealthLevel Overall { get; set; }
}

public static class DiskHealth
{
    private const string Ns = @"root\Microsoft\Windows\Storage";

    public static List<PhysicalDiskHealth> Read()
    {
        var letters = new Dictionary<int, List<string>>();
        try
        {
            using var parts = new ManagementObjectSearcher(Ns, "SELECT DiskNumber, DriveLetter FROM MSFT_Partition");
            foreach (ManagementObject p in parts.Get())
            {
                var letter = Convert.ToChar(Convert.ToUInt16(p["DriveLetter"] ?? 0));
                if (letter == '\0') continue;
                int disk = Convert.ToInt32(p["DiskNumber"]);
                if (!letters.TryGetValue(disk, out var l)) letters[disk] = l = [];
                l.Add($"{letter}:");
            }
        }
        catch { }

        var result = new List<PhysicalDiskHealth>();
        using var disks = new ManagementObjectSearcher(Ns, "SELECT * FROM MSFT_PhysicalDisk");
        foreach (ManagementObject d in disks.Get())
        {
            int number = int.TryParse(d["DeviceId"]?.ToString(), out var n) ? n : -1;
            var health = Convert.ToUInt16(d["HealthStatus"] ?? 5) switch
            {
                0 => HealthLevel.Good,
                1 => HealthLevel.Warning,
                2 => HealthLevel.Bad,
                _ => HealthLevel.Unknown,
            };
            var opStatus = (d["OperationalStatus"] as ushort[]) ?? [];

            ManagementBaseObject? rc = null;
            try
            {
                foreach (ManagementObject c in d.GetRelated("MSFT_StorageReliabilityCounter"))
                {
                    rc = c;
                    break;
                }
            }
            catch { /* yönetici değil */ }

            var nvme = Convert.ToUInt16(d["BusType"] ?? 0) == 17 && number >= 0 ? NvmeSmart.Read(number) : null;

            int? I(string name) => rc?[name] is { } v ? Convert.ToInt32(v) : null;
            long? L(string name) => rc?[name] is { } v ? Convert.ToInt64(v) : null;

            var disk = new PhysicalDiskHealth
            {
                Number = number,
                Model = (d["FriendlyName"]?.ToString() ?? "").Trim(),
                Serial = (d["SerialNumber"]?.ToString() ?? "").Trim(),
                Size = Convert.ToInt64(d["Size"] ?? 0L),
                MediaType = Convert.ToUInt16(d["MediaType"] ?? 0) switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => Loc.T("Bilinmiyor") },
                BusType = Convert.ToUInt16(d["BusType"] ?? 0) switch
                {
                    17 => "NVMe", 11 => "SATA", 7 => "USB", 10 => "SAS", 8 => "RAID", 3 => "ATA", 15 => Loc.T("Dosya destekli sanal"),
                    14 => Loc.T("Sanal"), 12 => "SD", 13 => "MMC", _ => Loc.T("Diğer"),
                },
                Health = health,
                OperationalText = string.Join(", ", opStatus.Select(OperationalName)),
                DriveLetters = letters.GetValueOrDefault(number) ?? [],
                HasCounters = rc is not null || nvme is not null,
                CounterSource = nvme is not null ? Loc.T("NVMe sağlık kaydı") : rc is not null ? Loc.T("Windows sayaçları") : "",
                Temperature = nvme is { TemperatureC: > 0 } ? nvme.TemperatureC : NonZero(I("Temperature")),
                TemperatureMax = NonZero(I("TemperatureMax")),
                Wear = nvme is not null ? nvme.PercentageUsed : rc is null ? null : I("Wear"),
                PowerOnHours = nvme is not null ? nvme.PowerOnHours : NonZero(L("PowerOnHours")),
                ReadErrors = L("ReadErrorsTotal"),
                WriteErrors = L("WriteErrorsTotal"),
                UncorrectedErrors = nvme is not null ? nvme.MediaErrors
                    : rc is null ? null : (L("ReadErrorsUncorrected") ?? 0) + (L("WriteErrorsUncorrected") ?? 0),
                BytesWritten = nvme?.BytesWritten,
                AvailableSpare = nvme?.AvailableSpare,
                AvailableSpareThreshold = nvme?.AvailableSpareThreshold,
                PowerCycles = nvme?.PowerCycles,
                UnsafeShutdowns = nvme?.UnsafeShutdowns,
                CriticalWarning = nvme?.CriticalWarning ?? 0,
            };
            Evaluate(disk);
            result.Add(disk);
        }
        return result.OrderBy(d => d.Number).ToList();
    }

    private static int? NonZero(int? v) => v is > 0 ? v : null;
    private static long? NonZero(long? v) => v is > 0 ? v : null;

    private static string OperationalName(ushort s) => s switch
    {
        2 => Loc.T("Çalışıyor"),
        3 => Loc.T("Düşük performans"),
        5 => Loc.T("Tahmini arıza"),
        6 => Loc.T("Hata"),
        10 => Loc.T("Durdu"),
        11 => Loc.T("Bakımda"),
        13 => Loc.T("Bağlantı kayboldu"),
        0xD00D => Loc.T("Kurtarılıyor"),
        0xD010 => Loc.T("Yeniden eşitleniyor"),
        _ => Loc.F("Durum {0}", s),
    };

    internal static void Evaluate(PhysicalDiskHealth d)
    {
        var level = d.Health;

        if (d.OperationalText.Contains(Loc.T("Tahmini arıza")) || d.OperationalText.Contains(Loc.T("Hata")))
        {
            d.Notes.Add(Loc.T("Windows bu diskte arıza belirtisi bildiriyor. Önemli verilerinizi hemen yedekleyin."));
            level = HealthLevel.Bad;
        }
        if (d.Health == HealthLevel.Warning)
            d.Notes.Add(Loc.T("Windows bu disk için uyarı veriyor. Yedeklerinizi güncel tutun."));
        if (d.Health == HealthLevel.Bad)
            d.Notes.Add(Loc.T("Windows bu diski sağlıksız olarak işaretlemiş. Verilerinizi yedekleyip diski değiştirmeyi düşünün."));

        foreach (var warning in NvmeSmart.DescribeWarning(d.CriticalWarning))
        {
            d.Notes.Add(Loc.F("Disk kritik uyarı bildiriyor: {0}. Verilerinizi hemen yedekleyin.", warning));
            level = Max(level, HealthLevel.Bad);
        }
        if (d.AvailableSpare is { } spare && d.AvailableSpareThreshold is { } thr && thr > 0 && spare <= thr + 10 && (d.CriticalWarning & 1) == 0)
        {
            d.Notes.Add(Loc.F("Yedek blok alanı azalıyor (%{0}, eşik %{1}).", spare, thr));
            level = Max(level, HealthLevel.Warning);
        }

        if (d.Wear is { } w)
        {
            if (w >= 90) { d.Notes.Add(Loc.F("SSD ömrünün %{0}'i kullanılmış; yakında değiştirilmeli.", w)); level = Max(level, HealthLevel.Bad); }
            else if (w >= 70) { d.Notes.Add(Loc.F("SSD ömrünün %{0}'i kullanılmış.", w)); level = Max(level, HealthLevel.Warning); }
        }
        if (d.Temperature is { } t)
        {
            int limit = d.MediaType == "HDD" ? 55 : 70;
            if (t >= limit) { d.Notes.Add(Loc.F("Disk sıcak ({0} °C). Kasa havalandırmasını kontrol edin.", t)); level = Max(level, HealthLevel.Warning); }
        }
        if (d.UncorrectedErrors is > 0)
        {
            d.Notes.Add(Loc.F("{0} düzeltilemeyen okuma/yazma hatası kaydedilmiş. Yedek alın.", d.UncorrectedErrors));
            level = Max(level, HealthLevel.Warning);
        }
        if (!d.HasCounters)
            d.Notes.Add(Loc.T("Sıcaklık, yıpranma ve hata sayaçları için uygulamayı yönetici olarak başlatın."));

        d.Overall = level == HealthLevel.Unknown && d.HasCounters ? HealthLevel.Good : level;
    }

    private static HealthLevel Max(HealthLevel a, HealthLevel b) =>
        a == HealthLevel.Unknown ? b : b == HealthLevel.Unknown ? a : (HealthLevel)Math.Max((int)a, (int)b);
}
