using System.IO.Enumeration;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TrashPanda.Core.Util;

/// <summary>Dosyanın diskteki kimliği. Aynı kimliğe giden birden çok ad varsa bunlar sabit bağlantıdır (hard link).</summary>
public readonly record struct FileIdentity(uint Volume, ulong Id, uint Links)
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out BY_HANDLE_FILE_INFORMATION info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);

    public static FileIdentity? Read(SafeFileHandle handle) =>
        GetFileInformationByHandle(handle, out var i) ? new(i.VolumeSerialNumber, (ulong)i.FileIndexHigh << 32 | i.FileIndexLow, i.NumberOfLinks) : null;

    private static FileIdentity? Read(string path)
    {
        // Yalnızca öznitelik okunur: içerik açılmadığı için kilitli dosyada da çalışır.
        using var h = CreateFile(@"\\?\" + path, 0, 7, IntPtr.Zero, 3 /*OPEN_EXISTING*/, 0x00200000 /*OPEN_REPARSE_POINT*/, IntPtr.Zero);
        return h.IsInvalid ? null : Read(h);
    }

    /// <summary>
    /// Öğe silinse bile yer açmayacak bayt: dosyaya başka bir yerden de bağlantı varsa içeriği diskte kalır.
    /// Boyutu her ad için ayrı sayılmış bir klasörde, birbirine bağlı dosyalar bir kez yer açar.
    /// </summary>
    public static long SharedBytes(string path, bool isDirectory, CancellationToken ct)
    {
        if (path.StartsWith(@"\\")) return 0;
        var linked = new Dictionary<(uint, ulong), (uint Links, uint Seen, long Size)>();
        void Add(FileIdentity id, long size)
        {
            var seen = linked.GetValueOrDefault((id.Volume, id.Id)).Seen;
            linked[(id.Volume, id.Id)] = (id.Links, seen + 1, size);
        }

        try
        {
            if (!isDirectory)
            {
                if (Read(path) is { Links: > 1 } id) Add(id, new FileInfo(path).Length);
            }
            else
            {
                var files = new FileSystemEnumerable<(string Path, long Size)>(path, (ref FileSystemEntry e) => (e.ToFullPath(), e.Length),
                    new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                    { ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory && e.Length > 0 };
                // Her dosya ayrı ayrı açılmak zorunda; tek tek açmak büyük klasörlerde çok yavaş.
                foreach (var (id, size) in files.AsParallel().WithCancellation(ct).WithDegreeOfParallelism(8)
                             .Select(f => (Id: Read(f.Path), f.Size)).Where(f => f.Id is { Links: > 1 }))
                    Add(id!.Value, size);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AggregateException) { }
        return linked.Values.Sum(f => f.Size * f.Seen - (f.Seen >= f.Links ? f.Size : 0));
    }
}
