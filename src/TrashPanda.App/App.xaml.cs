using TrashPanda.Core.Localization;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.WinUI.Notifications;
using TrashPanda.Core.Schedule;

namespace TrashPanda.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandledException;
        base.OnStartup(e);

        if (e.Args.Contains(ScheduledScan.Argument))
        {
            // Zamanlanmış görev: pencere açmadan tara, gerekirse bildirim göster, çık.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            await RunBackgroundScanAsync();
            Shutdown();
            return;
        }

        var settings = TrashPanda.Core.Settings.AppSettings.Load();
        TrashPanda.Core.Localization.Loc.Init(settings.Language);
        Services.AppTheme.Apply(settings.Theme);

        var window = new MainWindow();
        window.Show();

        // Dosya Gezgini: TrashPanda.exe --analyze "D:\Klasör"
        int i = Array.IndexOf(e.Args, Services.ExplorerMenu.Argument);
        if (i >= 0 && i + 1 < e.Args.Length)
            await window.AnalyzeAsync(e.Args[i + 1]);
    }

    private static async Task RunBackgroundScanAsync()
    {
        try
        {
            var settings = ScheduledScan.Load();
            var result = await Task.Run(() => ScheduledScan.Run(settings, CancellationToken.None));
            if (result.Alerts.Count > 0)
            {
                new ToastContentBuilder()
                    .AddText(Loc.T("TrashPanda: disk durumu"))
                    .AddText(string.Join("\n", result.Alerts.Take(3)))
                    .AddButton(new ToastButton().SetContent(Loc.T("TrashPanda'yı aç")).AddArgument("open"))
                    .Show();
                // Bildirimin gönderilmesi için kısa bir süre bekle.
                await Task.Delay(1500);
            }
        }
        catch
        {
            // Arka plan taraması sessizce başarısız olur; sonraki çalışmada tekrar dener.
        }
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        System.Windows.MessageBox.Show(
            Loc.T("Beklenmeyen bir hata oluştu:\n\n") + e.Exception.Message,
            "TrashPanda", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
