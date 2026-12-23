using TrashPanda.Core.Localization;
using System.Diagnostics;
using System.Text.Json;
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

    /// <summary>Görevi oluşturur ya da günceller. Hata varsa açıklamasını döndürür.</summary>
    public static string? Register(ScheduleSettings s, string exePath, string taskName = DefaultTaskName)
    {
        string[] days = ["MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN"];
        var when = s.Frequency switch
        {
            0 => "/SC DAILY",
            2 => "/SC MONTHLY /D 1",
            _ => $"/SC WEEKLY /D {days[Math.Clamp(s.DayOfWeek, 0, 6)]}",
        };
        // Görev, kullanıcı oturum açmışken normal yetkiyle çalışır.
        var args = $"/Create /F /TN \"{taskName}\" /TR \"\\\"{exePath}\\\" {Argument}\" {when} /ST {Math.Clamp(s.Hour, 0, 23):00}:00 /IT";
        return RunSchtasks(args);
    }

    public static string? Unregister(string taskName = DefaultTaskName)
    {
        var err = RunSchtasks($"/Delete /F /TN \"{taskName}\"");
        // Görev zaten yoksa hata sayma.
        return err is not null && !IsRegistered(taskName) ? null : err;
    }

    public static bool IsRegistered(string taskName = DefaultTaskName) => RunSchtasks($"/Query /TN \"{taskName}\"") is null;

    private static string? RunSchtasks(string args)
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi)!;
            var stderr = p.StandardError.ReadToEnd();
            p.StandardOutput.ReadToEnd();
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
        settings.LastRun = snap.TakenAt;
        settings.LastResult = alerts.Count > 0 ? string.Join(" ", alerts) : summary;
        Save(settings);
        return new BackgroundResult(snap, alerts, summary);
    }
}
