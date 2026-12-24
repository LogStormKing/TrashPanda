namespace TrashPanda.Core.Tests;

/// <summary>Test için geçici klasör; test bitince silinir.</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "TrashPandaTest-" + Guid.NewGuid().ToString("N")[..8]);

    public TempDir() => Directory.CreateDirectory(Path);

    public string File(string relative, int bytes)
    {
        var full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllBytes(full, new byte[bytes]);
        return full;
    }

    public void Dispose()
    {
        // Önek (\\?\) olmadan Windows, sonu nokta ya da boşlukla biten test klasörlerini bulamaz.
        // İçinde bağlantı (junction) varsa .NET ilk denemede içini siler ama hata verip klasörün kendisini bırakır; ikincisi onu da siler.
        for (var i = 0; i < 2 && Directory.Exists(Path); i++)
            try { Directory.Delete(@"\\?\" + Path, recursive: true); } catch { }
    }
}
