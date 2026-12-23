using TrashPanda.Core.Health;
using TrashPanda.Core.History;
using TrashPanda.Core.Knowledge;
using TrashPanda.Core.Util;

namespace TrashPanda.Core.Tests;

public class HistoryAndKnowledgeTests
{
    private static ScanSnapshot Snap(DateTime at, long free, params (string Path, long Size)[] folders)
    {
        var d = new DriveSnapshot { Root = @"C:\", Name = "Yerel disk (C:)", TotalSize = 1000L << 30, FreeSpace = free };
        foreach (var (p, s) in folders) d.Folders[p] = s;
        return new ScanSnapshot { TakenAt = at, Drives = [d] };
    }

    [Fact]
    public void Compare_finds_grown_and_shrunk_folders()
    {
        const long GB = 1L << 30;
        var older = Snap(DateTime.Now.AddDays(-7), 300 * GB, (@"C:\Games", 100 * GB), (@"C:\Temp", 20 * GB));
        var newer = Snap(DateTime.Now, 230 * GB, (@"C:\Games", 190 * GB), (@"C:\Temp", 0));

        var c = Assert.Single(ScanHistory.Compare(older, newer));
        Assert.Equal(70 * GB, c.UsedDelta);
        Assert.Contains(c.Grown, g => g.Path == @"C:\Games" && g.Delta == 90 * GB);
        Assert.Contains(c.Shrunk, g => g.Path == @"C:\Temp");
    }

    [Theory]
    [InlineData(@"C:\hiberfil.sys", false, Verdict.Keep)]
    [InlineData(@"C:\Windows.old", true, Verdict.Caution)]
    [InlineData(@"C:\$Recycle.Bin", true, Verdict.Deletable)]
    [InlineData(@"C:\$MFT", false, Verdict.Keep)]
    [InlineData(@"C:\$WinREAgent", true, Verdict.Keep)]
    [InlineData(@"D:\TrashPanda.Karantina", true, Verdict.Keep)]
    public void Known_items(string path, bool isDir, Verdict verdict) =>
        Assert.Equal(verdict, KnownItems.Describe(path, isDir)?.Verdict);

    [Fact]
    public void Size_formatting_uses_turkish_decimal_comma()
    {
        Assert.Equal("1,50 GB", SizeFormatter.Format(1536L << 20));
        Assert.Equal("0 B", SizeFormatter.Format(0));
    }

    [Fact]
    public void Nvme_critical_warning_bits_are_described()
    {
        Assert.Empty(NvmeSmart.DescribeWarning(0));
        Assert.Equal(2, NvmeSmart.DescribeWarning(0x01 | 0x08).Count());
    }
}
