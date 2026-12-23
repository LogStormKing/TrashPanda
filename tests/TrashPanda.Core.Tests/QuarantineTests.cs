using System.Diagnostics;
using System.Text.Json;
using TrashPanda.Core.Quarantine;

namespace TrashPanda.Core.Tests;

public class QuarantineTests
{
    private const string Id = "0123456789ab";

    private static string RootOf(TempDir t) => Path.Combine(t.Path, "karantina");
    private static QuarantineVault Open(TempDir t, bool autoDelete = true) => new(RootOf(t), autoDelete);

    private static void WriteRecord(TempDir t, string fileId, string id, string original, string? stored = null, DateTime? at = null)
    {
        Directory.CreateDirectory(RootOf(t));
        File.WriteAllText(Path.Combine(RootOf(t), fileId + ".json"), JsonSerializer.Serialize(new
        {
            Id = id, OriginalPath = original, StoredPath = stored, Size = 10, QuarantinedAt = at ?? DateTime.Now.AddDays(-100),
        }));
    }

    private static void Junction(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true })!;
        p.WaitForExit();
        Assert.True(Directory.Exists(link), "junction oluşturulamadı");
    }

    // ---------------------------------------------------------------- Sahte kayıtlar

    [Fact]
    public void Forged_stored_path_cannot_delete_outside_file()
    {
        using var t = new TempDir();
        var outside = t.File(@"belgeler\tez.docx", 10);
        t.File($@"karantina\{Id}\tez.docx", 10);
        WriteRecord(t, Id, Id, outside, stored: outside);

        var vault = Open(t);
        Assert.True(vault.Purge(Assert.Single(vault.GetAll())));

        Assert.True(File.Exists(outside));
        Assert.False(File.Exists(Path.Combine(RootOf(t), Id, "tez.docx")));
    }

    [Fact]
    public void Forged_legacy_manifest_cannot_delete_outside_file()
    {
        using var t = new TempDir();
        var outside = t.File(@"belgeler\tez.docx", 10);
        Directory.CreateDirectory(RootOf(t));
        File.WriteAllText(Path.Combine(RootOf(t), "manifest.json"), JsonSerializer.Serialize(new[]
        {
            new { Id, OriginalPath = outside, StoredPath = outside, QuarantinedAt = DateTime.Now.AddDays(-100) },
            new { Id = @"..\belgeler", OriginalPath = outside, StoredPath = outside, QuarantinedAt = DateTime.Now.AddDays(-100) },
        }));

        var vault = Open(t);
        Assert.Empty(vault.GetAll());
        vault.PurgeExpired(DateTime.Now);
        Assert.True(File.Exists(outside));
    }

    [Theory]
    [InlineData(@"..\belgeler", @"C:\x\tez.docx")]
    [InlineData("0123456789AB", @"C:\x\tez.docx")]
    [InlineData(Id, @"C:\x\..")]
    [InlineData(Id, @"C:\x\...")]
    [InlineData(Id, @"C:\x\..\tez.docx")]
    [InlineData(Id, @"C:\x\tez.docx:akis")]
    [InlineData(Id, @"C:\")]
    [InlineData(Id, "tez.docx")]
    [InlineData(Id, "")]
    public void Invalid_record_is_never_trusted(string id, string original)
    {
        using var t = new TempDir();
        var outside = t.File(@"belgeler\tez.docx", 10);
        t.File($@"karantina\{Id}\tez.docx", 10);
        WriteRecord(t, Id, id, original);

        var vault = Open(t);
        // Öğe kaybolmaz: kayıtsız olarak listelenir ve otomatik silinmez.
        Assert.True(Assert.Single(vault.GetAll()).IsOrphan);
        Assert.Equal(0, vault.PurgeExpired(DateTime.Now));
        Assert.True(File.Exists(outside));
        Assert.True(File.Exists(Path.Combine(RootOf(t), Id, "tez.docx")));
    }

    [Fact]
    public void Original_path_is_kept_on_the_quarantine_drive()
    {
        using var t = new TempDir();
        t.File($@"karantina\{Id}\a.exe", 10);
        WriteRecord(t, Id, Id, @"Q:\klasör\a.exe");

        var entry = Assert.Single(Open(t).GetAll());
        Assert.Equal(Path.Join(Path.GetPathRoot(t.Path), @"klasör\a.exe"), entry.OriginalPath);
    }

    // ---------------------------------------------------------------- Junction

    [Fact]
    public void Container_replaced_by_junction_is_rejected()
    {
        using var t = new TempDir();
        var file = t.File(@"kaynak\a.txt", 10);
        var outside = t.File(@"belgeler\a.txt", 10);
        var vault = Open(t);
        Assert.True(vault.Move(file, 10, "test"));
        var entry = Assert.Single(vault.GetAll());

        var container = Path.GetDirectoryName(entry.StoredPath)!;
        Directory.Delete(container, recursive: true);
        Junction(container, Path.GetDirectoryName(outside)!);

        Assert.False(vault.Purge(entry));
        Assert.NotNull(vault.Restore(entry));
        Assert.True(File.Exists(outside));
        Assert.Empty(Open(t).GetAll());
    }

    [Fact]
    public void Root_that_is_a_junction_is_rejected()
    {
        using var t = new TempDir();
        var outside = t.File($@"baska\{Id}\a.txt", 10);
        var file = t.File(@"kaynak\a.txt", 10);
        Junction(RootOf(t), Path.Combine(t.Path, "baska"));

        var vault = Open(t);
        Assert.Empty(vault.GetAll());
        Assert.False(vault.Move(file, 10, "test"));
        Assert.True(File.Exists(file));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void Purging_folder_with_inner_junction_keeps_the_target()
    {
        using var t = new TempDir();
        var outside = t.File(@"belgeler\a.txt", 10);
        t.File(@"kaynak\b.txt", 10);
        Junction(Path.Combine(t.Path, @"kaynak\baglanti"), Path.GetDirectoryName(outside)!);

        var vault = Open(t);
        Assert.True(vault.Move(Path.Combine(t.Path, "kaynak"), 10, "test"));
        Assert.True(vault.Purge(Assert.Single(vault.GetAll())));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void Folder_with_read_only_file_can_be_purged()
    {
        using var t = new TempDir();
        File.SetAttributes(t.File(@"kaynak\.git\pack.idx", 10), FileAttributes.ReadOnly);
        var vault = Open(t);
        Assert.True(vault.Move(Path.Combine(t.Path, "kaynak"), 10, "test"));
        Assert.True(vault.Purge(Assert.Single(vault.GetAll())));
        Assert.Empty(Directory.EnumerateFileSystemEntries(RootOf(t)));
    }

    // ---------------------------------------------------------------- Taşıma, geri yükleme, kayıt düzeni

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Item_survives_restart_and_can_be_restored(bool directory)
    {
        using var t = new TempDir();
        var file = t.File(@"kaynak\a.txt", 10);
        var item = directory ? Path.GetDirectoryName(file)! : file;

        Assert.True(Open(t).Move(item, 10, "test"));
        Assert.False(File.Exists(file));

        var vault = Open(t);
        var entry = Assert.Single(vault.GetAll());
        Assert.Equal(item, entry.OriginalPath);
        Assert.Equal(directory, entry.IsDirectory);
        Assert.Null(vault.Restore(entry));
        Assert.True(File.Exists(file));
        Assert.Empty(vault.GetAll());
        Assert.Empty(Directory.EnumerateFileSystemEntries(RootOf(t)));
    }

    [Fact]
    public void Restore_does_not_overwrite_existing_file()
    {
        using var t = new TempDir();
        var file = t.File("a.txt", 10);
        var vault = Open(t);
        Assert.True(vault.Move(file, 10, "test"));
        t.File("a.txt", 99);

        var entry = Assert.Single(vault.GetAll());
        Assert.NotNull(vault.Restore(entry));
        Assert.Equal(99, new FileInfo(file).Length);
        Assert.True(File.Exists(entry.StoredPath));
    }

    [Fact]
    public void Failed_move_leaves_the_file_and_no_record()
    {
        using var t = new TempDir();
        var file = t.File("a.txt", 10);
        var vault = Open(t);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(vault.Move(file, 10, "test"));

        Assert.True(File.Exists(file));
        Assert.Empty(vault.GetAll());
        Assert.Empty(Directory.EnumerateFileSystemEntries(RootOf(t)));
    }

    [Fact]
    public void File_is_not_moved_when_the_record_cannot_be_written()
    {
        using var t = new TempDir();
        var file = t.File("a.txt", 10);
        t.File("karantina", 1); // kökün yerinde dosya var: hiçbir şey yazılamaz
        Assert.False(Open(t).Move(file, 10, "test"));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Item_without_or_with_corrupt_record_is_listed_but_not_auto_deleted()
    {
        using var t = new TempDir();
        t.File(@"karantina\aaaaaaaaaaaa\kayitsiz.txt", 10);
        t.File(@"karantina\bbbbbbbbbbbb\bozuk.txt", 20);
        File.WriteAllText(Path.Combine(RootOf(t), "bbbbbbbbbbbb.json"), "{ yarım");

        var vault = Open(t);
        var all = vault.GetAll().OrderBy(e => e.Size).ToList();
        Assert.Equal(["kayitsiz.txt", "bozuk.txt"], all.Select(e => e.Name));
        Assert.All(all, e => Assert.True(e.IsOrphan));
        Assert.All(all, e => Assert.False(e.AutoDeletes));
        Assert.Equal(0, vault.PurgeExpired(DateTime.Now.AddYears(1)));
        Assert.NotNull(vault.Restore(all[0])); // eski konumu bilinmiyor
        Assert.True(vault.Purge(all[0]));      // kullanıcı isterse silebilir
        Assert.Single(vault.GetAll());
    }

    [Fact]
    public void Legacy_manifest_is_migrated()
    {
        using var t = new TempDir();
        var original = Path.Combine(t.Path, "eski.txt");
        var stored = t.File($@"karantina\{Id}\eski.txt", 10);
        File.WriteAllText(Path.Combine(RootOf(t), "manifest.json"), JsonSerializer.Serialize(new[]
        {
            new { Id, OriginalPath = original, StoredPath = stored, Size = 10, QuarantinedAt = DateTime.Now, Source = "test" },
        }));

        Assert.Equal(original, Assert.Single(Open(t).GetAll()).OriginalPath);
        Assert.False(File.Exists(Path.Combine(RootOf(t), "manifest.json")));

        var vault = Open(t); // ikinci açılış: artık yeni kayıttan okunur
        Assert.Null(vault.Restore(Assert.Single(vault.GetAll())));
        Assert.True(File.Exists(original));
    }

    // ---------------------------------------------------------------- Süresi dolanlar

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Expired_items_are_deleted_only_on_auto_delete_drives(bool autoDelete)
    {
        using var t = new TempDir();
        var stored = t.File($@"karantina\{Id}\a.txt", 10);
        WriteRecord(t, Id, Id, Path.Combine(t.Path, "a.txt"));

        var vault = Open(t, autoDelete);
        Assert.Equal(autoDelete, Assert.Single(vault.GetAll()).AutoDeletes);
        Assert.Equal(autoDelete ? 10 : 0, vault.PurgeExpired(DateTime.Now.AddDays(-7)));
        Assert.Equal(!autoDelete, File.Exists(stored));
    }

    [Fact]
    public void Item_that_has_not_expired_is_kept()
    {
        using var t = new TempDir();
        var vault = Open(t);
        Assert.True(vault.Move(t.File("a.txt", 10), 10, "test"));
        Assert.Equal(0, vault.PurgeExpired(DateTime.Now.AddDays(-7)));
        Assert.Single(vault.GetAll());
    }

    [Fact]
    public void Record_without_a_date_does_not_count_as_expired()
    {
        using var t = new TempDir();
        t.File($@"karantina\{Id}\a.txt", 10);
        WriteRecord(t, Id, Id, Path.Combine(t.Path, "a.txt"), at: default(DateTime));
        Assert.Equal(0, Open(t).PurgeExpired(DateTime.Now.AddDays(-7)));
    }
}
