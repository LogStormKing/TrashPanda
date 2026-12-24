using System.Security.AccessControl;
using TrashPanda.Core.Duplicates;
using TrashPanda.Core.Junk;
using TrashPanda.Core.Programs;
using TrashPanda.Core.Quarantine;
using TrashPanda.Core.Safety;
using TrashPanda.Core.Scanning;

namespace TrashPanda.Core.Tests;

/// <summary>Kullanıcının seçmediği bir şeyin silinmesine yol açan durumlar.</summary>
[Collection("Global state")]
public class DataLossTests
{
    private static readonly DateTime Old = DateTime.Now.AddDays(-10);

    private static JunkMeasurement Measure(string path, int minAgeDays = 1) => JunkScanner.Measure(new JunkCategory
    {
        Id = "test", Group = "test", Name = "test", Description = "",
        Targets = [new JunkTarget(path) { MinAgeDays = minAgeDays }],
    }, CancellationToken.None);

    private static void Age(string root)
    {
        foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) File.SetLastWriteTime(f, Old);
        foreach (var d in Directory.GetDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
            Directory.SetLastWriteTime(d, Old);
    }

    // ------------------------------------------------------------------ Windows'un farklı okuduğu adlar

    [Theory]
    [InlineData("Belgeler.")]
    [InlineData("Belgeler ")]
    public void Name_ending_with_dot_or_space_never_deletes_its_neighbour(string name)
    {
        using var t = new TempDir();
        using var _ = TestFiles.TemporaryLog(t);
        var neighbour = t.File(@"Belgeler\tez.docx", 10);
        TestFiles.RawFile(Path.Combine(t.Path, name), "a.tmp");

        var r = Cleaner.DeletePath($@"{t.Path}\{name}", 10, isDirectory: true, DeleteMode.Permanent, "Test");

        Assert.True(File.Exists(neighbour));
        Assert.Equal((0, 1), (r.DeletedItems, r.FailedItems));
    }

    [Fact]
    public void Folder_named_with_dots_only_never_deletes_its_parent()
    {
        using var t = new TempDir();
        using var _ = TestFiles.TemporaryLog(t);
        var project = t.File(@"Projem\kod.cs", 10);
        TestFiles.RawFile($@"{t.Path}\Projem\...", "a.tmp");

        Cleaner.DeletePath($@"{t.Path}\Projem\...", 10, isDirectory: true, DeleteMode.Permanent, "Test");
        Assert.True(File.Exists(project));
    }

    [Fact]
    public void File_inside_a_dotted_folder_never_deletes_the_file_next_door()
    {
        using var t = new TempDir();
        using var _ = TestFiles.TemporaryLog(t);
        var neighbour = t.File(@"Belgeler\a.txt", 10);
        var raw = TestFiles.RawFile($@"{t.Path}\Belgeler.", "a.txt");

        Cleaner.DeletePath(raw, 10, isDirectory: false, DeleteMode.Permanent, "Test");
        Assert.True(File.Exists(neighbour));
    }

    [Fact]
    public void Quarantine_refuses_a_name_that_windows_reads_differently()
    {
        using var t = new TempDir();
        var neighbour = t.File(@"Belgeler\tez.docx", 10);
        TestFiles.RawFile($@"{t.Path}\Belgeler.", "a.tmp");
        var vault = new QuarantineVault(Path.Combine(t.Path, "karantina"), autoDelete: true);

        Assert.False(vault.Move($@"{t.Path}\Belgeler.", 10, "Test"));
        Assert.True(File.Exists(neighbour));
    }

    [Fact]
    public void Junk_scan_does_not_list_a_name_that_windows_reads_differently()
    {
        using var t = new TempDir();
        TestFiles.RawFile($@"{t.Path}\temp\Belgeler.", "a.tmp");
        Assert.DoesNotContain(Measure(Path.Combine(t.Path, "temp"), minAgeDays: 0).Items, i => i.Path.EndsWith('.'));
    }

    [Fact]
    public void Empty_folder_cleanup_does_not_delete_the_neighbour()
    {
        using var t = new TempDir();
        var neighbour = Directory.CreateDirectory(Path.Combine(t.Path, "Bos")).FullName;
        Directory.CreateDirectory($@"\\?\{t.Path}\Bos.");

        Assert.False(EmptyFolderFinder.DeleteIfStillEmpty(neighbour + "."));
        Assert.True(Directory.Exists(neighbour));
    }

