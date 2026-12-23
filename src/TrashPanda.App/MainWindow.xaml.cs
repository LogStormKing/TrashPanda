using System.Windows;
using TrashPanda.App.Controls;
using TrashPanda.App.ViewModels;
using TrashPanda.Core.Scanning;
using Wpf.Ui.Controls;

namespace TrashPanda.App;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm = new MainViewModel();
        _vm.Tray = new Services.TrayService(this, () => { if (_vm.ScanCommand.CanExecute(null)) _vm.ScanCommand.Execute(null); });
        var s = _vm.Settings.Model;
        _vm.Tray.Apply(s.CloseToTray, s.WatchFreeSpace, s.WatchFreePercent);
        Closed += (_, _) => _vm.Tray.Dispose();
        Loaded += (_, _) => _vm.Tray.CheckFreeSpace();
    }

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
