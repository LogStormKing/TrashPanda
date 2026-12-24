using System.Runtime.InteropServices;

namespace TrashPanda.Core.Util;

/// <summary>Kullanıcının kişisel klasörleri. Başka sürücüye taşınmışsa yeni yerleri bulunur.</summary>
public static class KnownFolders
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(in Guid id, uint flags, IntPtr token, out IntPtr path);

    private static string? Get(string id)
    {
        var hr = SHGetKnownFolderPath(new Guid(id), 0x4000 /*KF_FLAG_DONT_VERIFY*/, IntPtr.Zero, out var ptr);
        try { return hr == 0 ? Marshal.PtrToStringUni(ptr) : null; }
        finally { Marshal.FreeCoTaskMem(ptr); }
    }

    private static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static string Downloads => Get("374DE290-123F-4565-9164-39C4925E467B") ?? Path.Join(Profile, "Downloads");

    /// <summary>İndirilenler dışında, kullanıcının kendi dosyalarını koyduğu klasörler (var olmayanlar da olabilir).</summary>
    public static IEnumerable<string> Personal()
    {
        string?[] folders =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Get("4C5C32FF-BB9D-43B0-B5B4-2D72E54EAAA4"), // Kayıtlı Oyunlar
            Get("A52BBA46-E9E1-435F-B3D9-28DAA648C0F6"), // OneDrive
            Environment.GetEnvironmentVariable("OneDriveConsumer"),
            Environment.GetEnvironmentVariable("OneDriveCommercial"),
        ];
        // Klasör taşınmış olsa da eski yerinde dosya kalmış olabilir.
        string[] names = ["Desktop", "Documents", "Pictures", "Videos", "Music", "Saved Games", "OneDrive"];
        return folders.OfType<string>().Concat(names.Select(n => Path.Join(Profile, n))).Where(Path.IsPathFullyQualified);
    }
}
