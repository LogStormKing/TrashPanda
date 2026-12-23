using System.Diagnostics;
using TrashPanda.Core.Advice;
using TrashPanda.Core.Drives;
using TrashPanda.Core.Duplicates;
using TrashPanda.Core.History;
using TrashPanda.Core.Logging;
using TrashPanda.Core.Quarantine;
using TrashPanda.Core.Scanning;
using TrashPanda.Core.Settings;
using TrashPanda.Core.Util;

namespace TrashPanda.Core.Tests;

[Collection("Global state")]
public class ReliabilityTests
{
    private const long GB = 1L << 30;

    // ------------------------------------------------------------------ Ayarlar

    private static void WithSettings(TempDir t, Action<string> test)
    {
        var original = AppSettings.FilePath;
        AppSettings.FilePath = Path.Combine(t.Path, "ayarlar.json");
        try { test(AppSettings.FilePath); }
        finally { AppSettings.FilePath = original; }
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{ \"QuarantineDays\": 90, \"Lang")]
    public void Unreadable_settings_never_shorten_the_quarantine(string content)
    {
        using var t = new TempDir();
        WithSettings(t, path =>
        {
            File.WriteAllText(path, content);
            Assert.Equal(AppSettings.MaxQuarantineDays, AppSettings.Load().QuarantineDays);
            Assert.Equal(content, File.ReadAllText(path + ".bozuk"));
        });
    }

    [Fact]
    public void Settings_are_saved_without_leftover_files()
    {
        using var t = new TempDir();
        WithSettings(t, path =>
        {
            Assert.Equal(7, AppSettings.Load().QuarantineDays); // dosya hiç yok: varsayılan
            new AppSettings { QuarantineDays = 30 }.Save();
            new AppSettings { QuarantineDays = 45 }.Save();
            Assert.Equal(45, AppSettings.Load().QuarantineDays);
            Assert.Equal([path], Directory.GetFiles(t.Path));
        });
    }

    // ------------------------------------------------------------------ Karantina günlüğü

    [Fact]
    public void Purging_the_quarantine_is_logged_but_not_counted_as_freed_twice()
    {
        using var t = new TempDir();
        var original = DeletionLog.FilePath;
        DeletionLog.FilePath = Path.Combine(t.Path, "log.jsonl");
        try
        {
            var vault = new QuarantineVault(Path.Combine(t.Path, "karantina"), autoDelete: true);
            Assert.True(vault.Move(t.File("a.txt", 10), 10, "Test"));
            DeletionLog.Add(new DeletionEntry { Source = "Test", Mode = "Karantina", Items = 1, Bytes = 10 });

            var purged = new List<QuarantineEntry>();
            vault.PurgeExpired(DateTime.Now.AddDays(1), purged.Add);
            Assert.Equal("a.txt", Assert.Single(purged).Name);
            QuarantineStore.LogPurged(purged, failed: 0);

            var all = DeletionLog.ReadAll();
            Assert.Equal(2, all.Count);
            Assert.True(all[0].IsQuarantinePurge);
            Assert.EndsWith("a.txt", all[0].Path);
            Assert.Equal(10, DeletionLog.FreedBytes(all));
        }
        finally { DeletionLog.FilePath = original; }
    }

    // ------------------------------------------------------------------ Kopyalar

    [Fact]
    public void Duplicate_is_only_deletable_while_both_copies_are_unchanged()
    {
        using var t = new TempDir();
        var a = t.File("a.bin", 1000);
        t.File("b.bin", 1000);
        var g = Assert.Single(DuplicateFinder.Find(new DuplicateOptions { Roots = [t.Path], MinSize = 1, ExcludeSystem = false },
            new DuplicateProgress(), CancellationToken.None));
        var keep = g.Files.Single(f => f.Path == a);
        Assert.True(DuplicateFinder.IsUnchanged(keep));

        File.WriteAllBytes(a, new byte[999]);
        Assert.False(DuplicateFinder.IsUnchanged(keep));
        File.Delete(a);
        Assert.False(DuplicateFinder.IsUnchanged(keep));
    }

    // ------------------------------------------------------------------ Geçmiş

