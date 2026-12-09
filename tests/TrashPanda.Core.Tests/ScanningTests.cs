using TrashPanda.Core.Drives;
using TrashPanda.Core.Scanning;

namespace TrashPanda.Core.Tests;

[Collection("Global state")]
public class ScanningTests
{
    private static DriveSummary Folder(string path) => new(path, "test", "Klasör", DriveType.Fixed, 1L << 40, 1L << 39);

    [Fact]
    public void Scanner_counts_files_and_sorts_children_by_size()
    {
        using var t = new TempDir();
        t.File(@"a\1.bin", 1000);
        t.File(@"a\2.bin", 2000);
        t.File(@"b\big.mp4", 50_000);

        ScanExclusions.Set([]);
        var r = new DriveScanner(topFileCount: 10).Scan(Folder(t.Path), new ScanProgress(), CancellationToken.None);

        Assert.Equal(53_000, r.Root.Size);
        Assert.Equal(3, r.Root.FileCount);
        Assert.Equal("b", r.Root.Children[0].Name);
        Assert.Equal("big.mp4", r.LargestFiles[0].Name);
    }

    [Fact]
    public void Excluded_folder_is_skipped()
    {
        using var t = new TempDir();
        t.File(@"keep\x.bin", 1000);
        t.File(@"skip\y.bin", 9000);
        try
        {
            ScanExclusions.Set([Path.Combine(t.Path, "skip") + "\\"]);
            var r = new DriveScanner().Scan(Folder(t.Path), new ScanProgress(), CancellationToken.None);

            Assert.Equal(1000, r.Root.Size);
            Assert.DoesNotContain(r.Root.Children, c => c.Name == "skip");
            Assert.True(ScanExclusions.IsUnderExcluded(Path.Combine(t.Path, "skip", "y.bin")));
            Assert.False(ScanExclusions.IsUnderExcluded(Path.Combine(t.Path, "skipper", "y.bin")));
        }
        finally
        {
            ScanExclusions.Set([]);
        }
    }

    [Theory]
    [InlineData(".mp4", "Video")]
    [InlineData(".MP4", "Video")]
    [InlineData(".zip", "Arşiv")]
    [InlineData("", "Uzantısız")]
    public void File_categories(string ext, string category) =>
        Assert.Equal(category, FileTypeCatalog.GetCategory(ext));
}
