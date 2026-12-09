using TrashPanda.Core.Localization;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TrashPanda.Core.Health;

/// <summary>NVMe "SMART / Health Information" kaydı (log sayfası 02h).</summary>
public sealed record NvmeHealthLog(
    byte CriticalWarning,
    int TemperatureC,
    int AvailableSpare,
    int AvailableSpareThreshold,
    int PercentageUsed,
    long DataUnitsRead,
    long DataUnitsWritten,
    long PowerCycles,
    long PowerOnHours,
    long UnsafeShutdowns,
    long MediaErrors,
    long ErrorLogEntries)
{
    /// <summary>NVMe'de bir "veri birimi" 1000 × 512 bayttır.</summary>
    public long BytesWritten => DataUnitsWritten * 512_000;
    public long BytesRead => DataUnitsRead * 512_000;
}

/// <summary>
/// NVMe diskin sağlık kaydını Windows'un depolama sürücüsünden (stornvme) doğrudan okur.
/// WMI sayaçları bazı NVMe disklerde boş ya da eksik geldiği için daha güvenilirdir. Yönetici yetkisi gerekir.
/// </summary>
public static class NvmeSmart
{
    private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;
    private const int StorageDeviceProtocolSpecificProperty = 50;
    private const int PropertyStandardQuery = 0;
    private const int ProtocolTypeNvme = 3;
    private const int NVMeDataTypeLogPage = 2;
    private const int NVME_LOG_PAGE_HEALTH_INFO = 2;
    private const int ProtocolDataSize = 40; // STORAGE_PROTOCOL_SPECIFIC_DATA
    private const int LogSize = 512;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] inBuf, int inSize,
        byte[] outBuf, int outSize, out int returned, IntPtr overlapped);

    private static SafeFileHandle Open(int disk, uint access) =>
        CreateFile($@"\\.\PhysicalDrive{disk}", access, 1 | 2 /*FILE_SHARE_READ|WRITE*/, IntPtr.Zero, 3 /*OPEN_EXISTING*/, 0, IntPtr.Zero);

    /// <summary>Okunamazsa null (yönetici değil, NVMe değil ya da sürücü desteklemiyor).</summary>
    public static NvmeHealthLog? Read(int diskNumber)
    {
        try
        {
            // Önce okuma/yazma yetkisiyle (yönetici), olmazsa yetkisiz tutamaçla dene: bazı sürücüler buna da yanıt verir.
            var h = Open(diskNumber, 0x80000000 | 0x40000000);
            if (h.IsInvalid) { h.Dispose(); h = Open(diskNumber, 0); }
            using var handle = h;
            if (h.IsInvalid) return null;

            // STORAGE_PROPERTY_QUERY { PropertyId, QueryType, STORAGE_PROTOCOL_SPECIFIC_DATA, veri alanı }
            int size = 8 + ProtocolDataSize + LogSize;
            var buf = new byte[size];
            var s = buf.AsSpan();
            BinaryPrimitives.WriteInt32LittleEndian(s[0..], StorageDeviceProtocolSpecificProperty);
            BinaryPrimitives.WriteInt32LittleEndian(s[4..], PropertyStandardQuery);
            var p = s[8..];
            BinaryPrimitives.WriteInt32LittleEndian(p[0..], ProtocolTypeNvme);
            BinaryPrimitives.WriteInt32LittleEndian(p[4..], NVMeDataTypeLogPage);
            BinaryPrimitives.WriteInt32LittleEndian(p[8..], NVME_LOG_PAGE_HEALTH_INFO);
            BinaryPrimitives.WriteInt32LittleEndian(p[12..], 0);
            BinaryPrimitives.WriteInt32LittleEndian(p[16..], ProtocolDataSize); // ProtocolDataOffset
            BinaryPrimitives.WriteInt32LittleEndian(p[20..], LogSize);          // ProtocolDataLength

            var outBuf = new byte[size];
            if (!DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, buf, size, outBuf, size, out _, IntPtr.Zero))
                return null;

            // Çıkış: STORAGE_PROTOCOL_DATA_DESCRIPTOR { Version, Size, STORAGE_PROTOCOL_SPECIFIC_DATA } + veri
            var o = outBuf.AsSpan();
            int dataOffset = BinaryPrimitives.ReadInt32LittleEndian(o[(8 + 16)..]);
            int dataLength = BinaryPrimitives.ReadInt32LittleEndian(o[(8 + 20)..]);
            if (dataLength < LogSize || 8 + dataOffset + LogSize > o.Length) return null;
            var log = o.Slice(8 + dataOffset, LogSize);

            static long U64(ReadOnlySpan<byte> l, int at) => (long)Math.Min(BinaryPrimitives.ReadUInt64LittleEndian(l[at..]), long.MaxValue);
            int kelvin = BinaryPrimitives.ReadUInt16LittleEndian(log[1..]);

            return new NvmeHealthLog(
                CriticalWarning: log[0],
                TemperatureC: kelvin > 0 ? kelvin - 273 : 0,
                AvailableSpare: log[3],
                AvailableSpareThreshold: log[4],
                PercentageUsed: log[5],
                DataUnitsRead: U64(log, 32),
                DataUnitsWritten: U64(log, 48),
                PowerCycles: U64(log, 112),
                PowerOnHours: U64(log, 128),
                UnsafeShutdowns: U64(log, 144),
                MediaErrors: U64(log, 160),
                ErrorLogEntries: U64(log, 176));
        }
        catch
        {
            return null;
        }
    }

    public static IEnumerable<string> DescribeWarning(byte w)
    {
        if ((w & 0x01) != 0) yield return Loc.T("Yedek alan eşiğin altına düştü");
        if ((w & 0x02) != 0) yield return Loc.T("Sıcaklık sınırın dışında");
        if ((w & 0x04) != 0) yield return Loc.T("Disk güvenilirliği düştü (çok fazla hata)");
        if ((w & 0x08) != 0) yield return Loc.T("Disk salt okunur moda geçti");
        if ((w & 0x10) != 0) yield return Loc.T("Geçici bellek yedekleme hatası");
    }
}
