using TrashPanda.Core.Localization;
using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using TrashPanda.Core.Drives;
using TrashPanda.Core.History;
using TrashPanda.Core.Junk;
using TrashPanda.Core.Scanning;
using TrashPanda.Core.Util;

namespace TrashPanda.Core.Schedule;

public sealed class ScheduleSettings
{
    public bool Enabled { get; set; }
    /// <summary>0 = her gün, 1 = her hafta, 2 = her ay.</summary>
    public int Frequency { get; set; } = 1;
    /// <summary>Haftalıkta gün: 0 = Pazartesi … 6 = Pazar.</summary>
    public int DayOfWeek { get; set; }
    public int Hour { get; set; } = 12;
    /// <summary>Bir sürücünün boş alanı bu yüzdenin altına inerse bildir.</summary>
    public int NotifyFreePercent { get; set; } = 10;
    /// <summary>Çöp bu kadar GB'ı geçerse bildir.</summary>
    public int NotifyJunkGb { get; set; } = 5;
    public DateTime? LastRun { get; set; }
    public string LastResult { get; set; } = "";
    /// <summary>Windows'taki görevin hangi sürümle oluşturulduğu; eskiyse yenilenir.</summary>
    public int TaskVersion { get; set; }
}

/// <summary>Windows Görev Zamanlayıcı ile düzenli arka plan taraması.</summary>
public static class ScheduledScan
{
    public const string Argument = "--background-scan";
    public const string DefaultTaskName = @"TrashPanda\Düzenli tarama";

    private static string SettingsPath =>
        Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TrashPanda", "zamanlama.json");

