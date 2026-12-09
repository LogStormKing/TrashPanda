using System.Reflection;
using System.Text.Json;

namespace TrashPanda.Core.Localization;

/// <summary>
/// Basit çeviri: anahtar Türkçe metnin kendisidir. İngilizce seçiliyse gömülü en.json'dan karşılığı döner,
/// karşılığı yoksa Türkçe metin kalır. Dil uygulama açılırken bir kez belirlenir.
/// </summary>
public static class Loc
{
    private static Dictionary<string, string> _en = new(StringComparer.Ordinal);

    /// <summary>"tr" ya da "en".</summary>
    public static string Current { get; private set; } = "tr";

    public static bool IsEnglish => Current == "en";

    public static void Init(string language)
    {
        Current = language == "en" ? "en" : "tr";
        if (!IsEnglish) return;
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("TrashPanda.Core.Localization.en.json");
            if (s is not null)
                _en = JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? _en;
        }
        catch { /* çeviri dosyası okunamazsa Türkçe kalır */ }
    }

    /// <summary>Türkçe metnin seçili dildeki karşılığı.</summary>
    public static string T(string tr) => IsEnglish && _en.TryGetValue(tr, out var en) ? en : tr;

    /// <summary>Biçimli metin: T("{0} dosya", n).</summary>
    public static string F(string trFormat, params object?[] args) => string.Format(T(trFormat), args);

    /// <summary>Test ve araçlar için: yüklü çeviri sayısı.</summary>
    public static int Count => _en.Count;
}