    // ------------------------------------------------------------------ Çöp temizliği ve koruma

    [Fact]
    public void Cleaning_never_touches_a_protected_item_even_if_it_is_listed()
    {
        using var t = new TempDir();
        using var _ = TestFiles.TemporaryLog(t);
        var file = t.File(@"TrashPanda.Karantina\0123456789ab\a.txt", 10);
        var m = Measure(Path.Combine(t.Path, "yok"));
        m.Items.Add(new JunkItem(file, 10, 1, false, 0));

        var r = Cleaner.Clean([m], DeleteMode.Permanent, null, CancellationToken.None);
        Assert.True(File.Exists(file));
        Assert.Equal((0, 1), (r.DeletedItems, r.FailedItems));
    }

    [Fact]
    public void Folder_with_an_unreadable_subfolder_is_kept_and_reported()
    {
        using var t = new TempDir();
        t.File(@"temp\kullanimda\kilitli\yeni.log", 10);
        t.File(@"temp\eski\a.log", 10);
        Age(Path.Combine(t.Path, "temp"));
        File.SetLastWriteTime(Path.Combine(t.Path, @"temp\kullanimda\kilitli\yeni.log"), DateTime.Now);

        using (TestFiles.Deny(Path.Combine(t.Path, @"temp\kullanimda\kilitli"), FileSystemRights.ListDirectory))
        {
            var m = Measure(Path.Combine(t.Path, "temp"));
            Assert.Equal(["eski"], m.Items.Select(i => Path.GetFileName(i.Path)));
            Assert.True(m.HadAccessDenied);
        }
    }

