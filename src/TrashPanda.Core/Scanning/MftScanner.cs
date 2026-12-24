using TrashPanda.Core.Localization;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using TrashPanda.Core.Drives;
using TrashPanda.Core.Util;
using Microsoft.Win32.SafeHandles;

namespace TrashPanda.Core.Scanning;

/// <summary>
/// NTFS sürücüleri, dosya sisteminin ana tablosunu (MFT) doğrudan okuyarak tarar.
/// Klasörleri tek tek gezmekten çok daha hızlıdır, kilitli/izinsiz klasörleri de görür
/// ve sabit bağlantıları (hard link) bir kez sayar. Yönetici yetkisi gerektirir.
/// </summary>
public static class MftScanner
{
    private const int RootRecord = 5;
    private const ulong RefMask = 0x0000_FFFF_FFFF_FFFF;
    // Not: Diskteki $STANDARD_INFORMATION'da 0x40000 "RecallOnOpen" DEĞİL, "ek öznitelik (EA) var" demektir;
    // Windows sistem dosyalarının ve WSL dosyalarının çoğunda bulunur. Bu yüzden maskede yok.
    private const uint CloudOnlyMask = 0x1000 /*Offline*/ | 0x400000 /*RecallOnDataAccess*/;

    public static bool CanUse(DriveSummary drive) =>
        string.Equals(drive.Format, "NTFS", StringComparison.OrdinalIgnoreCase) &&
        drive.Type is DriveType.Fixed or DriveType.Removable &&
        AdminHelper.IsAdministrator();

    public static ScanResult Scan(DriveSummary drive, ScanProgress progress, int topFileCount, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        progress.CurrentPath = Loc.F("{0} dosya tablosu (MFT) okunuyor…", drive.Letter);

        using var volume = Native.OpenVolume(drive.Letter);
        var vd = Native.GetVolumeData(volume);
        int recordSize = (int)vd.BytesPerFileRecordSegment;
        int cluster = (int)vd.BytesPerCluster;
        long totalRecords = vd.MftValidDataLength / recordSize;
        if (totalRecords <= RootRecord || totalRecords > int.MaxValue) throw new InvalidDataException(Loc.T("MFT boyutu geçersiz."));

        // 1) $MFT'nin kendi kaydından (0) MFT'nin diskteki parçalarını bul.
        var record0 = new byte[recordSize];
        Native.Read(volume, vd.MftStartLcn * cluster, record0, recordSize);
        var extents = ExtentsOf(record0);
        long extentBytes = extents.Sum(e => e.Count) * cluster;
        if (extentBytes < vd.MftValidDataLength) throw new InvalidDataException(Loc.T("MFT parçaları eksik (öznitelik listesi)."));

        var t = new Tables((int)totalRecords);

        // 2) Tüm kayıtları sırayla oku.
        const int ChunkBytes = 8 * 1024 * 1024;
        var buffer = new byte[ChunkBytes];
        long recordIndex = 0;
        long usedEstimate = drive.UsedSpace;

        foreach (var (lcn, count) in extents)
        {
            long offset = lcn * cluster;
            long remaining = count * cluster;
            while (remaining > 0 && recordIndex < totalRecords)
            {
                ct.ThrowIfCancellationRequested();
                int toRead = (int)Math.Min(ChunkBytes, remaining);
                toRead -= toRead % recordSize;
                if (toRead == 0) break;

                Native.Read(volume, offset, buffer, toRead);
                for (int pos = 0; pos + recordSize <= toRead && recordIndex < totalRecords; pos += recordSize)
                {
                    ParseRecord(buffer.AsSpan(pos, recordSize), (int)recordIndex, t);
                    recordIndex++;
                }

                offset += toRead;
                remaining -= toRead;
                progress.SetSnapshot(recordIndex, 0, (long)(usedEstimate * ((double)recordIndex / totalRecords)));
            }
        }

        progress.CurrentPath = Loc.F("{0} klasör ağacı oluşturuluyor…", drive.Letter);
        return BuildResult(drive, t, topFileCount, progress, sw, ct);
    }

    /// <summary>Diskten okunmuş kayıtlardan sonucu üretir.</summary>
    internal static ScanResult FromRecords(DriveSummary drive, IReadOnlyList<byte[]> records, int topFileCount)
    {
        var t = new Tables(records.Count);
        for (int i = 0; i < records.Count; i++) ParseRecord(records[i], i, t);
        return BuildResult(drive, t, topFileCount, new ScanProgress(), Stopwatch.StartNew(), CancellationToken.None);
    }

