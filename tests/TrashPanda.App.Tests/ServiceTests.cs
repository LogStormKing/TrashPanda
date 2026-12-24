using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TrashPanda.App.Controls;
using TrashPanda.App.Services;

namespace TrashPanda.App.Tests;

public class ServiceTests
{
    [Fact]
    public async Task Exit_asks_only_while_something_is_running()
    {
        var no = new FakeDialogs(answer: false);
        Assert.True(await RunningOperations.MayExitAsync(no));
        Assert.Empty(no.Asked);

        using (RunningOperations.Begin("Çöp temizleniyor"))
        using (RunningOperations.Begin("Klasör sıkıştırılıyor"))
        {
            Assert.False(await RunningOperations.MayExitAsync(no));
            Assert.Contains("Klasör sıkıştırılıyor", Assert.Single(no.Asked));
            Assert.True(await RunningOperations.MayExitAsync(new FakeDialogs(answer: true)));
        }
        Assert.Null(RunningOperations.Current);
        Assert.True(await RunningOperations.MayExitAsync(no));
    }

    [Fact]
    public void Quit_request_is_not_mistaken_for_a_folder()
    {
        Assert.Equal(new SingleInstance.Request(Quit: true, AnalyzePath: null), SingleInstance.Parse(SingleInstance.QuitMessage));
        Assert.Equal(new SingleInstance.Request(Quit: false, AnalyzePath: @"D:\Klasör"), SingleInstance.Parse(@"D:\Klasör"));
        Assert.Equal(new SingleInstance.Request(Quit: false, AnalyzePath: null), SingleInstance.Parse(""));
        Assert.Contains(SingleInstance.QuitMessage[0], Path.GetInvalidPathChars());
    }

    [Theory]
    [InlineData(true, true, "", true)]
    [InlineData(true, true, "--secure-extraction", false)] // güvenli klasörle yeniden başlatılmış kopya
    [InlineData(false, true, "", false)]
    [InlineData(true, false, "", false)]
    public void Only_an_elevated_single_file_copy_is_restarted(bool admin, bool singleFile, string argument, bool needed) =>
        Assert.Equal(needed, SecureExtraction.IsNeeded(admin, singleFile, ["--analyze", argument]));

    [Fact]
    public void Extraction_folder_is_writable_only_by_administrators()
    {
        var acl = SecureExtraction.AdminsOnly();
        Assert.True(acl.AreAccessRulesProtected); // üst klasörden (Windows\Temp) izin devralmaz
        var allowed = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Select(r => ((SecurityIdentifier)r.IdentityReference)).ToHashSet();
        Assert.Equal([new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)], allowed);
        Assert.Equal(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), acl.GetOwner(typeof(SecurityIdentifier)));
    }

    [Fact]
    public void Chart_labels_are_readable_on_a_light_background() => Ui.Run(() =>
    {
        const int w = 400, h = 160;
        var chart = new UsageChart
        {
            TextBrush = Brushes.Black, MutedBrush = Brushes.Black, GridBrush = Brushes.Black,
            Series = [new UsageSeries("C:", [new(DateTime.Today.AddDays(-1), 50, 100), new(DateTime.Today, 60, 100)])],
        };
        chart.Measure(new Size(w, h));
        chart.Arrange(new Rect(0, 0, w, h));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(chart), null, new Rect(0, 0, w, h));
        }
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        // Açıklama yazısı (renkli karenin sağı) ve eksen yazıları.
        Assert.True(HasDarkPixel(bitmap, new Int32Rect(60, h - 18, 150, 18)), "açıklama yazısı görünmüyor");
        Assert.True(HasDarkPixel(bitmap, new Int32Rect(0, 0, 36, h - 45)), "eksen yazısı görünmüyor");
        return Task.CompletedTask;
    });

    private static bool HasDarkPixel(BitmapSource bitmap, Int32Rect area)
    {
        var pixels = new byte[area.Width * area.Height * 4];
        bitmap.CopyPixels(area, pixels, area.Width * 4, 0);
        for (var i = 0; i < pixels.Length; i += 4)
            if (pixels[i] < 90 && pixels[i + 1] < 90 && pixels[i + 2] < 90) return true;
        return false;
    }
}