    [Fact]
    public void Folder_that_became_unreadable_after_the_scan_is_kept()
    {
        using var t = new TempDir();
        using var _ = TestFiles.TemporaryLog(t);
        var file = t.File(@"temp\klasor\alt\a.log", 10);
        Age(Path.Combine(t.Path, "temp"));
        var m = Measure(Path.Combine(t.Path, "temp"));
        Assert.Single(m.Items);

        using (TestFiles.Deny(Path.GetDirectoryName(file)!, FileSystemRights.ListDirectory))
            Assert.Equal(1, Cleaner.Clean([m], DeleteMode.Permanent, null, CancellationToken.None).SkippedItems);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Unreadable_junk_folder_is_reported()
    {
        using var t = new TempDir();
        t.File(@"temp\a.log", 10);
        using (TestFiles.Deny(Path.Combine(t.Path, "temp"), FileSystemRights.ListDirectory))
            Assert.True(Measure(Path.Combine(t.Path, "temp")).HadAccessDenied);
    }

    // ------------------------------------------------------------------ Hariç tutulan klasörler

    [Fact]
    public void Junk_scan_leaves_excluded_folders_alone()
    {
        using var t = new TempDir();
        t.File(@"temp\haric\a.log", 10);
        t.File(@"temp\ustu\haric\b.log", 10);
        t.File(@"temp\serbest\c.log", 10);
        Age(Path.Combine(t.Path, "temp"));
        try
        {
            ScanExclusions.Set([Path.Combine(t.Path, @"temp\haric"), Path.Combine(t.Path, @"temp\ustu\haric")]);
            Assert.Equal(["serbest"], Measure(Path.Combine(t.Path, "temp")).Items.Select(i => Path.GetFileName(i.Path)));

            ScanExclusions.Set([t.Path]);
            Assert.Empty(Measure(Path.Combine(t.Path, "temp")).Items);
        }
        finally { ScanExclusions.Set([]); }
    }

    [Fact]
    public void Folder_excluded_after_the_scan_is_not_cleaned()
    {
        using var t = new TempDir();
        using var _ = TestFiles.TemporaryLog(t);
        var file = t.File(@"temp\ustu\haric\b.log", 10);
        Age(Path.Combine(t.Path, "temp"));
        var m = Measure(Path.Combine(t.Path, "temp"));
        try
        {
            ScanExclusions.Set([Path.GetDirectoryName(file)!]);
            Assert.Equal(1, Cleaner.Clean([m], DeleteMode.Permanent, null, CancellationToken.None).SkippedItems);
            Assert.True(File.Exists(file));
        }
        finally { ScanExclusions.Set([]); }
    }

    // ------------------------------------------------------------------ Açılan alan

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Item_that_is_already_gone_is_not_counted(bool isDirectory)
    {
        using var t = new TempDir();
        using var _ = TestFiles.TemporaryLog(t);
        var r = Cleaner.DeletePath(Path.Combine(t.Path, "yok"), 5L << 30, isDirectory, DeleteMode.Permanent, "Test");
        Assert.Equal((0, 0, 0), (r.DeletedItems, r.FailedItems, r.FreedBytes));
    }

    [Fact]
    public void Deleting_one_hard_link_frees_nothing()
    {
        using var t = new TempDir();
        using var _ = TestFiles.TemporaryLog(t);
        var file = t.File("a.bin", 100_000);
        TestFiles.HardLink(Path.Combine(t.Path, "b.bin"), file);

        var r = Cleaner.DeletePath(file, 100_000, isDirectory: false, DeleteMode.Permanent, "Test");
        Assert.Equal((1, 0), (r.DeletedItems, r.FreedBytes));
    }

    [Fact]
    public void Folder_only_frees_files_that_have_no_link_elsewhere()
    {
        using var t = new TempDir();
        using var _ = TestFiles.TemporaryLog(t);
        TestFiles.HardLink(Path.Combine(t.Path, "disarida.bin"), t.File(@"paket\ortak.bin", 100_000));
        TestFiles.HardLink(Path.Combine(t.Path, @"paket\ikinci.bin"), t.File(@"paket\birinci.bin", 1000));
        t.File(@"paket\kendi.bin", 500);

        // birinci ve ikinci aynı dosyadır: klasör silinince bir kez yer açar.
        var r = Cleaner.DeletePath(Path.Combine(t.Path, "paket"), 102_500, isDirectory: true, DeleteMode.Permanent, "Test");
        Assert.Equal((1, 1500), (r.DeletedItems, r.FreedBytes));
    }

    // ------------------------------------------------------------------ Yarım kalan karantina silmesi

    [Fact]
    public void Item_with_a_locked_file_stays_complete_in_the_quarantine()
    {
        using var t = new TempDir();
        foreach (var i in Enumerable.Range(1, 3)) t.File($@"foto\{i}.jpg", 10);
        var vault = new QuarantineVault(Path.Combine(t.Path, "karantina"), autoDelete: true);
        Assert.True(vault.Move(Path.Combine(t.Path, "foto"), 30, "Test"));
        var entry = Assert.Single(vault.GetAll());

        using (new FileStream(Path.Combine(entry.StoredPath, "3.jpg"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(vault.Purge(entry));

        Assert.Null(vault.Restore(entry));
        Assert.Equal(3, Directory.GetFiles(Path.Combine(t.Path, "foto")).Length);
    }

    // ------------------------------------------------------------------ Kopya bulucu

    [Theory]
    [InlineData(@"proje\.git\objects\pack")]
    [InlineData(@"proje\node_modules\paket")]
    [InlineData(@"SteamLibrary\steamapps\common\Oyun")]
    [InlineData(@"XboxGames\Oyun\Content")]
    [InlineData(@"Epic Games\Oyun")]
    public void Duplicate_search_skips_repositories_and_game_libraries(string folder)
    {
        using var t = new TempDir();
        t.File($@"{folder}\a.bin", 1000);
        t.File($@"{folder}\b.bin", 1000);
        List<DuplicateGroup> Find(bool exclude) => DuplicateFinder.Find(
            new DuplicateOptions { Roots = [t.Path], MinSize = 1, ExcludeSystem = exclude }, new DuplicateProgress(), CancellationToken.None);

        Assert.Empty(Find(exclude: true));
        Assert.Single(Find(exclude: false));
    }

    // ------------------------------------------------------------------ Korumayı dolaşan yollar

    [Fact]
    public void Protection_follows_junctions_but_the_link_itself_can_be_deleted()
    {
        using var t = new TempDir();
        var link = Path.Combine(t.Path, "win");
        TestFiles.Junction(link, Environment.GetFolderPath(Environment.SpecialFolder.Windows));

        Assert.NotNull(SafetyGuard.GetProtectionReason(Path.Combine(link, @"System32\kernel32.dll")));
        Assert.NotNull(SafetyGuard.GetProtectionReason(Path.Combine(link, "System32")));
        Assert.Null(SafetyGuard.GetProtectionReason(link));
    }
}
