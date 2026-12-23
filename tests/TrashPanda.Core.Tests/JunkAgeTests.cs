using TrashPanda.Core.Junk;

namespace TrashPanda.Core.Tests;

public class JunkAgeTests
{
    private static readonly DateTime Old = DateTime.Now.AddDays(-10);

    private static List<string> Collect(TempDir t) => JunkScanner.Measure(new JunkCategory
    {
        Id = "test", Group = "test", Name = "test", Description = "",
        Targets = [new JunkTarget(t.Path) { MinAgeDays = 1 }],
    }, CancellationToken.None).Items.Select(i => Path.GetFileName(i.Path)).ToList();

    private static void AgeFolders(TempDir t)
    {
        foreach (var d in Directory.GetDirectories(t.Path, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
            Directory.SetLastWriteTime(d, Old);
    }

    [Fact]
    public void Old_folder_with_a_recent_file_deep_inside_is_kept()
    {
        using var t = new TempDir();
        t.File(@"kullanimda\alt\derin\yeni.log", 10);
        File.SetLastWriteTime(t.File(@"eski\alt\eski.log", 10), Old);
        AgeFolders(t);

        Assert.Equal(["eski"], Collect(t));
    }

    [Fact]
    public void Recently_created_folder_with_old_files_is_kept()
    {
        // Arşivden açılan dosyalar eski tarihlerini korur; klasörün kendisi yenidir.
        using var t = new TempDir();
        File.SetLastWriteTime(t.File(@"yeni-acilmis\alt\eski.dll", 10), Old);
        Directory.SetLastWriteTime(Path.Combine(t.Path, "yeni-acilmis"), Old);

        Assert.Empty(Collect(t));
    }
}
