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

    [Theory]
    [InlineData(@"D:\veri\sunucu.log")] // veritabanı günlüğü olabilir
    [InlineData(@"D:\veri\kayit.dat")]
    [InlineData(@"D:\yedek\arsiv.001")]
    [InlineData(@"D:\yedek\goruntu.bin")]
    public void Generic_extensions_are_not_labelled_as_junk_or_game_data(string path)
    {
        var verdict = KnownItems.Describe(path, false)?.Verdict;
        Assert.NotEqual(Verdict.Deletable, verdict);
        Assert.NotEqual(Verdict.Keep, verdict);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Cargo.toml")]
    [InlineData("pom.xml")]
    public void Target_folder_is_build_output_only_next_to_a_project_file(string? projectFile)
    {
        using var t = new TempDir();
        Directory.CreateDirectory(Path.Combine(t.Path, "target"));
        if (projectFile is not null) t.File(projectFile, 1);
        Assert.Equal(projectFile is not null, KnownItems.Describe(Path.Combine(t.Path, "target"), true) is not null);
    }

    // ------------------------------------------------------------------ Disk sağlığı

    private static PhysicalDiskHealth Evaluate(PhysicalDiskHealth d)
    {
        DiskHealth.Evaluate(d);
        return d;
    }

    [Fact]
    public void Health_badge_text_matches_its_colour()
    {
        var failing = Evaluate(new PhysicalDiskHealth { Health = HealthLevel.Good, HasCounters = true, CriticalWarning = 0x04 });
        Assert.Equal((HealthLevel.Bad, "Sağlıksız"), (failing.Overall, failing.HealthText));

        var worn = Evaluate(new PhysicalDiskHealth { Health = HealthLevel.Good, HasCounters = true, Wear = 75 });
        Assert.Equal((HealthLevel.Warning, "Uyarı"), (worn.Overall, worn.HealthText));

        var fine = Evaluate(new PhysicalDiskHealth { Health = HealthLevel.Good, HasCounters = true, Wear = 5, Temperature = 40 });
        Assert.Equal((HealthLevel.Good, "Sağlıklı"), (fine.Overall, fine.HealthText));
        Assert.Empty(fine.Notes);
    }

    [Theory]
    [InlineData("SSD", 69, HealthLevel.Good)]
    [InlineData("SSD", 70, HealthLevel.Warning)]
    [InlineData("HDD", 55, HealthLevel.Warning)]
    public void Hot_disks_get_a_warning(string media, int celsius, HealthLevel expected) =>
        Assert.Equal(expected, Evaluate(new PhysicalDiskHealth { Health = HealthLevel.Good, HasCounters = true, MediaType = media, Temperature = celsius }).Overall);

    [Theory]
    [InlineData(true, HealthLevel.Good)]
    [InlineData(false, HealthLevel.Unknown)]
    public void Unknown_state_is_only_good_when_the_counters_were_readable(bool hasCounters, HealthLevel expected) =>
        Assert.Equal(expected, Evaluate(new PhysicalDiskHealth { Health = HealthLevel.Unknown, HasCounters = hasCounters }).Overall);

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
