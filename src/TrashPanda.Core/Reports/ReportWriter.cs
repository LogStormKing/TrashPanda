using TrashPanda.Core.Localization;
using System.Globalization;
using System.Net;
using System.Text;
using TrashPanda.Core.Advice;
using TrashPanda.Core.Health;
using TrashPanda.Core.Scanning;
using TrashPanda.Core.Util;

namespace TrashPanda.Core.Reports;

public sealed class ReportData
{
    public required IReadOnlyList<ScanResult> Results { get; init; }
    public long JunkBytes { get; init; }
    public IReadOnlyList<(string Name, long Bytes)> JunkCategories { get; init; } = [];
    public IReadOnlyList<Suggestion> Suggestions { get; init; } = [];
    public IReadOnlyList<PhysicalDiskHealth> Disks { get; init; } = [];
    public DateTime CreatedAt { get; init; } = DateTime.Now;
}

/// <summary>Tarama sonucunu tek dosyalık HTML rapor ya da CSV olarak dışa aktarır.</summary>
public static class ReportWriter
{
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    private static string F(long b) => SizeFormatter.Format(b);

    public static void WriteHtml(string path, ReportData data)
    {
        var sb = new StringBuilder();
        sb.Append("""
            <!DOCTYPE html>
            <html lang="tr"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>TrashPanda disk raporu</title>
            <style>
            :root{--bg:#f7f6f3;--card:#fff;--text:#1f2328;--muted:#6b7280;--line:#e5e2dc;--accent:#2f7d6d;--warn:#b7791f;--bad:#c2410c}
            *{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--text);font:14px/1.5 "Segoe UI",system-ui,sans-serif}
            main{max-width:1100px;margin:0 auto;padding:32px 24px 64px}
            h1{font-size:26px;margin:0}h2{font-size:18px;margin:36px 0 12px}
            .muted{color:var(--muted)}.grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(250px,1fr));gap:12px}
            .card{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:14px 16px}
            .bar{height:8px;background:#ece9e3;border-radius:4px;overflow:hidden;margin:8px 0}.bar>i{display:block;height:100%;background:var(--accent)}
            table{width:100%;border-collapse:collapse;background:var(--card);border:1px solid var(--line);border-radius:10px;overflow:hidden}
            th,td{text-align:left;padding:7px 10px;border-bottom:1px solid var(--line);vertical-align:top}th{background:#f1efea;font-weight:600}
            td.n,th.n{text-align:right;white-space:nowrap;font-variant-numeric:tabular-nums}td.p{word-break:break-all;color:var(--muted);font-size:12px}
            .tag{display:inline-block;padding:1px 8px;border-radius:10px;font-size:12px;font-weight:600;background:#e6f2ef;color:var(--accent)}
            .tag.warn{background:#fbf0dc;color:var(--warn)}.tag.bad{background:#fde5da;color:var(--bad)}
            code{background:#f1efea;padding:1px 5px;border-radius:4px;font-size:12px}
            </style></head><body><main>
            """);
        if (Loc.IsEnglish) sb.Replace("lang=\"tr\"", "lang=\"en\"").Replace("<title>TrashPanda disk raporu", "<title>TrashPanda disk report");
        sb.Append(Loc.F("<h1>TrashPanda disk raporu</h1><p class=\"muted\">{0:dd.MM.yyyy HH:mm} · {1}</p>", data.CreatedAt, E(Environment.MachineName)));

        // Sürücüler
        sb.Append(Loc.T("<h2>Sürücüler</h2><div class=\"grid\">"));
        foreach (var r in data.Results)
        {
            var d = r.Drive;
            sb.Append(Loc.F("<div class=\"card\"><b>{0}</b> <span class=\"muted\">{1}</span>", E(d.DisplayName), E(d.Format)))
              .Append(Loc.F("<div class=\"bar\"><i style=\"width:{0}%\"></i></div>", (d.UsedRatio * 100).ToString("0.#", CultureInfo.InvariantCulture)))
              .Append(Loc.F("{0} / {1} dolu · {2} boş<br>", F(d.UsedSpace), F(d.TotalSize), F(d.FreeSpace)))
              .Append(Loc.F("<span class=\"muted\">{0} dosya · {1} · {2:0.0} sn</span></div>", SizeFormatter.Count(r.Root.FileCount), E(Loc.T(r.Method)), r.Duration.TotalSeconds));
        }
        sb.Append("</div>");

        // Disk sağlığı
        if (data.Disks.Count > 0)
        {
            sb.Append(Loc.T("<h2>Disk sağlığı</h2><table><tr><th>Disk</th><th>Tür</th><th>Durum</th><th class=\"n\">Sıcaklık</th><th class=\"n\">Yıpranma</th><th class=\"n\">Çalışma</th><th class=\"n\">Yazılan</th><th>Notlar</th></tr>"));
            foreach (var h in data.Disks)
            {
                var cls = h.Overall switch { HealthLevel.Bad => Loc.T("tag bad"), HealthLevel.Warning => Loc.T("tag warn"), _ => "tag" };
                sb.Append(Loc.F("<tr><td>{0}<br><span class=\"muted\">{1}</span></td>", E(h.Model), E(string.Join(", ", h.DriveLetters))))
                  .Append(Loc.F("<td>{0} · {1}</td><td><span class=\"{2}\">{3}</span></td>", E(h.MediaType), E(h.BusType), cls, E(h.HealthText)))
                  .Append($"<td class=\"n\">{(h.Temperature is { } t ? $"{t} °C" : "-")}</td>")
                  .Append($"<td class=\"n\">{(h.Wear is { } w ? $"%{w}" : "-")}</td>")
                  .Append($"<td class=\"n\">{h.PowerOnHoursText ?? "-"}</td>")
                  .Append($"<td class=\"n\">{h.BytesWrittenText ?? "-"}</td>")
                  .Append($"<td>{E(string.Join(" ", h.Notes))}</td></tr>");
            }
            sb.Append("</table>");
        }

        // Dosya türleri
        var types = FileTypeCatalog.Summarize(FileTypeCatalog.Merge(data.Results.Select(r => r.Extensions)));
        long typeTotal = Math.Max(1, types.Sum(t => t.Bytes));
        sb.Append(Loc.T("<h2>Diski dolduran dosya türleri</h2><table><tr><th>Tür</th><th class=\"n\">Boyut</th><th class=\"n\">Oran</th><th class=\"n\">Dosya</th></tr>"));
        foreach (var t in types)
            sb.Append($"<tr><td>{E(t.Category)}</td><td class=\"n\">{F(t.Bytes)}</td><td class=\"n\">%{t.Bytes * 100.0 / typeTotal:0.0}</td><td class=\"n\">{SizeFormatter.Count(t.Count)}</td></tr>");
        sb.Append("</table>");

        // Öneriler
        if (data.Suggestions.Count > 0)
        {
            sb.Append(Loc.T("<h2>Yer açma önerileri</h2><table><tr><th>Öneri</th><th class=\"n\">Tahmini kazanç</th></tr>"));
            foreach (var s in data.Suggestions)
            {
                sb.Append(Loc.F("<tr><td><span class=\"tag\">{0}</span> <b>{1}</b><br><span class=\"muted\">{2}</span>", E(s.KindText), E(s.Title), E(s.Description).Replace("\n", "<br>")));
                if (s.Command is not null) sb.Append($"<br><code>{E(s.Command)}</code>");
                sb.Append($"</td><td class=\"n\">{(s.EstimateIsRough ? "~" : "")}{F(s.EstimatedBytes)}</td></tr>");
            }
            sb.Append("</table>");
        }

        // Çöp
        if (data.JunkCategories.Count > 0)
        {
            sb.Append(Loc.F("<h2>Çöp dosyalar ({0})</h2><table><tr><th>Kategori</th><th class=\"n\">Boyut</th></tr>", F(data.JunkBytes)));
            foreach (var (name, bytes) in data.JunkCategories.Where(j => j.Bytes > 0).OrderByDescending(j => j.Bytes))
                sb.Append($"<tr><td>{E(name)}</td><td class=\"n\">{F(bytes)}</td></tr>");
            sb.Append("</table>");
        }

        // En büyük klasörler / dosyalar
        sb.Append(Loc.T("<h2>En büyük klasörler</h2><table><tr><th class=\"n\">Boyut</th><th>Klasör</th></tr>"));
        foreach (var n in LargestFolders(data.Results, 50))
            sb.Append($"<tr><td class=\"n\">{F(n.Size)}</td><td class=\"p\">{E(n.FullPath)}</td></tr>");
        sb.Append("</table>");

        sb.Append(Loc.T("<h2>En büyük dosyalar</h2><table><tr><th class=\"n\">Boyut</th><th>Dosya</th><th class=\"n\">Değiştirilme</th></tr>"));
        foreach (var f in data.Results.SelectMany(r => r.LargestFiles).OrderByDescending(f => f.Size).Take(50))
            sb.Append($"<tr><td class=\"n\">{F(f.Size)}</td><td class=\"p\">{E(f.FullPath)}</td><td class=\"n\">{f.LastWriteTime:dd.MM.yyyy}</td></tr>");
        sb.Append("</table>");

        sb.Append(Loc.T("<p class=\"muted\" style=\"margin-top:32px\">TrashPanda ile oluşturuldu.</p></main></body></html>"));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    /// <summary>En büyük dosya ve klasörleri Excel'in açabileceği CSV olarak yazar (noktalı virgül ayraçlı, UTF-8 BOM).</summary>
    public static void WriteCsv(string path, ReportData data)
    {
        static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine(Loc.T("Tür;Yol;Boyut (bayt);Boyut;Dosya sayısı;Değiştirilme"));
        foreach (var n in LargestFolders(data.Results, 500))
            sb.AppendLine(Loc.F("Klasör;{0};{1};{2};{3};", Q(n.FullPath), n.Size.ToString(inv), Q(F(n.Size)), n.FileCount.ToString(inv)));
        foreach (var f in data.Results.SelectMany(r => r.LargestFiles).OrderByDescending(f => f.Size))
            sb.AppendLine(Loc.F("Dosya;{0};{1};{2};;{3:yyyy-MM-dd}", Q(f.FullPath), f.Size.ToString(inv), Q(F(f.Size)), f.LastWriteTime));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    private static List<DirNode> LargestFolders(IEnumerable<ScanResult> results, int count)
    {
        var heap = new PriorityQueue<DirNode, long>();
        var stack = new Stack<DirNode>();
        foreach (var r in results)
            foreach (var c in r.Root.Children) stack.Push(c);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (heap.Count < count) heap.Enqueue(n, n.Size);
            else if (n.Size > heap.Peek().Size) heap.EnqueueDequeue(n, n.Size);
            else continue;
            foreach (var c in n.Children) stack.Push(c);
        }
        return heap.UnorderedItems.Select(x => x.Element).OrderByDescending(n => n.Size).ToList();
    }
}
