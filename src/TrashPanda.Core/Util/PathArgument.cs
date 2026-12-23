namespace TrashPanda.Core.Util;

/// <summary>Dosya Gezgini'nden komut satırıyla gelen yolu okur.</summary>
public static class PathArgument
{
    /// <summary>
    /// Tam yolu ya da null döndürür. Sürücüye sağ tıklanınca "C:\" içindeki ters eğik çizgi tırnağı kaçırdığı için
    /// yol <c>C:"</c> olarak gelir; "C:" ise kök değil, o sürücüdeki geçerli klasör demektir.
    /// </summary>
    public static string? Parse(string raw)
    {
        var path = raw.Trim().Trim('"');
        if (path.Length == 0) return null;
        if (path.Length == 2 && path[1] == ':') path += @"\";
        try { return Path.GetFullPath(path); }
        catch { return null; }
    }
}
