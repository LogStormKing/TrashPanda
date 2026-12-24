using System.Globalization;
using System.Security.AccessControl;
using TrashPanda.App.Services;
using TrashPanda.App.ViewModels;
using TrashPanda.Core.Advice;
using TrashPanda.Core.Drives;
using TrashPanda.Core.Duplicates;
using TrashPanda.Core.History;
using TrashPanda.Core.Junk;
using TrashPanda.Core.Localization;
using TrashPanda.Core.Logging;
using TrashPanda.Core.Programs;
using TrashPanda.Core.Quarantine;
using TrashPanda.Core.Scanning;

namespace TrashPanda.App.Tests;

public class ViewModelTests
{
    // ------------------------------------------------------------------ Sıkıştırma

    private static SuggestionViewModel Compression(AdviceViewModel advice)
    {
        var item = new SuggestionViewModel(new Suggestion { Title = "Oyun", Description = "", Kind = SuggestionKind.Compress, Action = SuggestionAction.Compress, Path = @"D:\Oyun" }, advice);
        advice.Items.Add(item);
        return item;
    }

    [Fact]
    public void Running_compression_can_be_stopped() => Ui.Run(async () =>
    {
        CancellationToken token = default;
        var item = Compression(new AdviceViewModel(new FakeDialogs(), async (_, _, ct) =>
        {
            token = ct;
            try { await Task.Delay(5000, ct); } catch (OperationCanceledException) { }
            return new Compressor.Result(false, 0, "durdu");
        }));
        Assert.True(item.ShowAction);
        var running = item.ActCommand.ExecuteAsync(null);
        await Ui.Until(() => item.IsRunning);

        Assert.False(item.ShowAction);
        Assert.True(item.StopCommand.CanExecute(null));
        item.StopCommand.Execute(null);
        Assert.True(token.IsCancellationRequested);
        await running;
        Assert.False(item.IsRunning);
    });

    [Fact]
    public void Failed_compression_does_not_stay_running() => Ui.Run(async () =>
    {
        var item = Compression(new AdviceViewModel(new FakeDialogs(), (_, _, _) => throw new IOException("disk çıkarıldı")));
        await item.ActCommand.ExecuteAsync(null);
        Assert.False(item.IsRunning);
        Assert.Contains("disk çıkarıldı", item.Status);
    });

    // ------------------------------------------------------------------ Çöp

    private static JunkMeasurement Junk(TempDir t, string file, string? warning = null)
    {
        t.File($@"cop\{file}", 100);
        return JunkScanner.Measure(new JunkCategory
        {
            Id = file, Group = "test", Name = file, Description = "", Warning = warning,
            Targets = [new JunkTarget(Path.Combine(t.Path, "cop"))],
        }, CancellationToken.None);
    }

    [Fact]
    public void Suspicious_folder_is_not_selected_and_says_why()
    {
        using var t = new TempDir();
        var m = Junk(t, "a.tmp");
        Assert.True(new JunkCategoryViewModel(m, isAdmin: false).IsSelected);

        m.Risk = RiskLevel.Caution;
        m.Note = "TEMP alışılmadık bir yerde";
        var vm = new JunkCategoryViewModel(m, isAdmin: false);
        Assert.False(vm.IsSelected);
        Assert.Equal(RiskLevel.Caution, vm.Risk);
        Assert.Equal("TEMP alışılmadık bir yerde", vm.Note);
    }

    [Fact]
    public void Cleaning_asks_with_the_warnings_of_the_selected_categories() => Ui.Run(async () =>
    {
        using var t = new TempDir();
        var dialogs = new FakeDialogs(answer: false);
        var junk = new JunkViewModel(false, dialogs);
        junk.Load([Junk(t, "a.tmp", warning: "Users klasörünü önce kontrol edin")]);
        await junk.CleanCommand.ExecuteAsync(null);
        Assert.Contains("Users klasörünü önce kontrol edin", Assert.Single(dialogs.Asked));
        Assert.True(File.Exists(Path.Combine(t.Path, @"cop\a.tmp")));
    });