    public static ScheduleSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<ScheduleSettings>(File.ReadAllText(SettingsPath)) ?? new();
        }
        catch { }
        return new();
    }

    public static void Save(ScheduleSettings s)
    {
        AtomicFile.WriteAllText(SettingsPath, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    /// <summary>2: pilde de çalışır, kaçan tarama sonradan yapılır.</summary>
    private const int CurrentTaskVersion = 2;

    /// <summary>
    /// Görevi Windows'a kaydeder ya da kaldırır. Ayar yalnızca bu başarılıysa saklanır; yoksa uygulama
    /// aslında olmayan bir taramayı açık gösterirdi. Hata varsa açıklamasını döndürür.
    /// </summary>
    public static string? Apply(ScheduleSettings s, string exePath)
    {
        var error = s.Enabled ? Register(s, exePath) : Unregister();
        if (error is not null) return error;
        s.TaskVersion = CurrentTaskVersion;
        Save(s);
        return null;
    }

    /// <summary>Eski bir sürümün oluşturduğu görevi yeni ayarlarla yeniler.</summary>
    /// <param name="exePath">Görevin başlattığı program artık yoksa kullanılacak yol.</param>
    public static void UpgradeTask(string exePath)
    {
        var s = Load();
        if (!s.Enabled || s.TaskVersion >= CurrentTaskVersion) return;
        if (RunSchtasks($"/Query /TN \"{DefaultTaskName}\" /XML", out var xml) is not null) return; // görev yok: kullanıcı silmiş
        // Kurulu olmayan başka bir kopya açıldı diye görev o kopyayı başlatır hale gelmesin.
        Apply(s, CommandOf(xml) is { } current && File.Exists(current) ? current : exePath);
    }

    /// <summary>Görev tanımındaki programın yolu; tanım okunamazsa null.</summary>
    internal static string? CommandOf(string xml)
    {
        try { return XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == "Command")?.Value.Trim('"'); }
        catch (System.Xml.XmlException) { return null; }
    }

    /// <summary>Görevi oluşturur ya da günceller. Hata varsa açıklamasını döndürür.</summary>
    public static string? Register(ScheduleSettings s, string exePath, string taskName = DefaultTaskName)
    {
        var file = Path.Join(Path.GetTempPath(), $"TrashPanda-{Guid.NewGuid():N}.xml");
        try
        {
            byte[] content = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(BuildTaskXml(s, exePath, DateTime.Now))];
            File.WriteAllBytes(file, content);

            // Geçici klasöre her program yazabilir: schtasks okuyana kadar dosya kilitlenir ve içeriğinin değişmediğine bakılır.
            using var locked = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            var actual = new byte[content.Length];
            locked.ReadExactly(actual);
            if (locked.Length != content.Length || !actual.AsSpan().SequenceEqual(content)) return Loc.T("Görev dosyası yazılırken değiştirildi.");
            return RunSchtasks($"/Create /F /TN \"{taskName}\" /XML \"{file}\"");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
        finally
        {
            try { File.Delete(file); } catch { }
        }
    }

    /// <summary>
    /// Görev tanımı. schtasks'ın komut satırı seçenekleriyle kurulan görev pilde çalışmaz ve kaçırdığı saati telafi etmez;
    /// bunlar yalnızca XML ile ayarlanabilir. Görev, kullanıcı oturum açmışken normal yetkiyle çalışır.
    /// </summary>
    internal static string BuildTaskXml(ScheduleSettings s, string exePath, DateTime now)
    {
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        XElement E(string name, params object[] content) => new(ns + name, content);
        string[] days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];
        var months = System.Globalization.CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Where(m => m.Length > 0);

        var start = now.Date.AddHours(Math.Clamp(s.Hour, 0, 23));
        if (start <= now) start = start.AddDays(1);
        var schedule = s.Frequency switch
        {
            0 => E("ScheduleByDay", E("DaysInterval", 1)),
            2 => E("ScheduleByMonth", E("DaysOfMonth", E("Day", 1)), E("Months", months.Select(m => (object)E(m)).ToArray())),
            _ => E("ScheduleByWeek", E("DaysOfWeek", E(days[Math.Clamp(s.DayOfWeek, 0, 6)])), E("WeeksInterval", 1)),
        };

        return E("Task", new XAttribute("version", "1.2"),
            E("Triggers", E("CalendarTrigger", E("StartBoundary", start.ToString("s")), E("Enabled", true), schedule)),
            E("Principals", E("Principal", new XAttribute("id", "Author"),
                E("UserId", WindowsIdentity.GetCurrent().User!.Value), E("LogonType", "InteractiveToken"), E("RunLevel", "LeastPrivilege"))),
            E("Settings",
                E("MultipleInstancesPolicy", "IgnoreNew"), E("DisallowStartIfOnBatteries", false), E("StopIfGoingOnBatteries", false),
                E("StartWhenAvailable", true), E("ExecutionTimeLimit", "PT4H"), E("Enabled", true)),
            E("Actions", new XAttribute("Context", "Author"),
                E("Exec", E("Command", $"\"{exePath}\""), E("Arguments", Argument)))).ToString();
    }

    public static string? Unregister(string taskName = DefaultTaskName)
    {
        var err = RunSchtasks($"/Delete /F /TN \"{taskName}\"");
        // Görev zaten yoksa hata sayma.
        return err is not null && !IsRegistered(taskName) ? null : err;
    }

    public static bool IsRegistered(string taskName = DefaultTaskName) => RunSchtasks($"/Query /TN \"{taskName}\"") is null;

    /// <summary>schtasks hatalarını eski konsol kod sayfasıyla yazar; UTF-8 okununca Türkçe harfler bozulur.</summary>
    private static Encoding OemEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(System.Globalization.CultureInfo.InstalledUICulture.TextInfo.OEMCodePage);
    }

    private static string? RunSchtasks(string args) => RunSchtasks(args, out _);

    private static string? RunSchtasks(string args, out string output)
    {
        output = "";
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = OemEncoding(),
                StandardErrorEncoding = OemEncoding(),
            };
            using var p = Process.Start(psi)!;
            // İkisi birden okunur: biri dolup beklerken diğerini beklemek programı kilitlerdi.
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEnd();
            output = stdout.Result;
            p.WaitForExit(15000);
            return p.ExitCode == 0 ? null : (string.IsNullOrWhiteSpace(stderr) ? $"schtasks {p.ExitCode}" : stderr.Trim());
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    // ------------------------------------------------------------------ Arka plan taraması

    public sealed record BackgroundResult(ScanSnapshot Snapshot, List<string> Alerts, string Summary);

    /// <summary>Pencere açmadan tüm yerel sürücüleri tarar, geçmişe kaydeder ve uyarıları döndürür.</summary>
    public static BackgroundResult Run(ScheduleSettings settings, CancellationToken ct)
    {
        ScanExclusions.Set(Settings.AppSettings.Load().ExcludedFolders);
        var drives = DriveService.GetDrives().Where(d => d.Type == DriveType.Fixed).ToList();
        var scanner = new DriveScanner(topFileCount: 200);
        var results = drives.AsParallel().WithCancellation(ct).Select(d =>
        {
            if (MftScanner.CanUse(d))
            {
                try { return MftScanner.Scan(d, new ScanProgress(), 200, ct); }
                catch (OperationCanceledException) { throw; }
                catch { }
            }
            // Bir sürücü okunamazsa (ör. tarama sırasında çıkarıldı) diğerlerinin sonucu kaybolmasın.
            try { return scanner.Scan(d, new ScanProgress(), ct); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }).OfType<ScanResult>().ToList();
        if (results.Count == 0) throw new IOException(Loc.T("Hiçbir sürücü taranamadı."));

        long junk = JunkScanner.MeasureAll(JunkCatalog.All, ct).Sum(m => m.TotalBytes);
        var previous = ScanHistory.LoadAll().FirstOrDefault();
        var snap = ScanHistory.CreateSnapshot(results, junk, "Zamanlanmış");
        ScanHistory.Save(snap);

        var alerts = new List<string>();
        foreach (var d in snap.Drives)
        {
            double freePct = d.TotalSize > 0 ? d.FreeSpace * 100.0 / d.TotalSize : 100;
            if (freePct < settings.NotifyFreePercent)
                alerts.Add(Loc.F("{0}: yalnızca {1} boş (%{2:0}).", d.Name, SizeFormatter.Format(d.FreeSpace), freePct));
        }
        if (junk >= settings.NotifyJunkGb * 1024L * 1024 * 1024)
            alerts.Add(Loc.F("{0} çöp dosya temizlenebilir.", SizeFormatter.Format(junk)));

        if (previous is not null)
        {
            foreach (var c in ScanHistory.Compare(previous, snap))
            {
                if (c.UsedDelta >= 10L * 1024 * 1024 * 1024)
                {
                    var top = c.MethodsDiffer ? null : c.Grown.FirstOrDefault();
                    alerts.Add(Loc.F("{0} son taramadan beri {1} doldu", c.Name, SizeFormatter.Format(c.UsedDelta)) +
                               (top is null ? "." : Loc.F("; en çok büyüyen: {0} (+{1}).", Path.GetFileName(top.Path.TrimEnd('\\')), SizeFormatter.Format(top.Delta))));
                }
            }
        }

        var summary = string.Join(" · ", snap.Drives.Select(d => Loc.F("{0}: {1} boş", d.Name, SizeFormatter.Format(d.FreeSpace)))) +
                      Loc.F(" · çöp {0}", SizeFormatter.Format(junk));
        // Tarama sürerken ayarlar değiştirilmiş olabilir: yalnızca sonuç alanları yazılır.
        var latest = Load();
        latest.LastRun = snap.TakenAt;
        latest.LastResult = alerts.Count > 0 ? string.Join(" ", alerts) : summary;
        Save(latest);
        return new BackgroundResult(snap, alerts, summary);
    }
}