    /// <summary>MFT'nin kendi kaydından diskteki parçaları.</summary>
    internal static List<(long Lcn, long Count)> ExtentsOf(byte[] record0)
    {
        if (!ApplyFixup(record0)) throw new InvalidDataException(Loc.T("MFT kaydı 0 okunamadı."));
        return ReadMftExtents(record0);
    }

    // ------------------------------------------------------------------ Kayıt ayrıştırma

    private sealed class Tables(int n)
    {
        public readonly int[] Parent = Fill(n, -1);
        public readonly string?[] Name = new string?[n];
        public readonly byte[] NamePriority = new byte[n];
        public readonly long[] Size = new long[n];
        public readonly long[] LastWrite = new long[n];
        public readonly uint[] Attributes = new uint[n];
        public readonly byte[] Flags = new byte[n]; // 1 = kullanımda, 2 = klasör

        private static int[] Fill(int n, int v) { var a = new int[n]; Array.Fill(a, v); return a; }
    }

    private static ushort U16(ReadOnlySpan<byte> s, int o) => BinaryPrimitives.ReadUInt16LittleEndian(s[o..]);
    private static uint U32(ReadOnlySpan<byte> s, int o) => BinaryPrimitives.ReadUInt32LittleEndian(s[o..]);
    private static long I64(ReadOnlySpan<byte> s, int o) => BinaryPrimitives.ReadInt64LittleEndian(s[o..]);
    private static ulong U64(ReadOnlySpan<byte> s, int o) => BinaryPrimitives.ReadUInt64LittleEndian(s[o..]);

    /// <summary>NTFS "update sequence" düzeltmesi: her 512 baytlık bloğun son 2 baytını geri koyar.</summary>
    private static bool ApplyFixup(Span<byte> rec)
    {
        if (U32(rec, 0) != 0x454C4946) return false; // "FILE"
        int usaOff = U16(rec, 4), usaCount = U16(rec, 6);
        if (usaCount < 2 || usaOff + usaCount * 2 > rec.Length) return false;
        int stride = rec.Length / (usaCount - 1);
        ushort usn = U16(rec, usaOff);
        for (int i = 1; i < usaCount; i++)
        {
            int pos = i * stride - 2;
            if (U16(rec, pos) != usn) return false; // yarım yazılmış kayıt
            rec[pos] = rec[usaOff + 2 * i];
            rec[pos + 1] = rec[usaOff + 2 * i + 1];
        }
        return true;
    }

    private static void ParseRecord(Span<byte> rec, int index, Tables t)
    {
        if (!ApplyFixup(rec)) return;
        ushort flags = U16(rec, 0x16);
        if ((flags & 1) == 0) return; // silinmiş kayıt

        ulong baseRef = U64(rec, 0x20) & RefMask;
        int target = baseRef != 0 ? (int)baseRef : index;
        if ((uint)target >= (uint)t.Flags.Length) return;
        if (baseRef == 0) t.Flags[target] = (byte)(1 | ((flags & 2) != 0 ? 2 : 0));

        int used = (int)Math.Min(U32(rec, 0x18), (uint)rec.Length);
        int off = U16(rec, 0x14);
        while (off + 16 <= used)
        {
            uint type = U32(rec, off);
            if (type == 0xFFFFFFFF) break;
            int len = (int)U32(rec, off + 4);
            if (len <= 0 || off + len > used) break;

            bool nonResident = rec[off + 8] != 0;
            int nameLen = rec[off + 9];

            switch (type)
            {
                case 0x10 when !nonResident: // $STANDARD_INFORMATION
                {
                    int v = off + U16(rec, off + 0x14);
                    if (v + 0x24 <= off + len)
                    {
                        t.LastWrite[target] = I64(rec, v + 0x08);
                        t.Attributes[target] = U32(rec, v + 0x20);
                    }
                    break;
                }
                case 0x30 when !nonResident: // $FILE_NAME
                {
                    int v = off + U16(rec, off + 0x14);
                    if (v + 0x42 > off + len) break;
                    int chars = rec[v + 0x40];
                    byte ns = rec[v + 0x41];
                    if (v + 0x42 + chars * 2 > off + len) break;
                    // Win32 / Win32+DOS > POSIX > yalnızca DOS (8.3)
                    byte priority = ns switch { 1 or 3 => 3, 0 => 2, _ => 1 };
                    if (priority > t.NamePriority[target])
                    {
                        t.NamePriority[target] = priority;
                        t.Name[target] = Encoding.Unicode.GetString(rec.Slice(v + 0x42, chars * 2));
                        t.Parent[target] = (int)(U64(rec, v) & RefMask);
                    }
                    break;
                }
                case 0x80 when nameLen == 0: // isimsiz $DATA = dosyanın içeriği
                {
                    if (!nonResident)
                        t.Size[target] = U32(rec, off + 0x10);
                    else if (I64(rec, off + 0x10) == 0) // ilk parça boyutu taşır
                        t.Size[target] = I64(rec, off + 0x30);
                    break;
                }
            }
            off += len;
        }
    }

