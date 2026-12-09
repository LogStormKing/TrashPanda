using TrashPanda.Core.Junk;
using TrashPanda.Core.Logging;
using TrashPanda.Core.Localization;
using TrashPanda.Core.Settings;

namespace TrashPanda.Core.Tests;

[Collection("Global state")]
public class LogAndSettingsTests
{
    [Fact]
    public void Permanent_delete_is_logged()
    {
        using var t = new TempDir();
        var original = DeletionLog.FilePath;
        DeletionLog.FilePath = Path.Combine(t.Path, "log.jsonl");
        try
        {
            var file = t.File(@"junk\old.tmp", 4096);
            var r = Cleaner.DeletePath(file, 4096, isDirectory: false, DeleteMode.Permanent, "Test");

            Assert.False(File.Exists(file));
            Assert.Equal(1, r.DeletedItems);
            var entry = Assert.Single(DeletionLog.ReadAll());
            Assert.Equal("Test", entry.Source);
            Assert.Equal("Kalıcı", entry.Mode);
            Assert.Equal(4096, entry.Bytes);
            Assert.Equal(file, entry.Path);
        }
        finally
        {
            DeletionLog.FilePath = original;
        }
    }

    [Fact]
    public void Log_is_newest_first_and_ignores_empty_entries()
    {
        using var t = new TempDir();
        var original = DeletionLog.FilePath;
        DeletionLog.FilePath = Path.Combine(t.Path, "log.jsonl");
        try
        {
            DeletionLog.Add(new DeletionEntry { Source = "eski", Items = 1, Time = DateTime.Now.AddDays(-1) });
            DeletionLog.Add(new DeletionEntry { Source = "boş" }); // hiçbir şey silinmedi: yazılmaz
            DeletionLog.Add(new DeletionEntry { Source = "yeni", Items = 2 });

            var all = DeletionLog.ReadAll();
            Assert.Equal(["yeni", "eski"], all.Select(e => e.Source));
        }
        finally
        {
            DeletionLog.FilePath = original;
        }
    }

    [Fact]
    public void Settings_defaults_are_safe()
    {
        var s = new AppSettings();
        Assert.Equal("Dark", s.Theme);
        Assert.Equal("tr", s.Language);
        Assert.Equal(7, s.QuarantineDays);
        Assert.False(s.CloseToTray);
        Assert.Empty(s.ExcludedFolders);
    }

    [Fact]
    public void Turkish_is_the_fallback_language()
    {
        Assert.Equal("Ana sayfa", Loc.T("Ana sayfa"));
        Assert.Equal("3 dosya", Loc.F("{0} dosya", 3));
    }
}
