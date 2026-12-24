using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrashPanda.Core.Drives;
using TrashPanda.Core.Localization;
using TrashPanda.Core.Util;

namespace TrashPanda.App.ViewModels;

public partial class MainViewModel
{
    private ICollectionView? _filesView, _foldersView;

    public ICollectionView LargestFilesView => _filesView ??= CreateView(LargestFiles, o => FileMatches((FileRowViewModel)o));
    public ICollectionView LargestFoldersView => _foldersView ??= CreateView(LargestFolders, o => FolderMatches((FolderRowViewModel)o));

    private static ICollectionView CreateView<T>(ObservableCollection<T> source, Predicate<object> filter)
    {
        var v = new ListCollectionView(source) { Filter = filter };
        return v;
    }

    public ObservableCollection<string> FileCategories { get; } = [Loc.T("Tüm türler")];
    public string[] SizeFilters { get; } = [Loc.T("Her boyut"), "≥ 100 MB", "≥ 1 GB", "≥ 10 GB"];
    public string[] AgeFilters { get; } = [Loc.T("Her tarih"), Loc.T("1 aydır değişmemiş"), Loc.T("6 aydır değişmemiş"), Loc.T("1 yıldır değişmemiş")];

    [ObservableProperty] public partial string FileSearch { get; set; } = "";
    [ObservableProperty] public partial int FileCategoryIndex { get; set; }
    [ObservableProperty] public partial int FileSizeIndex { get; set; }
    [ObservableProperty] public partial int FileAgeIndex { get; set; }
    [ObservableProperty] public partial string FolderSearch { get; set; } = "";
    [ObservableProperty] public partial int FolderSizeIndex { get; set; }
    [ObservableProperty] public partial string FileFilterText { get; set; } = "";
    [ObservableProperty] public partial string FolderFilterText { get; set; } = "";

    partial void OnFileSearchChanged(string value) => RefreshFileFilter();
    partial void OnFileCategoryIndexChanged(int value) => RefreshFileFilter();
    partial void OnFileSizeIndexChanged(int value) => RefreshFileFilter();
    partial void OnFileAgeIndexChanged(int value) => RefreshFileFilter();
    partial void OnFolderSearchChanged(string value) => RefreshFolderFilter();
    partial void OnFolderSizeIndexChanged(int value) => RefreshFolderFilter();

    private static long MinSize(int index) => index switch
    {
        1 => 100L << 20,
        2 => 1L << 30,
        3 => 10L << 30,
        _ => 0,
    };

    private bool FileMatches(FileRowViewModel f)
    {
        if (f.Size < MinSize(FileSizeIndex)) return false;
        if (FileCategoryIndex > 0 && FileCategoryIndex < FileCategories.Count && f.Category != FileCategories[FileCategoryIndex]) return false;
        if (FileAgeIndex > 0)
        {
            var cutoff = DateTime.Now.AddMonths(FileAgeIndex switch { 1 => -1, 2 => -6, _ => -12 });
            if (f.LastWriteTime.Year < 1990 || f.LastWriteTime > cutoff) return false;
        }
        var q = FileSearch.Trim();
        return TextSearch.Matches(f.FullPath, q);
    }

    private bool FolderMatches(FolderRowViewModel f)
    {
        if (f.Size < MinSize(FolderSizeIndex)) return false;
        var q = FolderSearch.Trim();
        return TextSearch.Matches(f.FullPath, q);
    }

    private void RefreshFileFilter()
    {
        LargestFilesView.Refresh();
        int shown = LargestFilesView.Cast<object>().Count();
        FileFilterText = shown == LargestFiles.Count ? Loc.F("{0} dosya", LargestFiles.Count) : Loc.F("{0} / {1} dosya", shown, LargestFiles.Count);
    }

    private void RefreshFolderFilter()
    {
        LargestFoldersView.Refresh();
        int shown = LargestFoldersView.Cast<object>().Count();
        FolderFilterText = shown == LargestFolders.Count ? Loc.F("{0} klasör", LargestFolders.Count) : Loc.F("{0} / {1} klasör", shown, LargestFolders.Count);
    }

    [RelayCommand]
    private void ClearFileFilters()
    {
        FileSearch = "";
        FileCategoryIndex = FileSizeIndex = FileAgeIndex = 0;
    }

    [RelayCommand]
    private void ClearFolderFilters()
    {
        FolderSearch = "";
        FolderSizeIndex = 0;
    }

    /// <summary>Tarama sonrası tür listesini ve sayaçları günceller.</summary>
    private void ResetFilters()
    {
        var keep = FileCategoryIndex > 0 && FileCategoryIndex < FileCategories.Count ? FileCategories[FileCategoryIndex] : null;
        while (FileCategories.Count > 1) FileCategories.RemoveAt(1);
        foreach (var c in LargestFiles.GroupBy(f => f.Category).OrderByDescending(g => g.Sum(f => f.Size)).Select(g => g.Key))
            FileCategories.Add(c);
        FileCategoryIndex = keep is null ? 0 : Math.Max(0, FileCategories.IndexOf(keep));
        RefreshFileFilter();
        RefreshFolderFilter();
    }

    // ------------------------------------------------------------------ Dosya Gezgini'nden klasör analizi

    /// <summary>Dosya Gezgini'nin "TrashPanda ile analiz et" menüsünden gelen yolu tarar.</summary>
    public async Task AnalyzeAsync(string path)
    {
        if (IsScanning)
        {
            StatusText = Loc.T("Süren tarama bitince tekrar deneyin.");
            return;
        }
        await _drivesLoaded; // açılışta gelen istek sürücü listesinden önce varabilir
        if (!await Task.Run(() => Directory.Exists(path))) { StatusText = Loc.F("Klasör bulunamadı: {0}", path); return; }

        var root = Path.GetPathRoot(path) ?? path;
        var isDrive = string.Equals(Path.TrimEndingDirectorySeparator(path), Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase);

        foreach (var d in Drives) d.IsSelected = false;
        var match = Drives.FirstOrDefault(d => string.Equals(d.Summary.RootPath, root, StringComparison.OrdinalIgnoreCase));
        if (isDrive)
        {
            if (match is null) { StatusText = Loc.F("Sürücü listede yok: {0}", root); return; }
            match.IsSelected = true;
        }
        else
        {
            // Klasör, sürücü gibi taranır. "Klasör" biçimi MFT taramasını devre dışı bırakır (MFT tüm birimi okur).
            var drive = match?.Summary;
            var folder = new DriveSummary(path, Path.GetFileName(path), FolderFormat,
                drive?.Type ?? System.IO.DriveType.Fixed, drive?.TotalSize ?? 0, drive?.FreeSpace ?? 0);
            var existing = Drives.FirstOrDefault(d => d.Summary.Format == FolderFormat);
            if (existing is not null) Drives.Remove(existing);
            Drives.Insert(0, new DriveItemViewModel(folder) { IsSelected = true });
        }
        PageIndex = 0;
        await ScanCommand.ExecuteAsync(null);
    }

    public const string FolderFormat = "Klasör";
}