    [Fact]
    public void Scan_does_not_bring_back_junk_cleaned_meanwhile() => Ui.Run(async () =>
    {
        using var t = new TempDir();
        using var log = TestFiles.TemporaryLog(t);
        var before = Junk(t, "a.tmp");
        var junk = new JunkViewModel(false, new FakeDialogs(), () => [JunkScanner.Measure(before.Category, CancellationToken.None)]) { ModeIndex = 2 };
        junk.Load([before]);
        var version = junk.CleanVersion; // disk taraması başladı

        await junk.CleanCommand.ExecuteAsync(null);
        Assert.Equal(0, junk.TotalBytes);
        var shown = await junk.LoadScannedAsync([before], version);
        Assert.Equal(0, junk.TotalBytes);
        Assert.Equal(0, Assert.Single(shown).TotalBytes);
    });

    // ------------------------------------------------------------------ Silme yöntemi ve onay

    [Fact]
    public void Delete_method_shows_the_days_from_the_settings()
    {
        var original = QuarantineStore.RetentionDays;
        try
        {
            var option = DeleteModeOption.CreateAll()[0];
            var changed = new List<string?>();
            option.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            QuarantineStore.RetentionDays = 30;
            option.Refresh();
            Assert.Contains("30", option.Text);
            Assert.Contains(nameof(option.Text), changed);
        }
        finally { QuarantineStore.RetentionDays = original; }
    }

    [Fact]
    public void Deleting_inside_a_project_history_is_warned_about()
    {
        var inside = DeletePrompt.For(@"D:\proje\.git\objects\pack\a.pack", 10, false, DeleteMode.Quarantine);
        Assert.True(inside.Danger);
        Assert.Contains("⚠", inside.Message);
        Assert.False(DeletePrompt.For(@"D:\proje\a.txt", 10, false, DeleteMode.Quarantine).Danger);
    }

    [Fact]
    public void Deleting_a_folder_that_contains_an_excluded_one_is_warned_about()
    {
        try
        {
            ScanExclusions.Set([@"D:\Arşiv\Aile"]);
            var prompt = DeletePrompt.For(@"D:\Arşiv", 10, true, DeleteMode.Quarantine);
            Assert.True(prompt.Danger);
            Assert.Contains(@"D:\Arşiv\Aile", prompt.Message);
        }
        finally { ScanExclusions.Set([]); }
    }

    // ------------------------------------------------------------------ Kopyalar

    private sealed class FakeHost : IDuplicateHost
    {
        public IReadOnlyList<string> SelectedDriveRoots => [];
        public List<IReadOnlyList<(string Path, long Size)>> Notified { get; } = [];
        public void NotifyDeleted(IReadOnlyList<(string Path, long Size)> files, DeleteMode mode) => Notified.Add(files);
    }

    private static DuplicateFile Copy(string path, int daysAgo) => new(path, 100, File.Exists(path) ? File.GetLastWriteTime(path) : DateTime.Now.AddDays(-daysAgo));

    [Fact]
    public void Smart_selection_skips_project_and_game_files()
    {
        var vm = new DuplicatesViewModel(new FakeHost(), new FakeDialogs());
        vm.Load([new DuplicateGroup { Size = 100, Files = [Copy(@"D:\proje\.git\a.bin", 9), Copy(@"D:\Foto\a.jpg", 5), Copy(@"D:\Yedek\a.jpg", 1)] }]);
        vm.SmartSelectCommand.Execute(null);
        Assert.Equal([@"D:\Yedek\a.jpg"], vm.Groups[0].Files.Where(f => f.IsSelected).Select(f => f.FullPath));
    }

