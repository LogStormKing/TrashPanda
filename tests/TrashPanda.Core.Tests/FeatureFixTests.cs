using System.Diagnostics;
using System.Globalization;
using System.Security.AccessControl;
using System.Xml.Linq;
using TrashPanda.Core.Advice;
using TrashPanda.Core.Drives;
using TrashPanda.Core.Duplicates;
using TrashPanda.Core.History;
using TrashPanda.Core.Junk;
using TrashPanda.Core.Knowledge;
using TrashPanda.Core.Localization;
using TrashPanda.Core.Quarantine;
using TrashPanda.Core.Safety;
using TrashPanda.Core.Scanning;
using TrashPanda.Core.Schedule;
using TrashPanda.Core.Util;

namespace TrashPanda.Core.Tests;

[Collection("Global state")]
public class FeatureFixTests
{
    private const long GB = 1L << 30;

    // ------------------------------------------------------------------ Arama

    [Theory]
    [InlineData("tr-TR")]
    [InlineData("en-US")]
    public void Search_finds_names_in_every_windows_language(string culture)
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            Assert.True(TextSearch.Matches("Intel Graphics", "intel"));
            Assert.True(TextSearch.Matches(@"D:\Foto\IMG_2024.jpg", "img"));
            Assert.True(TextSearch.Matches("iTunes", "ITUNES"));
            Assert.True(TextSearch.Matches("İstanbul gezisi", "istanbul"));
            Assert.True(TextSearch.Matches("Işık", "ışık"));
            Assert.True(TextSearch.Matches("ÇALIŞMA", "çalışma"));
            Assert.True(TextSearch.Matches("her şey", ""));
            Assert.False(TextSearch.Matches("Intel", "amd"));
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    // ------------------------------------------------------------------ Kopya seçimi

    private static DuplicateFile File_(string path, int daysAgo) => new(path, 1000, DateTime.Now.AddDays(-daysAgo));

    [Fact]
    public void Smart_selection_keeps_the_oldest_copy()
    {
        var old = File_(@"D:\Foto\a.jpg", 10);
        var copy = File_(@"D:\Foto\a (1).jpg", 1);
        Assert.Equal([copy], new DuplicateSelection().Suggest([copy, old]));
    }

    [Fact]
    public void Smart_selection_never_picks_files_a_program_manages()
    {
        var mine = File_(@"D:\Foto\a.jpg", 1);
        var mineCopy = File_(@"D:\Yedek\a.jpg", 0);
        DuplicateFile[] managed =
        [
            File_(@"D:\proje\.git\objects\pack\a.pack", 9),
            File_(@"D:\SteamLibrary\steamapps\common\Oyun\a.dll", 9),
            File_(Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "a.dll"), 9),
        ];
        var selection = new DuplicateSelection();

