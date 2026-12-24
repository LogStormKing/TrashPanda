using TrashPanda.Core.Localization;
using System.IO.Enumeration;
using TrashPanda.Core.Util;

namespace TrashPanda.Core.Programs;

/// <summary>Programlar kaldırıldıktan sonra geride kalan, içinde hiç dosya olmayan klasör.</summary>
public sealed record EmptyFolder(string Path, string Location, int SubfolderCount, bool RequiresAdmin);

/// <summary>
/// Program Files, ProgramData ve AppData altında tamamen boş (hiç dosya içermeyen) klasörleri bulur.
/// Windows'un kendi klasörleri ve bağlantı (junction) içeren klasörler hiçbir zaman listelenmez.
/// </summary>
public static class EmptyFolderFinder
{
    private sealed record Root(string Label, string Path, bool RequiresAdmin, int Depth);

    // Windows ya da Microsoft tarafından boş bırakılması normal olan klasörler.
    private static readonly string[] ExcludedPrefixes =
    [
        "Microsoft", "Windows", "MSBuild", Loc.T("Reference Assemblies"), Loc.T("Common Files"), "ModifiableWindowsApps",
        Loc.T("Uninstall Information"), Loc.T("Internet Explorer"), "Packages", Loc.T("Package Cache"), "regid.", "USOShared",
        "USOPrivate", "ssh", "SoftwareDistribution", "Temp", "Comms", "ConnectedDevicesPlatform",
        "PlaceholderTileLogoFolder", "Programs", "VirtualStore", "CrashDumps", "Publishers", "D3DSCache",
        "History", Loc.T("Application Data"), "Desktop", "Documents", Loc.T("Start Menu"), "Templates", "Favorites",
        "Identities", "IsolatedStorage", "PeerDistRepub", "Default", "Public", "WindowsHolographicDevices",
    ];

    private static IEnumerable<Root> GetRoots()
    {
        static string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var local = F(Environment.SpecialFolder.LocalApplicationData);

        yield return new(Loc.T("Program Files"), F(Environment.SpecialFolder.ProgramFiles), true, 2);
        yield return new(Loc.T("Program Files (x86)"), F(Environment.SpecialFolder.ProgramFilesX86), true, 2);
        yield return new("ProgramData", F(Environment.SpecialFolder.CommonApplicationData), true, 2);
        yield return new("AppData\\Roaming", F(Environment.SpecialFolder.ApplicationData), false, 2);
        yield return new("AppData\\Local", local, false, 2);
        yield return new("AppData\\LocalLow", Path.Join(Path.GetDirectoryName(local), "LocalLow"), false, 1);
    }

    /// <param name="installedLocations">
    /// Yüklü programların kurulum klasörleri. Bunların içindeki boş klasörler programa aittir
    /// (ör. Git\tmp) ve listelenmez.
    /// </param>
    public static List<EmptyFolder> Find(IEnumerable<string>? installedLocations = null, CancellationToken ct = default)
    {
        var result = new List<EmptyFolder>();
        var owned = (installedLocations ?? [])
            .Select(p => p.TrimEnd('\\') + "\\")
            .ToList();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in GetRoots())
        {
            if (string.IsNullOrEmpty(root.Path) || !Directory.Exists(root.Path) || !seen.Add(root.Path)) continue;
            Visit(root, root.Path, 1, result, ct);
        }

        return result
            .Where(f => !owned.Any(o => f.Path.StartsWith(o, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void Visit(Root root, string dir, int depth, List<EmptyFolder> result, CancellationToken ct)
    {
        IEnumerable<DirectoryInfo> children;
        try
        {
            children = new DirectoryInfo(dir)
                .EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 })
                .ToList();
        }
        catch { return; }

        foreach (var child in children)
        {
            ct.ThrowIfCancellationRequested();
            if ((child.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            if ((child.Attributes & FileAttributes.System) != 0) continue;
            if (IsExcluded(child.Name) || !SafePath.IsLiteral(child.FullName)) continue;

            if (IsEmptyTree(child.FullName, out int subfolders))
                result.Add(new EmptyFolder(child.FullName, root.Label, subfolders, root.RequiresAdmin));
            else if (depth < root.Depth)
                Visit(root, child.FullName, depth + 1, result, ct);
        }
    }

    private static bool IsExcluded(string name)
    {
        foreach (var p in ExcludedPrefixes)
            if (name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>
    /// Klasörde (alt klasörler dahil) hiç dosya yoksa true.
    /// Erişilemeyen bir alt klasör ya da bağlantı (junction/symlink) varsa güvenli tarafta kalıp false döner.
    /// </summary>
    public static bool IsEmptyTree(string dir, out int subfolderCount)
    {
        subfolderCount = 0;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            AttributesToSkip = 0,
        };
        try
        {
            var e = new FileSystemEnumerable<(bool IsDir, bool IsLink)>(dir,
                (ref FileSystemEntry x) => (x.IsDirectory, (x.Attributes & FileAttributes.ReparsePoint) != 0),
                options);
            foreach (var (isDir, isLink) in e)
            {
                if (!isDir || isLink) return false;
                if (++subfolderCount > 2000) return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Silmeden hemen önce klasörün hâlâ boş olduğunu doğrular ve siler.</summary>
    public static bool DeleteIfStillEmpty(string dir)
    {
        if (!SafePath.IsLiteral(dir)) return false;
        if (!Directory.Exists(dir)) return true;
        if (!IsEmptyTree(dir, out _)) return false;
        try
        {
            // En derindekinden başlayarak tek tek sil. Directory.Delete(recursive:false)
            // klasörde dosya varsa hata verir; böylece arada bir dosya oluşsa bile silinmez.
            var subDirs = Directory.GetDirectories(dir, "*", SearchOption.AllDirectories)
                .OrderByDescending(d => d.Length);
            foreach (var d in subDirs)
            {
                var attrs = File.GetAttributes(d);
                if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(d, attrs & ~FileAttributes.ReadOnly);
                Directory.Delete(d, recursive: false);
            }
            var rootAttrs = File.GetAttributes(dir);
            if ((rootAttrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(dir, rootAttrs & ~FileAttributes.ReadOnly);
            Directory.Delete(dir, recursive: false);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