    [Fact]
    public void Selecting_many_copies_updates_the_total_once()
    {
        var vm = new DuplicatesViewModel(new FakeHost(), new FakeDialogs());
        vm.Load(Enumerable.Range(0, 50).Select(i => new DuplicateGroup { Size = 100, Files = [Copy($@"D:\a\{i}", 2), Copy($@"D:\b\{i}", 1)] }).ToList());
        var updates = 0;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.SelectedBytes)) updates++; };
        vm.SmartSelectCommand.Execute(null);
        Assert.Equal(5000, vm.SelectedBytes);
        Assert.Equal(1, updates);
    }

    [Fact]
    public void Deleting_copies_reports_them_together_with_their_full_size() => Ui.Run(async () =>
    {
        using var t = new TempDir();
        using var log = TestFiles.TemporaryLog(t);
        string kept = t.File("a.bin", 100), b = t.File("b.bin", 100), c = t.File("c.bin", 100);
        TestFiles.HardLink(Path.Combine(t.Path, "baska-ad.bin"), b); // silinince yer açmaz ama listeden çıkmalı
        var host = new FakeHost();
        var vm = new DuplicatesViewModel(host, new FakeDialogs()) { ModeIndex = 2 };
        vm.Load([new DuplicateGroup { Size = 100, Files = [Copy(kept, 0), Copy(b, 0), Copy(c, 0)] }]);
        foreach (var f in vm.Groups[0].Files.Skip(1)) f.IsSelected = true;

        await vm.DeleteSelectedCommand.ExecuteAsync(null);
        Assert.True(File.Exists(kept));
        Assert.False(File.Exists(b) || File.Exists(c));
        Assert.Equal([(b, 100L), (c, 100L)], Assert.Single(host.Notified));
        Assert.False(vm.HasGroups);
    });

    [Fact]
    public void Deleting_managed_copies_by_hand_is_warned_about() => Ui.Run(async () =>
    {
        var dialogs = new FakeDialogs(answer: false);
        var vm = new DuplicatesViewModel(new FakeHost(), dialogs);
        vm.Load([new DuplicateGroup { Size = 100, Files = [Copy(@"D:\proje\.git\a.bin", 9), Copy(@"D:\Foto\a.jpg", 5)] }]);
        vm.Groups[0].Files[0].IsSelected = true;
        await vm.DeleteSelectedCommand.ExecuteAsync(null);
        Assert.Contains(@"D:\proje\.git\a.bin", Assert.Single(dialogs.Asked));
    });

    // ------------------------------------------------------------------ Karantina

    [Fact]
    public void Partly_deleted_item_is_marked_and_restoring_it_says_so() => Ui.Run(async () =>
    {
        using var t = new TempDir();
        t.File(@"foto\1.jpg", 10);
        t.File(@"foto\korunan\2.jpg", 10);
        var store = new TestQuarantine(Path.Combine(t.Path, "karantina"));
        Assert.True(store.Vault.Move(Path.Combine(t.Path, "foto"), 20, "Test"));
        var folder = Path.Combine(store.GetAll()[0].StoredPath, "korunan");
        using (TestFiles.Deny(Path.Combine(folder, "2.jpg"), FileSystemRights.Delete))
        using (TestFiles.Deny(folder, FileSystemRights.DeleteSubdirectoriesAndFiles))
            Assert.False(store.Vault.Purge(store.GetAll()[0]));

        var dialogs = new FakeDialogs();
        var vm = new QuarantineViewModel(store, dialogs);
        await vm.ReloadAsync();
        Assert.Contains("kısmen silinmiş", Assert.Single(vm.Items).Name);
        await vm.RestoreAsync([.. vm.Items]);
        Assert.Contains("foto", Assert.Single(dialogs.Shown));
        Assert.False(vm.HasItems);
    });

    [Fact]
    public void Expired_items_are_purged_while_running_but_a_shorter_period_waits_for_the_next_start() => Ui.Run(async () =>
    {
        using var t = new TempDir();
        var original = QuarantineStore.RetentionDays;
        try
        {
            var store = new TestQuarantine(Path.Combine(t.Path, "karantina"));
            var vm = new QuarantineViewModel(store, new FakeDialogs());
            QuarantineStore.RetentionDays = 7;
            await vm.StartupAsync();
            QuarantineStore.RetentionDays = 3;
            await vm.PurgeExpiredAsync();
            QuarantineStore.RetentionDays = 30;
            await vm.PurgeExpiredAsync();
            Assert.Equal([7, 7, 30], store.PurgedWith);
        }
        finally { QuarantineStore.RetentionDays = original; }
    });

    [Fact]
    public void Quarantine_looks_at_the_drives_again_when_one_is_plugged_in() => Ui.Run(async () =>
    {
        using var t = new TempDir();
        var store = new TestQuarantine(Path.Combine(t.Path, "karantina"));
        var vm = new QuarantineViewModel(store, new FakeDialogs());
        await vm.ReloadAsync();
        Assert.Equal(0, store.Refreshes);
        await vm.ReloadAsync(drivesChanged: true);
        Assert.Equal(1, store.Refreshes);
    });

    // ------------------------------------------------------------------ Sürücüler

    [Fact]
    public void Refreshing_drives_keeps_the_scan_results()
    {
        var c = new DriveSummary(@"C:\", "Windows", "NTFS", DriveType.Fixed, 500, 100);
        var usb = new DriveSummary(@"E:\", "USB", "exFAT", DriveType.Removable, 64, 10);
        var folder = new DriveSummary(@"D:\Oyun", "Oyun", MainViewModel.FolderFormat, DriveType.Fixed, 0, 0);
        var drives = new System.Collections.ObjectModel.ObservableCollection<DriveItemViewModel>();
        DriveItemViewModel.Merge(drives, [c, usb]);
        drives.Insert(0, new DriveItemViewModel(folder));
        var first = drives[1];
        first.IsSelected = false;

        DriveItemViewModel.Merge(drives, [c with { FreeSpace = 50 }, usb with { TotalSize = 128 }]);
        Assert.Equal([@"D:\Oyun", @"C:\", @"E:\"], drives.Select(d => d.Summary.RootPath));
        Assert.Same(first, drives[1]);
        Assert.Equal(50, first.Summary.FreeSpace);
        Assert.False(first.IsSelected);
        Assert.Equal(128, drives[2].Summary.TotalSize); // aynı harfe başka bir disk takıldı

        DriveItemViewModel.Merge(drives, [c]);
        Assert.Equal([@"D:\Oyun", @"C:\"], drives.Select(d => d.Summary.RootPath));
    }

    // ------------------------------------------------------------------ Arama, geçmiş, günlük

    [Fact]
    public void Program_search_works_on_a_turkish_windows() => Ui.Run(() =>
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        var vm = new ProgramsViewModel(isAdmin: false);
        vm.Programs.Add(new ProgramRowViewModel(new InstalledProgram { Name = "Intel Graphics", Publisher = "INTEL", Scope = "" }, vm));
        vm.SearchText = "intel";
        Assert.Single(vm.ProgramsView.Cast<object>());
        return Task.CompletedTask;
    });

    [Fact]
    public void Type_changes_are_shown_in_the_chosen_language()
    {
        ScanSnapshot Snap(int day, long bytes) => new()
        {
            Version = 2, TakenAt = new DateTime(2026, 1, day), Trigger = "Elle",
            Drives = [new DriveSnapshot { Root = @"C:\", Name = "C:", Types = { ["Ses"] = bytes } }],
        };
        try
        {
            Loc.Init("en");
            var vm = new HistoryViewModel();
            vm.OlderSnapshot = new SnapshotRow(Snap(1, 0));
            vm.NewerSnapshot = new SnapshotRow(Snap(2, 5L << 30));
            Assert.StartsWith("Audio", Assert.Single(vm.Comparison).TypesText);
        }
        finally { Loc.Init("tr"); }
    }

    [Fact]
    public void Deletion_log_is_read_once_for_many_deletions() => Ui.Run(async () =>
    {
        using var t = new TempDir();
        using var log = TestFiles.TemporaryLog(t);
        var vm = new DeletionLogViewModel();
        await Task.Delay(500);
        var reads = 0;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Rows)) reads++; };
        for (var i = 0; i < 50; i++) DeletionLog.Add(new DeletionEntry { Source = "Test", Items = 1, Bytes = 10 });
        await Ui.Until(() => vm.Rows.Count == 50);
        await Task.Delay(500);
        Assert.Equal(1, reads);
        vm.Dispose();
    });
}