        // Yönetilen kopya en eskisi olsa bile kullanıcının kendi dosyalarından biri de kalır.
        Assert.Equal([mineCopy], selection.Suggest([.. managed, mine, mineCopy]));
        Assert.Empty(selection.Suggest(managed));
        Assert.All(managed, f => Assert.True(selection.ShouldKeep(f)));
        Assert.False(selection.ShouldKeep(mine));
    }

    [Theory]
    [InlineData(@"D:\proje\.git\objects", true, true)]
    [InlineData(@"D:\proje\.git\objects\pack\a.pack", false, true)]
    [InlineData(@"D:\SteamLibrary\steamapps\common\Oyun\veri.bin", false, true)]
    [InlineData(@"D:\proje\src\kod.cs", false, false)]
    [InlineData(@"D:\proje", true, false)]
    public void Keep_warning_also_covers_what_is_inside(string path, bool isDirectory, bool keep) =>
        Assert.Equal(keep, KnownItems.DescribeKeep(path, isDirectory) is not null);

    // ------------------------------------------------------------------ TEMP'in yeri

    public static TheoryData<string> PersonalPlaces => new()
    {
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Tatil"),
        Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32"),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        @"C:\",
        @"C:\Users",
    };

    [Theory]
    [MemberData(nameof(PersonalPlaces))]
    public void Temp_pointing_to_a_personal_or_system_folder_is_refused(string path) =>
        Assert.Equal(TempLocation.Refused, SafetyGuard.CheckTempFolder(path));

    [Fact]
    public void Usual_temp_folders_are_accepted()
    {
        Assert.Equal(TempLocation.Normal, SafetyGuard.CheckTempFolder(Path.GetTempPath()));
        Assert.Equal(TempLocation.Normal, SafetyGuard.CheckTempFolder(Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp")));
        Assert.Equal(TempLocation.Normal, SafetyGuard.CheckTempFolder(@"D:\Temp"));
        Assert.Equal(TempLocation.Unusual, SafetyGuard.CheckTempFolder(@"D:\Resim arşivi"));
    }

    [Fact]
    public void Temp_that_is_a_link_to_a_personal_folder_is_refused()
    {
        using var t = new TempDir();
        TestFiles.Junction(Path.Combine(t.Path, "temp"), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Assert.Equal(TempLocation.Refused, SafetyGuard.CheckTempFolder(Path.Combine(t.Path, "temp")));
    }

    [Fact]
    public void Running_program_never_counts_its_own_files_as_junk()
    {
        // Tek dosyalık exe DLL'lerini geçici klasöre çıkarır; uzun süre açık kalırsa orası "eski" görünür.
        static bool CanClean(string path) => SafetyGuard.CanClean(path, RealPath.Resolve(path), allowDownloads: false);
        var libraries = ((string)AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES")!).Split(';', StringSplitOptions.RemoveEmptyEntries)[0].TrimEnd('\\');
        foreach (var own in new[] { Environment.ProcessPath!, libraries })
        {
            Assert.False(CanClean(own));
            Assert.False(CanClean(Path.GetDirectoryName(own)!));
            Assert.True(CanClean(own + "-eski")); // yanındaki dosyalar (ör. İndirilenler'deki diğerleri) temizlenebilir
        }
        Assert.False(CanClean(Path.Join(libraries, "wpfgfx_cor3.dll")));
    }

    [Fact]
    public void Cleaning_the_temp_category_checks_where_temp_points()
    {
        var category = JunkCatalog.All.Single(c => c.Id == "user-temp");
        var original = Environment.GetEnvironmentVariable("TEMP");
        try
        {
            Environment.SetEnvironmentVariable("TEMP", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
            var refused = JunkScanner.Measure(category, CancellationToken.None);
            Assert.Empty(refused.Items);
            Assert.NotNull(refused.Note);

            Environment.SetEnvironmentVariable("TEMP", @"D:\Resim arşivi-yok");
            var unusual = JunkScanner.Measure(category, CancellationToken.None);
            Assert.Equal(RiskLevel.Caution, unusual.Risk);
            Assert.NotNull(unusual.Note);
        }
        finally { Environment.SetEnvironmentVariable("TEMP", original); }
    }

    [Fact]
    public void Windows_old_warns_about_personal_files()
    {
        var category = JunkCatalog.All.Single(c => c.Id == "windows-old");
        Assert.Contains("Users", category.Description);
        Assert.NotNull(category.Warning);
        Assert.Contains("Users", KnownItems.Describe(@"C:\Windows.old", true)!.Description);
    }

    // ------------------------------------------------------------------ Karantina

    [Fact]
    public void Item_that_was_partly_deleted_is_marked_even_after_a_restart()
    {
        using var t = new TempDir();
        foreach (var i in Enumerable.Range(1, 3)) t.File($@"foto\alt\{i}.jpg", 10);
        t.File(@"foto\korunan\4.jpg", 10);
        var root = Path.Combine(t.Path, "karantina");
        var vault = new QuarantineVault(root, autoDelete: true);
        Assert.True(vault.Move(Path.Combine(t.Path, "foto"), 40, "Test"));
        var entry = Assert.Single(vault.GetAll());

        var folder = Path.Combine(entry.StoredPath, "korunan");
        using (TestFiles.Deny(Path.Combine(folder, "4.jpg"), FileSystemRights.Delete))
        using (TestFiles.Deny(folder, FileSystemRights.DeleteSubdirectoriesAndFiles))
        {
            Assert.False(vault.Purge(entry));
            var reopened = Assert.Single(new QuarantineVault(root, autoDelete: true).GetAll());
            Assert.True(reopened.PartlyPurged);
            Assert.Equal(10, reopened.Size);
            Assert.False(reopened.IsOrphan);
        }
    }

    [Fact]
    public void Purging_a_hard_link_frees_nothing()
    {
        using var t = new TempDir();
        TestFiles.HardLink(Path.Combine(t.Path, "b.bin"), t.File("a.bin", 5000));
        var vault = new QuarantineVault(Path.Combine(t.Path, "karantina"), autoDelete: true);
        Assert.True(vault.Move(Path.Combine(t.Path, "a.bin"), 5000, "Test"));
        Assert.Equal(0, vault.PurgeExpired(DateTime.Now.AddDays(1)));
        Assert.Empty(vault.GetAll());
    }

    [Fact]
    public void Quarantine_on_a_drive_plugged_in_later_is_listed_after_a_refresh()
    {
        using var t = new TempDir();
        var usb = Path.Combine(t.Path, "usb");
        Assert.True(new QuarantineVault(usb, autoDelete: false).Move(t.File("a.txt", 10), 10, "Test"));
        bool? plugged = false;
        var registry = new VaultRegistry(Path.Combine(t.Path, "profil"), _ => false, () => [(usb, plugged)]);
        int Count() => registry.All().Sum(v => v.GetAll().Count);
        Assert.Equal(0, Count());

        plugged = true;
        registry.Refresh();
        Assert.Equal(1, Count());

        plugged = null; // yavaş ağ sürücüsü yanıt vermedi: liste kaybolmaz
        registry.Refresh();
        Assert.Equal(1, Count());

        plugged = false;
        registry.Refresh();
        Assert.Equal(0, Count());
    }

    // ------------------------------------------------------------------ Windows servisleri

    private sealed class FakeServices(List<string> log, bool canStop = true) : IServiceControl
    {
        public bool IsRunning(string name) => name == "calisan";
        public bool Stop(string name) { log.Add("dur " + name); return canStop; }
        public bool Start(string name) { log.Add("başla " + name); return true; }
    }

    private static JunkMeasurement Updates(TempDir t, Func<string?>? blocked = null) => JunkScanner.Measure(new JunkCategory
    {
        Id = "test", Group = "test", Name = "test", Description = "", BlockedReason = blocked,
        StopServices = ["calisan", "duran"], Targets = [new JunkTarget(Path.Combine(t.Path, "indirme"))],
    }, CancellationToken.None);

    [Fact]
    public void Running_service_is_stopped_while_cleaning_and_started_again()
    {
        using var t = new TempDir();
        using var _ = TestFiles.TemporaryLog(t);
        var file = t.File(@"indirme\a.cab", 10);
        var log = new List<string>();
        Cleaner.Clean([Updates(t)], DeleteMode.Permanent, null, CancellationToken.None, new FakeServices(log));
        Assert.Equal(["dur calisan", "başla calisan"], log);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void Nothing_is_deleted_when_the_service_cannot_be_stopped()
    {
        using var t = new TempDir();
        using var _ = TestFiles.TemporaryLog(t);
        var file = t.File(@"indirme\a.cab", 10);
        var log = new List<string>();
        var r = Cleaner.Clean([Updates(t)], DeleteMode.Permanent, null, CancellationToken.None, new FakeServices(log, canStop: false));
        Assert.True(File.Exists(file));
        Assert.Equal(1, r.FailedItems);
        Assert.Equal(["dur calisan", "başla calisan"], log); // yarım durmuş olabilir: yeniden başlatılır
    }

    [Fact]
    public void Blocked_category_is_neither_listed_nor_cleaned()
    {
        using var t = new TempDir();
        using var _ = TestFiles.TemporaryLog(t);
        var file = t.File(@"indirme\a.cab", 10);
        var listed = Updates(t, () => "güncelleme bekliyor");
        Assert.Empty(listed.Items);
        Assert.Equal("güncelleme bekliyor", listed.Note);

        string? reason = null;
        var m = Updates(t, () => reason);
        reason = "sonradan"; // tarama ile temizlik arasında güncelleme başladı
        Assert.Equal(1, Cleaner.Clean([m], DeleteMode.Permanent, null, CancellationToken.None, new FakeServices([])).SkippedItems);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Update_cache_is_cleaned_with_the_update_service_stopped()
    {
        var category = JunkCatalog.All.Single(c => c.Id == "wu-cache");
        Assert.Contains("wuauserv", category.StopServices);
        Assert.NotNull(category.BlockedReason);
    }

    // ------------------------------------------------------------------ Sürücüler

    [Fact]
    public void Network_drives_are_not_touched_when_they_are_switched_off()
    {
        var local = new DriveSummary(@"C:\", "", "NTFS", DriveType.Fixed, 1, 0);
        var list = DriveService.Collect([(DriveType.Fixed, () => local), (DriveType.Network, () => throw new InvalidOperationException("ağ sürücüsüne erişildi"))],
            includeNetwork: false, TimeSpan.FromSeconds(1));
        Assert.Equal([local], list);
    }

    [Fact]
    public void Dead_network_drive_does_not_block_the_list()
    {
        var local = new DriveSummary(@"C:\", "", "NTFS", DriveType.Fixed, 1, 0);
        var sw = Stopwatch.StartNew();
        var list = DriveService.Collect([(DriveType.Network, () => { Thread.Sleep(4000); return local with { RootPath = @"Z:\" }; }), (DriveType.Fixed, () => local)],
            includeNetwork: true, TimeSpan.FromMilliseconds(100));
        Assert.Equal([local], list);
        Assert.True(sw.ElapsedMilliseconds < 2000, $"{sw.ElapsedMilliseconds} ms bekledi");
    }

    // ------------------------------------------------------------------ Öneriler

    private static ScanResult BigGame(string root)
    {
        var top = new DirNode(root, null);
        var riot = new DirNode("Riot Games", top);
        riot.Children = [new DirNode("Oyun", riot) { Size = 60 * GB }];
        riot.Size = 60 * GB;
        top.Children = [riot];
        return new ScanResult
        {
            Drive = new DriveSummary(root, "", "NTFS", DriveType.Fixed, 500 * GB, 10 * GB), Root = top,
            LargestFiles = [], Extensions = [], Duration = TimeSpan.Zero,
        };
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\Oyunlar")]
    public void Moving_is_never_suggested_to_the_same_drive(string scanned)
    {
        var c = new DriveSummary(@"C:\", "", "NTFS", DriveType.Fixed, 500 * GB, 400 * GB);
        var d = new DriveSummary(@"D:\", "", "NTFS", DriveType.Fixed, 500 * GB, 300 * GB);
        Assert.DoesNotContain(Advisor.Analyze([BigGame(scanned)], [c]), s => s.Kind == SuggestionKind.Move);

        var move = Assert.Single(Advisor.Analyze([BigGame(scanned)], [c, d]), s => s.Kind == SuggestionKind.Move);
        Assert.Contains("D:", move.Title);
        Assert.StartsWith("C: sürücüsü", move.Description);
    }

    // ------------------------------------------------------------------ Geçmiş

    [Fact]
    public void File_types_are_stored_the_same_way_in_every_language()
    {
        ScanSnapshot Take() => ScanHistory.CreateSnapshot([new ScanResult
        {
            Drive = new DriveSummary(@"C:\", "", "NTFS", DriveType.Fixed, 500 * GB, 10 * GB), Root = new DirNode(@"C:\", null),
            LargestFiles = [], Extensions = [new ExtensionStat { Extension = ".mp3", Bytes = 5 * GB }, new ExtensionStat { Extension = "", Bytes = GB }], Duration = TimeSpan.Zero,
        }], 0, "Elle");

        try
        {
            Loc.Init("tr");
            var turkish = Take();
            Loc.Init("en");
            var english = Take();
            Assert.Equal(turkish.Drives[0].Types, english.Drives[0].Types);
            Assert.Empty(Assert.Single(ScanHistory.Compare(turkish, english)).TypeChanges);
            Assert.Equal("Audio", FileTypeCatalog.GetCategory(".mp3"));
        }
        finally { Loc.Init("tr"); }
    }

    [Fact]
    public void Old_english_records_are_read_with_the_common_type_names()
    {
        Assert.Equal("Ses", FileTypeCatalog.KeyOf("Audio"));
        Assert.Equal("Ses", FileTypeCatalog.KeyOf("Ses"));
        Assert.Equal("Video", FileTypeCatalog.KeyOf("Video"));
        Assert.Equal("bilinmeyen", FileTypeCatalog.KeyOf("bilinmeyen"));
    }

    [Fact]
    public void Type_changes_are_not_compared_across_different_type_lists()
    {
        ScanSnapshot Snap(int version, string type) => new()
        {
            Version = version, TakenAt = DateTime.Now,
            Drives = [new DriveSnapshot { Root = @"C:\", Types = { [type] = 5 * GB } }],
        };
        // .bin ve .dat 0.1.2'de "Oyun verisi" sayılıyordu: aradaki fark gerçek bir değişiklik değildir.
        Assert.Empty(Assert.Single(ScanHistory.Compare(Snap(1, "Oyun verisi"), Snap(2, "Veri / Kayıt"))).TypeChanges);
        Assert.Equal(2, Assert.Single(ScanHistory.Compare(Snap(2, "Oyun verisi"), Snap(2, "Veri / Kayıt"))).TypeChanges.Count);
    }

    // ------------------------------------------------------------------ Zamanlama

    private static XElement Task_(ScheduleSettings s, DateTime now) => XDocument.Parse(ScheduledScan.BuildTaskXml(s, @"C:\Benim & Klasörüm\TrashPanda.exe", now)).Root!;

    private static string? Value(XElement task, string name) => task.Descendants().SingleOrDefault(e => e.Name.LocalName == name)?.Value;

    [Fact]
    public void Scheduled_scan_also_runs_on_battery_and_after_a_missed_time()
    {
        var task = Task_(new ScheduleSettings { Frequency = 1, DayOfWeek = 6, Hour = 12 }, new DateTime(2026, 1, 5, 9, 0, 0));
        Assert.Equal("true", Value(task, "StartWhenAvailable"));
        Assert.Equal("false", Value(task, "DisallowStartIfOnBatteries"));
        Assert.Equal("false", Value(task, "StopIfGoingOnBatteries"));
        Assert.Equal("LeastPrivilege", Value(task, "RunLevel"));
        Assert.Equal("InteractiveToken", Value(task, "LogonType"));
        Assert.Equal(@"C:\Benim & Klasörüm\TrashPanda.exe", Value(task, "Command")!.Trim('"'));
        Assert.Equal("--background-scan", Value(task, "Arguments"));
        Assert.Contains(task.Descendants(), e => e.Name.LocalName == "Sunday");
    }

    [Fact]
    public void Upgraded_task_keeps_starting_the_same_program()
    {
        var xml = ScheduledScan.BuildTaskXml(new ScheduleSettings(), @"C:\Benim & Klasörüm\TrashPanda.exe", DateTime.Now);
        Assert.Equal(@"C:\Benim & Klasörüm\TrashPanda.exe", ScheduledScan.CommandOf("<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" + xml));
        Assert.Null(ScheduledScan.CommandOf("bozuk"));
    }

    [Theory]
    [InlineData(0, 12, "2026-01-05T12:00:00")] // bugün, saat henüz gelmedi
    [InlineData(0, 8, "2026-01-06T08:00:00")]  // bugünkü saat geçti: hemen değil, yarın başlasın
    public void First_run_is_never_in_the_past(int frequency, int hour, string start) =>
        Assert.Equal(start, Value(Task_(new ScheduleSettings { Frequency = frequency, Hour = hour }, new DateTime(2026, 1, 5, 9, 0, 0)), "StartBoundary"));

    [Theory]
    [InlineData(0, "ScheduleByDay")]
    [InlineData(1, "ScheduleByWeek")]
    [InlineData(2, "ScheduleByMonth")]
    public void Schedule_uses_the_chosen_frequency(int frequency, string element) =>
        Assert.Single(Task_(new ScheduleSettings { Frequency = frequency }, DateTime.Now).Descendants(), e => e.Name.LocalName == element);
}
