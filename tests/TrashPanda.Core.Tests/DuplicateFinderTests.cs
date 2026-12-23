using System.Runtime.InteropServices;
using TrashPanda.Core.Duplicates;

namespace TrashPanda.Core.Tests;

public class DuplicateFinderTests
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string link, string existing, IntPtr security);

    private static List<DuplicateGroup> Find(TempDir t, long minSize = 1) => DuplicateFinder.Find(
        new DuplicateOptions { Roots = [t.Path], MinSize = minSize, ExcludeSystem = false }, new DuplicateProgress(), CancellationToken.None);

    /// <summary>Dosyanın verilen konumundaki tek baytı değiştirir.</summary>
    private static void Change(string file, long offset)
    {
        using var fs = File.OpenWrite(file);
        fs.Position = offset;
        fs.WriteByte(1);
    }

    [Fact]
    public void Identical_files_are_grouped_oldest_first()
    {
        using var t = new TempDir();
        t.File(@"a\yeni.bin", 300_000);
        var old = t.File(@"b\eski.bin", 300_000);
        File.SetLastWriteTime(old, DateTime.Now.AddDays(-5));
        t.File("tek.bin", 299_999);

        var g = Assert.Single(Find(t));
        Assert.Equal(["eski.bin", "yeni.bin"], g.Files.Select(f => f.Name));
        Assert.Equal(300_000, g.WastedBytes);
    }

    [Theory]
    [InlineData(300_000, 0)]
    [InlineData(300_000, 150_000)] // baş ve son aynı, yalnızca ortası farklı
    [InlineData(300_000, 299_999)]
    [InlineData(131_072, 65_536)]
    [InlineData(100_000, 70_000)]
    [InlineData(100, 99)]
    public void Files_differing_in_one_byte_are_not_duplicates(int size, int offset)
    {
        using var t = new TempDir();
        t.File("a.bin", size);
        Change(t.File("b.bin", size), offset);
        Assert.Empty(Find(t));
    }

    [Fact]
    public void Hard_links_are_not_duplicates()
    {
        using var t = new TempDir();
        var a = t.File("a.bin", 1000);
        Assert.True(CreateHardLink(Path.Combine(t.Path, "b.bin"), a, IntPtr.Zero));
        Assert.Empty(Find(t));
    }

    [Fact]
    public void One_file_reached_through_two_roots_is_not_a_duplicate()
    {
        using var t = new TempDir();
        t.File(@"alt\a.bin", 1000);
        Assert.Empty(DuplicateFinder.Find(
            new DuplicateOptions { Roots = [t.Path, Path.Combine(t.Path, "alt")], MinSize = 1, ExcludeSystem = false },
            new DuplicateProgress(), CancellationToken.None));
    }

    [Fact]
    public void Small_files_and_quarantine_are_skipped()
    {
        using var t = new TempDir();
        t.File("a.bin", 10);
        t.File("b.bin", 10);
        t.File("c.bin", 1000);
        t.File(@"TrashPanda.Karantina\0123456789ab\c.bin", 1000);
        Assert.Empty(Find(t, minSize: 100));
    }
}
