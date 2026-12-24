using TrashPanda.Core.Localization;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.WinUI.Notifications;
using TrashPanda.App.Services;
using TrashPanda.Core.Schedule;
using TrashPanda.Core.Util;

namespace TrashPanda.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandledException;
        base.OnStartup(e);

        var settings = TrashPanda.Core.Settings.AppSettings.Load();
        Loc.Init(settings.Language);

        if (e.Args.Contains(ScheduledScan.Argument))
        {
            // Zamanlanmış görev: pencere açmadan tara, gerekirse bildirim göster, çık.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            await RunBackgroundScanAsync();
            Shutdown();
            return;
        }

        if (e.Args.Contains(SingleInstance.QuitArgument))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(await Task.Run(() => SingleInstance.QuitRunning(TimeSpan.FromSeconds(60))) ? 0 : 1);
            return;
        }

        // Dosya Gezgini: TrashPanda.exe --analyze "D:\Klasör"
        int i = Array.IndexOf(e.Args, ExplorerMenu.Argument);
        var analyze = i >= 0 && i + 1 < e.Args.Length ? PathArgument.Parse(e.Args[i + 1]) : null;

        if (!SingleInstance.TryAcquire(e.Args.Contains(SingleInstance.RestartArgument) ? TimeSpan.FromSeconds(15) : TimeSpan.Zero))
        {
            if (!SingleInstance.Notify(analyze))
                System.Windows.MessageBox.Show(Loc.T("TrashPanda zaten açık. Görev çubuğundan ya da sistem tepsisinden açabilirsiniz."),
                    "TrashPanda", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        AppTheme.Apply(settings.Theme);

        var window = new MainWindow();
        window.Show();
        SingleInstance.Listen(request => Dispatcher.BeginInvoke(async () =>
        {
            if (request.Quit)
            {
                await window.RequestExitAsync();
                return;
            }
            window.BringToFront();
            if (request.AnalyzePath is { } path) await window.AnalyzeAsync(path);
        }));
        _ = Task.Run(() => ScheduledScan.UpgradeTask(Environment.ProcessPath ?? ""));

        if (analyze is not null) await window.AnalyzeAsync(analyze);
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
