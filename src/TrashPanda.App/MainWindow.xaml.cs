using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using TrashPanda.App.Controls;
using TrashPanda.App.ViewModels;
using TrashPanda.Core.Scanning;
using Wpf.Ui.Controls;

namespace TrashPanda.App;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _vm;
    private readonly DispatcherTimer _drivesChanged = new() { Interval = TimeSpan.FromSeconds(1) };

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm = new MainViewModel();
        _vm.Tray = new Services.TrayService(this, () => { if (_vm.ScanCommand.CanExecute(null)) _vm.ScanCommand.Execute(null); });
        var s = _vm.Settings.Model;
        _vm.Tray.Apply(s.CloseToTray, s.WatchFreeSpace, s.WatchFreePercent);
        Closed += (_, _) => _vm.Tray.Dispose();
        Loaded += (_, _) => _ = _vm.Tray.CheckFreeSpaceAsync();
        _drivesChanged.Tick += (_, _) =>
        {
            _drivesChanged.Stop();
            _ = _vm.OnDrivesChangedAsync();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(OnWindowMessage);
    }

    /// <summary>USB disk takılınca ya da çıkarılınca Windows açık pencerelere haber verir.</summary>
    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_DEVICECHANGE = 0x0219, DBT_DEVICEARRIVAL = 0x8000, DBT_DEVICEREMOVECOMPLETE = 0x8004;
        if (msg == WM_DEVICECHANGE && wParam.ToInt64() is DBT_DEVICEARRIVAL or DBT_DEVICEREMOVECOMPLETE)
        {
            // Bir disk birden çok bölüm için art arda haber gönderir.
            _drivesChanged.Stop();
            _drivesChanged.Start();
        }
        return IntPtr.Zero;
    }

    public Task RequestExitAsync() => _vm.Tray?.RequestExitAsync() ?? Task.CompletedTask;

    /// <summary>Tepsideyse ya da küçültülmüşse geri getirir ve öne alır.</summary>
    public void BringToFront() => _vm.Tray?.Restore();

    /// <summary>Dosya Gezgini menüsünden gelen klasörü tarar.</summary>
    public Task AnalyzeAsync(string path) => _vm.AnalyzeAsync(path);

    private void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e) =>
        _vm.SelectedTreeNode = e.NewValue as TreeNodeViewModel;

    private void Treemap_NodeActivated(object? sender, DirNode node) => _vm.NavigateMap(node);

    private async void Treemap_NodeAction(object? sender, TreemapActionEventArgs e) =>
        await _vm.MapActionAsync(e.Node, e.Action);
}
