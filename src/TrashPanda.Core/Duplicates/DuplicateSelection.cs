using TrashPanda.Core.Knowledge;
using TrashPanda.Core.Safety;

namespace TrashPanda.Core.Duplicates;

/// <summary>"Akıllı seçim": her gruptan hangi kopyaların silinebileceğini önerir.</summary>
public sealed class DuplicateSelection
{
    // Aynı klasörde binlerce kopya olabilir; klasöre bir kez bakılır.
    private readonly Dictionary<string, bool> _managed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Kullanıcının kendi dosyalarından en eskisi dışındakiler. Proje, oyun ya da sistem dosyaları hiç önerilmez;
    /// yalnızca onlar kalacaksa kullanıcının dosyası da önerilmez.
    /// </summary>
    public List<DuplicateFile> Suggest(IReadOnlyList<DuplicateFile> group) =>
        group.Where(f => !ShouldKeep(f)).OrderBy(f => f.LastWriteTime).ThenBy(f => f.Path.Length).Skip(1).ToList();

    /// <summary>Dosya bir programın yönettiği ya da korunan bir klasörde mi?</summary>
    public bool ShouldKeep(DuplicateFile file)
    {
        if (!_managed.TryGetValue(file.Directory, out var managed))
            _managed[file.Directory] = managed = DuplicateFinder.IsInManagedFolder(file.Directory) ||
                KnownItems.DescribeKeep(file.Directory, isDirectory: true) is not null ||
                SafetyGuard.GetProtectionReason(Path.Join(file.Directory, "x")) is not null;
        return managed;
    }
}
