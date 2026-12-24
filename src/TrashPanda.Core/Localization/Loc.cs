using System.Reflection;
using System.Text.Json;

namespace TrashPanda.Core.Localization;

/// <summary>
/// Basit çeviri: anahtar Türkçe metnin kendisidir. İngilizce seçiliyse gömülü en.json'dan karşılığı döner,
/// karşılığı yoksa Türkçe metin kalır. Dil uygulama açılırken bir kez belirlenir.
/// </summary>
public static class Loc
{
    private static readonly Lazy<Dictionary<string, string>> English = new(LoadEnglish);

    /// <summary>"tr" ya da "en".</summary>
    public static string Current { get; private set; } = "tr";

    public static bool IsEnglish => Current == "en";

    public static void Init(string language) => Current = language == "en" ? "en" : "tr";

    private static Dictionary<string, string> LoadEnglish()
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("TrashPanda.Core.Localization.en.json");
            if (s is not null && JsonSerializer.Deserialize<Dictionary<string, string>>(s) is { } map) return map;
        }
        catch { /* çeviri dosyası okunamazsa Türkçe kalır */ }
        return [];
    }

    /// <summary>Türkçe metnin seçili dildeki karşılığı.</summary>
    public static string T(string tr) => IsEnglish ? InEnglish(tr) : tr;

    /// <summary>Seçili dilden bağımsız İngilizce karşılık (yoksa Türkçesi).</summary>
    public static string InEnglish(string tr) => English.Value.GetValueOrDefault(tr, tr);

    /// <summary>Biçimli metin: T("{0} dosya", n).</summary>
    public static string F(string trFormat, params object?[] args) => string.Format(T(trFormat), args);

    /// <summary>Test ve araçlar için: yüklü çeviri sayısı.</summary>
    public static int Count => English.Value.Count;
}
