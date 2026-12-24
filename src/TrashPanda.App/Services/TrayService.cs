using TrashPanda.Core.Localization;
using System.Windows;
using CommunityToolkit.WinUI.Notifications;
using TrashPanda.Core.Drives;
using TrashPanda.Core.Util;
using WinForms = System.Windows.Forms;

namespace TrashPanda.App.Services;

/// <summary>Sistem tepsisi simgesi ve boş alan izleyicisi.</summary>
public sealed class TrayService : IDisposable
{
    private readonly Window _window;
    private readonly Action _scan;
    private WinForms.NotifyIcon? _icon;
    private readonly System.Windows.Threading.DispatcherTimer _watch;
    private readonly HashSet<string> _warned = new(StringComparer.OrdinalIgnoreCase);
    private bool _exiting;

    public bool CloseToTray { get; set; }
    public bool WatchFreeSpace { get; set; }
    public int WatchFreePercent { get; set; } = 10;

    public TrayService(Window window, Action scan)
    {
        _window = window;
        _scan = scan;
        _window.Closing += (_, e) =>
        {
            if (_exiting) return;
            if (CloseToTray)
            {
                e.Cancel = true;
                _window.Hide();
                Show();
                Balloon(Loc.T("TrashPanda arka planda çalışıyor"), Loc.T("Simgeye çift tıklayarak açabilirsiniz."));
            }
            else if (RunningOperations.Current is not null)
            {
                e.Cancel = true;
                _window.Dispatcher.BeginInvoke(RequestExitAsync); // kapanan pencere soru açamaz
            }
        };
        _watch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _watch.Tick += (_, _) => _ = CheckFreeSpaceAsync();
        _watch.Start();
    }

    public void Apply(bool closeToTray, bool watch, int percent)
    {
        CloseToTray = closeToTray;
        WatchFreeSpace = watch;
        WatchFreePercent = percent;
        if (closeToTray) Show(); else Hide();
    }

    private void Show()
    {
        if (_icon is not null) return;
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add(Loc.T("TrashPanda'yı aç"), null, (_, _) => Restore());
        menu.Items.Add(Loc.T("Tara"), null, (_, _) => { Restore(); _scan(); });
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(Loc.T("Çıkış"), null, (_, _) => _ = RequestExitAsync());

        _icon = new WinForms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Text = "TrashPanda",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => Restore();
    }

    private void Hide()
    {
        if (_icon is null) return;
        _icon.Visible = false;
        _icon.Dispose();
        _icon = null;
    }

    public void Restore()
    {
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <summary>Uygulamayı kapatır; dosyalara dokunan bir işlem sürüyorsa önce sorar.</summary>
    public async Task RequestExitAsync()
    {
        if (RunningOperations.Current is not null) Restore(); // soru gizli pencerenin arkasında kalmasın
        if (await RunningOperations.MayExitAsync(WindowDialogs.Instance)) Exit();
    }

    public void Exit()
    {
        _exiting = true;
        Hide();
        Application.Current.Shutdown();
    }

    private void Balloon(string title, string text)
    {
        try { _icon?.ShowBalloonTip(3000, title, text, WinForms.ToolTipIcon.None); } catch { }
    }

    /// <summary>Sabit sürücülerde boş alan eşiğin altına inerse bir kez bildirim gösterir.</summary>
    public async Task CheckFreeSpaceAsync()
    {
        if (!WatchFreeSpace) return;
        var drives = await Task.Run(() => DriveService.GetDrives());
        foreach (var d in drives.Where(d => d.Type == System.IO.DriveType.Fixed && d.TotalSize > 0))
        {
            double freePct = d.FreeSpace * 100.0 / d.TotalSize;
            if (freePct < WatchFreePercent)
            {
                if (!_warned.Add(d.Letter)) continue;
                try
                {
                    new ToastContentBuilder()
                        .AddText(Loc.F("{0} sürücüsü dolmak üzere", d.Letter))
                        .AddText(Loc.F("Yalnızca {0} boş (%{1:0}). TrashPanda ile yer açabilirsiniz.", SizeFormatter.Format(d.FreeSpace), freePct))
                        .Show();
                }
                catch { }
            }
            else if (freePct > WatchFreePercent + 2)
            {
                _warned.Remove(d.Letter); // eşiğin üstüne çıkınca tekrar uyarabilir
            }
        }
    }

    public void Dispose()
    {
        _watch.Stop();
        Hide();
    }
}
