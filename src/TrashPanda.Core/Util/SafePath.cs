namespace TrashPanda.Core.Util;

/// <summary>
/// Windows bazı adları sessizce değiştirir: "Belgeler." yazınca "Belgeler", "..." yazınca üst klasör açılır.
/// Böyle bir öğe silinmek istenirse yanındaki başka bir öğe silinir.
/// </summary>
public static class SafePath
{
    /// <summary>Tam yol mu ve Windows onu yazıldığı gibi mi okur? Silme ve taşımadan önce bakılır.</summary>
    public static bool IsLiteral(string path)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path)) return false;
        var root = Path.GetPathRoot(path)?.Length ?? 0;
        foreach (var range in path.AsSpan(root).SplitAny('\\', '/'))
        {
            var name = path.AsSpan(root)[range];
            if (name.Length > 0 && name[^1] is '.' or ' ') return false;
        }
        return true;
    }
}
