namespace TrashPanda.Core.Scanning;

/// <summary>Taramada atlanacak klasörler. Ayarlardan doldurulur; tüm tarayıcılar buna bakar.</summary>
public static class ScanExclusions
{
    private static volatile HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);

    public static bool Any => _paths.Count > 0;

    public static void Set(IEnumerable<string> paths) =>
        _paths = new HashSet<string>(paths.Select(p => Path.TrimEndingDirectorySeparator(p.Trim())).Where(p => p.Length > 3),
            StringComparer.OrdinalIgnoreCase);

    /// <summary>Klasörün kendisi hariç tutulmuş mu? (Alt klasörlere zaten inilmediği için yalnızca tam eşleşme yeterli.)</summary>
    public static bool IsExcluded(string fullPath) =>
        _paths.Count > 0 && _paths.Contains(Path.TrimEndingDirectorySeparator(fullPath));

    /// <summary>Yol, hariç tutulan bir klasörün içinde mi (dosya listeleri için)?</summary>
    public static bool IsUnderExcluded(string path)
    {
        var set = _paths;
        if (set.Count == 0) return false;
        foreach (var p in set)
            if (path.StartsWith(p, StringComparison.OrdinalIgnoreCase) && (path.Length == p.Length || path[p.Length] == '\\'))
                return true;
        return false;
    }

    /// <summary>Yol hariç tutulan bir klasörün içinde mi ya da onu içeriyor mu? Silinirse hariç tutulan klasör etkilenir.</summary>
    public static bool Touches(string path) => IsUnderExcluded(path) || ExcludedInside(path) is not null;

    /// <summary>Bu klasörün içindeki, hariç tutulan ilk klasör; yoksa null.</summary>
    public static string? ExcludedInside(string folder)
    {
        var prefix = Path.TrimEndingDirectorySeparator(folder) + '\\';
        return _paths.FirstOrDefault(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }
}
