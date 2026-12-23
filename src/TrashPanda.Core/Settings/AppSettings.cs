using System.Text.Encodings.Web;
using System.Text.Json;
using TrashPanda.Core.Util;

namespace TrashPanda.Core.Settings;

/// <summary>Kullanıcı ayarları: %LOCALAPPDATA%\TrashPanda\ayarlar.json</summary>
public sealed class AppSettings
{
    public const int MaxQuarantineDays = 90;

    /// <summary>Taramada atlanan klasörler (tam yol).</summary>
    public List<string> ExcludedFolders { get; set; } = [];

    /// <summary>"Dark", "Light" ya da "System".</summary>
    public string Theme { get; set; } = "Dark";

    /// <summary>"tr" ya da "en".</summary>
    public string Language { get; set; } = "tr";

    public int QuarantineDays { get; set; } = 7;

    public bool IncludeRemovable { get; set; } = true;
    public bool IncludeNetwork { get; set; }

    /// <summary>Pencere kapatılınca sistem tepsisinde çalışmaya devam et.</summary>
    public bool CloseToTray { get; set; }

    /// <summary>Tepsideyken boş alanı izle ve azalınca uyar.</summary>
    public bool WatchFreeSpace { get; set; } = true;
    public int WatchFreePercent { get; set; } = 10;

    public static string FilePath { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TrashPanda", "ayarlar.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Dosya yoksa varsayılanlar. Dosya var ama okunamıyorsa seçilmiş karantina süresi bilinmiyordur: öğeler erken
    /// silinmesin diye en uzun süre kullanılır ve bozuk dosyanın kopyası saklanır.
    /// </summary>
    public static AppSettings Load()
    {
        if (!File.Exists(FilePath)) return new AppSettings();
        try
        {
            if (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) is { } s) return Normalize(s);
        }
        catch { }

        try { File.Copy(FilePath, FilePath + ".bozuk", overwrite: true); } catch { }
        return new AppSettings { QuarantineDays = MaxQuarantineDays };
    }

    public void Save() => AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(Normalize(this), Json));

    private static AppSettings Normalize(AppSettings s)
    {
        s.QuarantineDays = Math.Clamp(s.QuarantineDays, 1, MaxQuarantineDays);
        s.WatchFreePercent = Math.Clamp(s.WatchFreePercent, 1, 50);
        s.ExcludedFolders = s.ExcludedFolders
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => Path.TrimEndingDirectorySeparator(p.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (s.Theme is not ("Dark" or "Light" or "System")) s.Theme = "Dark";
        if (s.Language is not ("tr" or "en")) s.Language = "tr";
        return s;
    }
}
