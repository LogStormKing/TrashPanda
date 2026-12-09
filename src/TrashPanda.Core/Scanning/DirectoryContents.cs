using System.IO.Enumeration;

namespace TrashPanda.Core.Scanning;

/// <summary>Ağaçta bir klasör açıldığında içindeki dosyaları diskten okur.</summary>
public static class DirectoryContents
{
    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
    };

    private const FileAttributes CloudOnlyMask = FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    public sealed record FileItem(string FullPath, long Size, DateTime LastWriteTime, bool CloudOnly);

    public static List<FileItem> ListFiles(string directory)
    {
        try
        {
            var e = new FileSystemEnumerable<FileItem>(directory,
                (ref FileSystemEntry x) => new FileItem(
                    x.ToFullPath(),
                    (x.Attributes & CloudOnlyMask) != 0 ? 0 : x.Length,
                    x.LastWriteTimeUtc.LocalDateTime,
                    (x.Attributes & CloudOnlyMask) != 0),
                Options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry x) => !x.IsDirectory,
            };
            return e.OrderByDescending(f => f.Size).ToList();
        }
        catch (UnauthorizedAccessException) { return []; }
        catch (IOException) { return []; }
    }
}
