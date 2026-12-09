using System.Text.Encodings.Web;
using System.Text.Json;

namespace TrashPanda.Core.Settings;

/// <summary>Kullanıcı ayarları: %LOCALAPPDATA%\TrashPanda\ayarlar.json</summary>
public sealed class AppSettings
{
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

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TrashPanda");
    public static string FilePath => Path.Combine(Folder, "ayarlar.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return Normalize(JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new());
        }
        catch { /* bozuk dosya: varsayılanlar */ }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(Normalize(this), Json));
    }

    private static AppSettings Normalize(AppSettings s)
    {
        s.QuarantineDays = Math.Clamp(s.QuarantineDays, 1, 90);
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
