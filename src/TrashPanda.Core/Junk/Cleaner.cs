using TrashPanda.Core.Localization;
using TrashPanda.Core.Logging;
using TrashPanda.Core.Native;
using TrashPanda.Core.Quarantine;
using TrashPanda.Core.Safety;

namespace TrashPanda.Core.Junk;

/// <summary>Dosya ve klasörleri Geri Dönüşüm Kutusu'na gönderir ya da kalıcı siler.</summary>
public static class Cleaner
{
    /// <summary>Seçilen çöp kategorilerini temizler.</summary>
    public static CleanResult Clean(IEnumerable<JunkMeasurement> measurements, DeleteMode mode,
        IProgress<string>? progress, CancellationToken ct)
    {
        var result = new CleanResult();
        foreach (var m in measurements)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(m.Category.Name);

            if (m.Category.Kind == JunkKind.RecycleBin)
            {
                var before = ShellNative.QueryRecycleBin();
                if (ShellNative.EmptyRecycleBin())
                {
                    var after = ShellNative.QueryRecycleBin();
                    result.FreedBytes += Math.Max(0, before.Size - after.Size);
                    result.DeletedItems += Math.Max(0, before.Count - after.Count);
                    DeletionLog.Add(new DeletionEntry
                    {
                        Source = m.Category.Name, Mode = "Kalıcı",
                        Items = Math.Max(0, before.Count - after.Count), Bytes = Math.Max(0, before.Size - after.Size),
                    });
                }
                else
                {
                    result.FailedItems++;
                    result.FailedPaths.Add(Loc.T("Geri Dönüşüm Kutusu"));
                }
                continue;
            }

            var part = new CleanResult();
            try
            {
                foreach (var item in m.Items)
                {
                    ct.ThrowIfCancellationRequested();
                    if (JunkScanner.ChangedSinceScan(item, ct))
                    {
                        result.SkippedItems++;
                        continue;
                    }
                    Accumulate(part, item.Path, item.Size, item.IsDirectory, mode, m.Category.Name, ct);
                }
            }
            finally
            {
                result.FreedBytes += part.FreedBytes;
                result.DeletedItems += part.DeletedItems;
                result.FailedItems += part.FailedItems;
                result.FailedPaths.AddRange(part.FailedPaths);
                DeletionLog.Add(new DeletionEntry
                {
                    Source = m.Category.Name, Mode = DeletionLog.ModeText(mode),
                    Items = part.DeletedItems, Bytes = part.FreedBytes, Failed = part.FailedItems,
                });
            }
        }
        return result;
    }

    /// <summary>Tek bir dosya ya da klasörü siler. Ağaç ve listelerden elle silme için.</summary>
    public static CleanResult DeletePath(string path, long knownSize, bool isDirectory, DeleteMode mode,
        string source = "Elle silme", CancellationToken ct = default)
    {
        var result = new CleanResult();
        // Arayüz zaten sorar; burada da bakılır ki yeni eklenen bir ekran korumayı atlayamasın.
        if (SafetyGuard.GetProtectionReason(path) is null)
        {
            Accumulate(result, path, knownSize, isDirectory, mode, source, ct);
        }
        else
        {
            result.FailedItems++;
            result.FailedPaths.Add(path);
        }
        DeletionLog.Add(new DeletionEntry
        {
            Source = source, Mode = DeletionLog.ModeText(mode), Path = path,
            Items = result.DeletedItems, Bytes = result.FreedBytes, Failed = result.FailedItems,
        });
        return result;
    }

    private static void Accumulate(CleanResult result, string path, long size, bool isDir, DeleteMode mode, string source, CancellationToken ct)
    {
        try
        {
            if (mode == DeleteMode.Quarantine)
                QuarantineStore.Move(path, size, source);
            else if (mode == DeleteMode.RecycleBin)
                ShellNative.SendToRecycleBin(path);
            else if (isDir)
                DeleteDirectoryPermanent(path);
            else
                DeleteFilePermanent(path);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { }

        bool stillExists = isDir ? Directory.Exists(path) : File.Exists(path);
        if (!stillExists)
        {
            result.FreedBytes += size;
            result.DeletedItems++;
            return;
        }

        // Kısmen silinmiş olabilir (kilitli dosyalar). Kalanı ölç.
        long remaining = isDir ? JunkScanner.MeasureDirectory(path, ct).Size : SafeLength(path);
        result.FreedBytes += Math.Max(0, size - remaining);
        result.FailedItems++;
        result.FailedPaths.Add(path);
    }

    private static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; } catch { return 0; }
    }

    private static void DeleteFilePermanent(string path)
    {
        var attrs = File.GetAttributes(path);
        if ((attrs & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
        File.Delete(path);
    }

    internal static void DeleteDirectoryPermanent(string path)
    {
        // Directory.Delete junction/symlink'lerin hedefine girmez, yalnızca bağlantıyı siler.
        try
        {
            Directory.Delete(path, recursive: true);
            return;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        // Bazı dosyalar kilitli ya da salt okunur: silinebilenleri tek tek sil.
        DeleteTreeBestEffort(new DirectoryInfo(path));
    }

    private static void DeleteTreeBestEffort(DirectoryInfo dir)
    {
        if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            try { dir.Delete(false); } catch { }
            return;
        }

        try
        {
            foreach (var file in dir.EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }))
            {
                try
                {
                    if (file.IsReadOnly) file.IsReadOnly = false;
                    file.Delete();
                }
                catch { }
            }
            foreach (var sub in dir.EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }))
                DeleteTreeBestEffort(sub);
        }
        catch { }

        try { dir.Delete(false); } catch { }
    }
}