    private static ScanSnapshot Snap(int daysAgo, params (string Root, long Used, string Method)[] drives) => new()
    {
        TakenAt = DateTime.Now.AddDays(-daysAgo),
        Drives = drives.Select(d => new DriveSnapshot
        {
            Root = d.Root, Name = d.Root, TotalSize = 1000 * GB, FreeSpace = 1000 * GB - d.Used, Method = d.Method,
            Folders = { [d.Root + "Oyun"] = d.Used / 2 },
        }).ToList(),
    };

    [Fact]
    public void Home_change_only_counts_drives_in_both_scans()
    {
        var last = Snap(0, (@"C:\", 110 * GB, ""));
        var both = Snap(8, (@"C:\", 100 * GB, ""), (@"D:\", 500 * GB, ""));
        var other = Snap(9, (@"D:\", 500 * GB, ""));

        var change = ScanHistory.RecentChange([last, other, both])!;
        Assert.Equal(10 * GB, change.Value.Delta);
        Assert.Same(both, change.Value.Baseline);
        Assert.Null(ScanHistory.RecentChange([last, other]));
        Assert.Null(ScanHistory.RecentChange([last]));
    }

    [Theory]
    [InlineData("MFT (hızlı)", "Klasör taraması", true)]
    [InlineData("Klasör taraması", "Folder scan", false)]
    [InlineData("MFT (hızlı)", "MFT (hızlı)", false)]
    public void Comparison_knows_when_the_scan_methods_differ(string before, string after, bool differ)
    {
        var c = Assert.Single(ScanHistory.Compare(Snap(1, (@"C:\", 100 * GB, before)), Snap(0, (@"C:\", 200 * GB, after))));
        Assert.Equal(differ, c.MethodsDiffer);
    }

    // ------------------------------------------------------------------ Yollar

    [Theory]
    [InlineData("C:\"", @"C:\")]
    [InlineData("C:", @"C:\")]
    [InlineData(@"C:\", @"C:\")]
    [InlineData("\"D:\\Oyunlar\"", @"D:\Oyunlar")]
    [InlineData("", null)]
    public void Explorer_argument_is_read_correctly(string raw, string? expected) =>
        Assert.Equal(expected, PathArgument.Parse(raw));

    [Fact]
    public void Folder_lookup_does_not_confuse_similar_names()
    {
        var root = new DirNode(@"D:\Oyun", null);
        var child = new DirNode("Alt", root);
        root.Children = [child];
        Assert.Same(child, root.Find(@"d:\oyun\alt"));
        Assert.Same(root, root.Find(@"D:\Oyun\"));
        Assert.Null(root.Find(@"D:\Oyunlar\Alt"));

        var drive = new DirNode(@"D:\", null) { Children = [new DirNode("Oyunlar", null)] };
        Assert.Same(drive.Children[0], drive.Find(@"D:\Oyunlar"));
    }

    // ------------------------------------------------------------------ Öneriler

    [Fact]
    public void Compressed_folder_is_recognised()
    {
        using var t = new TempDir();
        t.File(@"oyun\veri.bin", 4 << 20);
        var folder = Path.Combine(t.Path, "oyun");
        Assert.False(Compressor.IsCompressed(folder));

        using var p = Process.Start(new ProcessStartInfo("compact.exe", $"/c /s:\"{folder}\" /i /q /exe:xpress8k")
            { CreateNoWindow = true, RedirectStandardOutput = true })!;
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(Compressor.IsCompressed(folder));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("E:", 1)]
    public void Moving_is_only_suggested_when_there_is_a_target_drive(string? moveTo, int expected)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var root = new DirNode(profile, null);
        var ollama = new DirNode(".ollama", root);
        ollama.Children = [new DirNode("models", ollama) { Size = 50 * GB }];
        root.Children = [ollama];
        var scan = new ScanResult
        {
            Drive = new DriveSummary(profile, "", "NTFS", DriveType.Fixed, 0, 0), Root = root,
            LargestFiles = [], Extensions = [], Duration = TimeSpan.Zero,
        };
        var list = new List<Suggestion>();
        Advisor.AddToolDataSuggestions(list, scan, moveTo);
        Assert.Equal(expected, list.Count);
    }
}