    private static List<(long Lcn, long Count)> ReadMftExtents(byte[] rec)
    {
        int used = (int)Math.Min(U32(rec, 0x18), (uint)rec.Length);
        int off = U16(rec, 0x14);
        while (off + 16 <= used)
        {
            uint type = U32(rec, off);
            if (type == 0xFFFFFFFF) break;
            int len = (int)U32(rec, off + 4);
            if (len <= 0 || off + len > used) break;

            if (type == 0x80 && rec[off + 9] == 0 && rec[off + 8] != 0)
            {
                var runs = new List<(long, long)>();
                int p = off + U16(rec, off + 0x20);
                int end = off + len;
                long lcn = 0;
                while (p < end && rec[p] != 0)
                {
                    int lenSize = rec[p] & 0xF, offSize = rec[p] >> 4;
                    p++;
                    long runLen = 0;
                    for (int i = 0; i < lenSize; i++) runLen |= (long)rec[p + i] << (8 * i);
                    p += lenSize;
                    long delta = 0;
                    for (int i = 0; i < offSize; i++) delta |= (long)rec[p + i] << (8 * i);
                    if (offSize > 0 && (rec[p + offSize - 1] & 0x80) != 0) delta -= 1L << (8 * offSize); // işaretli
                    p += offSize;
                    if (offSize == 0) throw new InvalidDataException(Loc.T("MFT seyrek parça içeriyor."));
                    lcn += delta;
                    runs.Add((lcn, runLen));
                }
                return runs;
            }
            off += len;
        }
        throw new InvalidDataException(Loc.T("$MFT veri özniteliği bulunamadı."));
    }

    // ------------------------------------------------------------------ Ağacı kur

    private static ScanResult BuildResult(DriveSummary drive, Tables t, int topCount, ScanProgress progress, Stopwatch sw, CancellationToken ct)
    {
        int n = t.Flags.Length;
        if ((t.Flags[RootRecord] & 3) != 3) throw new InvalidDataException(Loc.T("Kök klasör kaydı bulunamadı."));

        bool IsDir(int i) => (t.Flags[i] & 3) == 3;

        // Klasörler için çocuk listeleri (bağlı liste).
        var firstChild = new int[n];
        var nextSibling = new int[n];
        Array.Fill(firstChild, -1);
        for (int i = 0; i < n; i++)
        {
            if (i == RootRecord || !IsDir(i) || t.Name[i] is null) continue;
            int p = t.Parent[i];
            if ((uint)p >= (uint)n || !IsDir(p) || p == i) continue;
            nextSibling[i] = firstChild[p];
            firstChild[p] = i;
        }

        // Kökten başlayarak DirNode'ları oluştur.
        var nodes = new DirNode?[n];
        var root = new DirNode(drive.RootPath, null);
        nodes[RootRecord] = root;
        var order = new List<int>(capacity: 1024) { RootRecord };
        bool excluding = ScanExclusions.Any;
        for (int k = 0; k < order.Count; k++)
        {
            int idx = order[k];
            var parentNode = nodes[idx]!;
            var kids = new List<DirNode>();
            for (int c = firstChild[idx]; c != -1; c = nextSibling[c])
            {
                if (nodes[c] is not null) continue; // döngü koruması
                if (excluding && ScanExclusions.IsExcluded(Path.Join(parentNode.FullPath, t.Name[c]))) continue;
                var child = new DirNode(t.Name[c]!, parentNode);
                nodes[c] = child;
                kids.Add(child);
                order.Add(c);
            }
            parentNode.Children = kids.ToArray();
        }

        // Dosyaları klasörlerine dağıt.
        var direct = new long[n];
        var directCount = new int[n];
        var cloud = new long[n];
        var extensions = new Dictionary<string, ExtensionStat>(StringComparer.OrdinalIgnoreCase);
        var top = new PriorityQueue<int, long>();
        long totalFiles = 0, totalBytes = 0;

        for (int i = 0; i < n; i++)
        {
            if ((t.Flags[i] & 3) != 1 || t.Name[i] is not { } name) continue; // kullanımda dosya
            int p = t.Parent[i];
            if ((uint)p >= (uint)n || nodes[p] is null) continue;

            long size = t.Size[i];
            if ((t.Attributes[i] & CloudOnlyMask) != 0)
            {
                cloud[p] += size;
                continue;
            }

            direct[p] += size;
            directCount[p]++;
            totalFiles++;
            totalBytes += size;

            var ext = Path.GetExtension(name).ToLowerInvariant();
            if (!extensions.TryGetValue(ext, out var stat))
                extensions[ext] = stat = new ExtensionStat { Extension = ext };
            stat.Bytes += size;
            stat.Count++;

            if (top.Count < topCount) top.Enqueue(i, size);
            else if (top.TryPeek(out _, out var min) && size > min) top.EnqueueDequeue(i, size);
        }
        ct.ThrowIfCancellationRequested();

        // Boyutları aşağıdan yukarı topla.
        for (int k = order.Count - 1; k >= 0; k--)
        {
            int idx = order[k];
            var node = nodes[idx]!;
            long size = direct[idx], files = directCount[idx], folders = node.Children.Length, cl = cloud[idx];
            foreach (var c in node.Children)
            {
                size += c.Size;
                files += c.FileCount;
                folders += c.FolderCount;
                cl += c.CloudOnlyBytes;
            }
            Array.Sort(node.Children, static (a, b) => b.Size.CompareTo(a.Size));
            node.DirectFileBytes = direct[idx];
            node.DirectFileCount = directCount[idx];
            node.Size = size;
            node.FileCount = files;
            node.FolderCount = folders;
            node.CloudOnlyBytes = cl;
        }

        progress.SetSnapshot(totalFiles, order.Count, totalBytes);

        var largest = top.UnorderedItems
            .Select(x => new FileEntry(
                Path.Join(nodes[t.Parent[x.Element]]!.FullPath, t.Name[x.Element]),
                t.Size[x.Element],
                t.LastWrite[x.Element] > 0 ? DateTime.FromFileTime(t.LastWrite[x.Element]) : DateTime.MinValue))
            .OrderByDescending(f => f.Size)
            .ToList();

        return new ScanResult
        {
            Drive = drive,
            Root = root,
            LargestFiles = largest,
            Extensions = extensions.Values.OrderByDescending(e => e.Bytes).ToList(),
            Duration = sw.Elapsed,
            InaccessibleFolders = 0,
            Method = "MFT (hızlı)",
        };
    }

