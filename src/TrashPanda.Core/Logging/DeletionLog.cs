using TrashPanda.Core.Localization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TrashPanda.Core.Logging;

/// <summary>Silme günlüğünde bir işlem.</summary>
public sealed class DeletionEntry
{
    public DateTime Time { get; set; } = DateTime.Now;
    /// <summary>Kaynak: çöp kategorisi adı, "Elle silme", "Kopya dosyalar", "Program kaldırma"…</summary>
    public string Source { get; set; } = "";
    /// <summary>"Karantina", "Geri Dönüşüm Kutusu", "Kalıcı", "Kaldırıcı".</summary>
    public string Mode { get; set; } = "";
    /// <summary>Tek öğeyse yolu; kategori temizliğinde boş.</summary>
    public string Path { get; set; } = "";
    public long Items { get; set; }
    public long Bytes { get; set; }
    public long Failed { get; set; }

    /// <summary>Karantinadan kalıcı silme: öğe karantinaya alınırken zaten sayılmıştı.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool IsQuarantinePurge => Source == DeletionLog.QuarantinePurgeSource;
}

/// <summary>Silinenleri %LOCALAPPDATA%\TrashPanda\silme-gunlugu.jsonl dosyasına satır satır yazar.</summary>
public static class DeletionLog
{
    public const string QuarantinePurgeSource = "Karantinadan silme";

    private static readonly Lock Gate = new();
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string FilePath { get; set; } =
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TrashPanda", "silme-gunlugu.jsonl");

    public static event EventHandler? Changed;

    public static void Add(DeletionEntry e)
    {
        if (e.Items == 0 && e.Failed == 0) return;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
                File.AppendAllText(FilePath, JsonSerializer.Serialize(e, Json) + "\n", Encoding.UTF8);
            }
            Changed?.Invoke(null, EventArgs.Empty);
        }
        catch { /* günlük yazılamasa da silme işlemi geçerlidir */ }
    }

    /// <summary>En yeniden eskiye.</summary>
    public static List<DeletionEntry> ReadAll()
    {
        var list = new List<DeletionEntry>();
        try
        {
            if (!File.Exists(FilePath)) return list;
            string[] lines;
            lock (Gate) lines = File.ReadAllLines(FilePath, Encoding.UTF8);
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try { if (JsonSerializer.Deserialize<DeletionEntry>(line, Json) is { } e) list.Add(e); }
                catch { /* bozuk satır */ }
            }
        }
        catch { }
        list.Reverse();
        return list;
    }

    /// <summary>Silinenlerin toplamı; karantinadan geçen öğeler iki kez sayılmaz.</summary>
    public static long FreedBytes(IEnumerable<DeletionEntry> entries) => entries.Where(e => !e.IsQuarantinePurge).Sum(e => e.Bytes);

    public static void Clear()
    {
        lock (Gate) { try { File.Delete(FilePath); } catch { } }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Günlüğe Türkçe anahtar yazılır (dil değişse de tutarlı kalsın); ekranda Loc.T ile çevrilir.</summary>
    public static string ModeText(Junk.DeleteMode m) => m switch
    {
        Junk.DeleteMode.Quarantine => "Karantina",
        Junk.DeleteMode.RecycleBin => "Geri Dönüşüm Kutusu",
        _ => "Kalıcı",
    };
}
