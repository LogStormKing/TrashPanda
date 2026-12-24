namespace TrashPanda.Core.Util;

/// <summary>Listelerdeki arama kutuları.</summary>
public static class TextSearch
{
    /// <summary>
    /// Büyük/küçük harfe bakmadan arar. Türkçe Windows'ta "intel" ile "Intel" eşleşmez (i'nin büyüğü İ'dir);
    /// bu yüzden İ, I, ı ve i aynı harf sayılır.
    /// </summary>
    public static bool Matches(string text, string query) => Fold(text).Contains(Fold(query), StringComparison.OrdinalIgnoreCase);

    private static string Fold(string s) => s.Replace('İ', 'i').Replace('I', 'i').Replace('ı', 'i');
}