    // ------------------------------------------------------------------ Windows çağrıları

    private static class Native
    {
        private const uint GENERIC_READ = 0x80000000;
        private const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, FILE_SHARE_DELETE = 4;
        private const uint OPEN_EXISTING = 3;
        private const uint FSCTL_GET_NTFS_VOLUME_DATA = 0x00090064;

        [StructLayout(LayoutKind.Sequential)]
        public struct NTFS_VOLUME_DATA_BUFFER
        {
            public long VolumeSerialNumber, NumberSectors, TotalClusters, FreeClusters, TotalReserved;
            public uint BytesPerSector, BytesPerCluster, BytesPerFileRecordSegment, ClustersPerFileRecordSegment;
            public long MftValidDataLength, MftStartLcn, Mft2StartLcn, MftZoneStart, MftZoneEnd;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr inBuf, int inSize,
            out NTFS_VOLUME_DATA_BUFFER outBuf, int outSize, out int returned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFilePointerEx(SafeFileHandle h, long distance, out long newPos, uint method);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern unsafe bool ReadFile(SafeFileHandle h, byte* buffer, int toRead, out int read, IntPtr overlapped);

        public static SafeFileHandle OpenVolume(string letter)
        {
            var h = CreateFile($@"\\.\{letter.TrimEnd('\\')}", GENERIC_READ,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (h.IsInvalid) throw new IOException(Loc.T("Sürücü açılamadı (yönetici yetkisi gerekir)."), Marshal.GetHRForLastWin32Error());
            return h;
        }

        public static NTFS_VOLUME_DATA_BUFFER GetVolumeData(SafeFileHandle h)
        {
            if (!DeviceIoControl(h, FSCTL_GET_NTFS_VOLUME_DATA, IntPtr.Zero, 0, out var data,
                    Marshal.SizeOf<NTFS_VOLUME_DATA_BUFFER>(), out _, IntPtr.Zero))
                throw new IOException(Loc.T("NTFS bilgisi alınamadı."), Marshal.GetHRForLastWin32Error());
            return data;
        }

        public static unsafe void Read(SafeFileHandle h, long offset, byte[] buffer, int count)
        {
            if (!SetFilePointerEx(h, offset, out _, 0))
                throw new IOException(Loc.T("Disk konumlandırılamadı."), Marshal.GetHRForLastWin32Error());
            fixed (byte* p = buffer)
            {
                int total = 0;
                while (total < count)
                {
                    if (!ReadFile(h, p + total, count - total, out int read, IntPtr.Zero) || read == 0)
                        throw new IOException(Loc.T("Disk okunamadı."), Marshal.GetHRForLastWin32Error());
                    total += read;
                }
            }
        }
    }
}
