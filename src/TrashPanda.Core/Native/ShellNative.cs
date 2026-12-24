using System.Runtime.InteropServices;
using TrashPanda.Core.Util;

namespace TrashPanda.Core.Native;

/// <summary>Windows Shell çağrıları: Geri Dönüşüm Kutusu işlemleri.</summary>
public static class ShellNative
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    // Dosya Geri Dönüşüm Kutusu'na sığmayacaksa (çok büyük ya da ağ sürücüsü)
    // sessizce kalıcı silmek yerine kullanıcıyı uyarır.
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    private const uint SHERB_NOCONFIRMATION = 0x1;
    private const uint SHERB_NOPROGRESSUI = 0x2;
    private const uint SHERB_NOSOUND = 0x4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint flags);

    /// <summary>Dosya ya da klasörü Geri Dönüşüm Kutusu'na gönderir.</summary>
    /// <returns>İşlem iptal edilmediyse ve hata yoksa true.</returns>
    public static bool SendToRecycleBin(string path, IntPtr ownerWindow = default)
    {
        if (!SafePath.IsLiteral(path)) return false;
        var op = new SHFILEOPSTRUCT
        {
            hwnd = ownerWindow,
            wFunc = FO_DELETE,
            pFrom = path + "\0\0",
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING,
        };
        int rc = SHFileOperation(ref op);
        return rc == 0 && !op.fAnyOperationsAborted;
    }

    /// <summary>Tüm sürücülerdeki Geri Dönüşüm Kutusu boyutu ve öğe sayısı.</summary>
    public static (long Size, long Count) QueryRecycleBin()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? (info.i64Size, info.i64NumItems) : (0, 0);
    }

    /// <summary>Tüm sürücülerdeki Geri Dönüşüm Kutusu'nu onay sormadan boşaltır.</summary>
    public static bool EmptyRecycleBin()
    {
        int rc = SHEmptyRecycleBin(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        // Kutu zaten boşsa E_UNEXPECTED (0x8000FFFF) dönebilir.
        return rc == 0 || rc == unchecked((int)0x8000FFFF);
    }
}
