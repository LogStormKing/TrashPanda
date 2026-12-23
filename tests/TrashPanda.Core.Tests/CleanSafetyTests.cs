using TrashPanda.Core.Duplicates;
using TrashPanda.Core.Junk;
using TrashPanda.Core.Logging;
using TrashPanda.Core.Scanning;

namespace TrashPanda.Core.Tests;

/// <summary>Tarama ile silme arasında geçen sürede ve hariç tutulan klasörlerde güvenlik.</summary>
[Collection("Global state")]
public class CleanSafetyTests
{
    private static readonly DateTime Old = DateTime.Now.AddDays(-10);

    private static JunkMeasurement Measure(string path, string[]? patterns = null) => JunkScanner.Measure(new JunkCategory
    {
        Id = "test", Group = "test", Name = "test", Description = "",
        Targets = [new JunkTarget(path) { MinAgeDays = 1, FilePatterns = patterns }],
    }, CancellationToken.None);

    private static CleanResult Clean(TempDir t, JunkMeasurement m)
    {
        var original = DeletionLog.FilePath;
        DeletionLog.FilePath = Path.Combine(t.Path, "log.jsonl");
        try { return Cleaner.Clean([m], DeleteMode.Permanent, null, CancellationToken.None); }
        finally { DeletionLog.FilePath = original; }
    }

    private static string OldFile(TempDir t, string relative)
    {
        var f = t.File(relative, 10);
        File.SetLastWriteTime(f, Old);
        Directory.SetLastWriteTime(Path.GetDirectoryName(f)!, Old);
        return f;
    }

    [Fact]
    public void Folder_that_got_a_new_file_after_the_scan_is_kept()
    {
        using var t = new TempDir();
        var used = OldFile(t, @"temp\kullanilan\eski.tmp");
        var unused = OldFile(t, @"temp\bos\eski.tmp");
        var m = Measure(Path.Combine(t.Path, "temp"));
        Assert.Equal(2, m.Items.Count);
        var added = t.File(@"temp\kullanilan\yeni.txt", 10);

        var r = Clean(t, m);

        Assert.True(File.Exists(added));
        Assert.True(File.Exists(used));
        Assert.False(File.Exists(unused));
        Assert.Equal((1, 0), (r.DeletedItems, r.FailedItems));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*.tmp")]
    public void File_changed_after_the_scan_is_kept(string? pattern)
    {
        using var t = new TempDir();
        var file = OldFile(t, @"temp\a.tmp");
        var m = Measure(Path.Combine(t.Path, "temp"), pattern is null ? null : [pattern]);
        Assert.Single(m.Items);
        File.SetLastWriteTime(file, DateTime.Now);

        Clean(t, m);
        Assert.True(File.Exists(file));
    }

    [Theory]
    [InlineData(DeleteMode.Permanent)]
    [InlineData(DeleteMode.Quarantine)]
    public void Protected_path_is_refused_even_without_the_ui(DeleteMode mode)
    {
        using var t = new TempDir();
        var original = DeletionLog.FilePath;
        DeletionLog.FilePath = Path.Combine(t.Path, "log.jsonl");
        try
        {
            var file = t.File(@"TrashPanda.Karantina\0123456789ab\a.txt", 10);
            var r = Cleaner.DeletePath(file, 10, isDirectory: false, mode, "Test");
            Assert.True(File.Exists(file));
            Assert.Equal((0, 1), (r.DeletedItems, r.FailedItems));
        }
        finally { DeletionLog.FilePath = original; }
    }

    [Fact]
    public void Duplicate_finder_skips_excluded_folders()
    {
        using var t = new TempDir();
        t.File("a.bin", 1000);
        t.File(@"haric\alt\a.bin", 1000);
        try
        {
            ScanExclusions.Set([Path.Combine(t.Path, "haric")]);
            Assert.Empty(DuplicateFinder.Find(new DuplicateOptions { Roots = [t.Path], MinSize = 1, ExcludeSystem = false },
                new DuplicateProgress(), CancellationToken.None));
        }
        finally { ScanExclusions.Set([]); }
    }
}
