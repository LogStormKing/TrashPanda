using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace TrashPanda.Core.Util;

/// <summary>
/// Bir öğenin diskteki gerçek yerini bulur. Aynı klasöre bağlantı (junction), kısa ad (KULLAN~1), subst sürücüsü,
/// \\?\ öneki ya da bu bilgisayarın kendi paylaşımı (\\localhost\C$) üzerinden de ulaşılabilir.
/// </summary>
public static class RealPath
{
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    /// <summary>
    /// Üst klasörlerdeki bağlantılar izlenir ama öğenin kendisi bağlantıysa izlenmez: bağlantı silinince hedefi silinmez.
    /// Öğe yoksa var olan en yakın üst klasöre göre bulunur.
    /// </summary>
    public static string Resolve(string path)
    {
        var full = FromLocalShare(Path.TrimEndingDirectorySeparator(Path.GetFullPath(StripPrefix(path))));
        if (full.StartsWith(@"\\")) return full; // başka bilgisayar: bağlantıları o çözer

        var rest = "";
        for (var current = full; ;)
        {
            if (Final(current, followLink: rest.Length > 0) is { } real) return Path.TrimEndingDirectorySeparator(Path.Join(real, rest));
            if (Path.GetDirectoryName(current) is not { } parent) return full;
            rest = Path.Join(Path.GetFileName(current), rest);
            current = parent;
        }
    }

    /// <summary><see cref="Resolve"/> gibi, ama öğenin kendisi bağlantıysa hedefini döndürür.</summary>
    public static string Follow(string path) => Path.GetDirectoryName(Resolve(Path.Join(path, "x"))) ?? path;

    private static string? Final(string path, bool followLink)
    {
        using var h = CreateFile(@"\\?\" + path, 0, 7 /*READ|WRITE|DELETE*/, IntPtr.Zero, 3 /*OPEN_EXISTING*/,
            FILE_FLAG_BACKUP_SEMANTICS | (followLink ? 0 : FILE_FLAG_OPEN_REPARSE_POINT), IntPtr.Zero);
        if (h.IsInvalid) return null;
        var buffer = new char[1024];
        var length = GetFinalPathNameByHandle(h, buffer, (uint)buffer.Length, 0);
        if (length > buffer.Length)
        {
            buffer = new char[length];
            length = GetFinalPathNameByHandle(h, buffer, length, 0);
        }
        return length == 0 || length > buffer.Length ? null : FromLocalShare(StripPrefix(new string(buffer, 0, (int)length)));
    }

    private static string StripPrefix(string path) =>
        path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\\.\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..]
        : path.StartsWith(@"\\?\") || path.StartsWith(@"\\.\") ? path[4..]
        : path;

    /// <summary>\\localhost\C$\Windows → C:\Windows. Başka bilgisayarların yolları değişmez.</summary>
    private static string FromLocalShare(string path)
    {
        if (!path.StartsWith(@"\\")) return path;
        var parts = path[2..].Split('\\', 3);
        if (parts.Length < 2 || !IsThisComputer(parts[0])) return path;
        return ShareFolder(parts[1]) is { } folder ? Path.Join(folder, parts.ElementAtOrDefault(2)) : path;
    }

    private static bool IsThisComputer(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.StartsWith("127.") ||
        host.Equals("--1.ipv6-literal.net", StringComparison.OrdinalIgnoreCase) ||
        host.Split('.')[0].Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);

    private static string? ShareFolder(string share)
    {
        if (share.Length == 2 && share[1] == '$' && char.IsAsciiLetter(share[0])) return $@"{share[0]}:\";
        if (share.Equals("ADMIN$", StringComparison.OrdinalIgnoreCase)) return Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Shares");
            return (key?.GetValue(share) as string[])?.FirstOrDefault(v => v.StartsWith("Path=", StringComparison.OrdinalIgnoreCase))?[5..];
        }
        catch { return null; }
    }
}
