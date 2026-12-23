using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TrashPanda.Core.Drives;

/// <summary>
/// Sürücünün bilgisayara nasıl bağlı olduğunu söyler. Harici USB diskler Windows'ta
/// <see cref="DriveType.Fixed"/> göründüğü için yalnızca sürücü türüne bakmak yetmez.
/// </summary>
public static class DriveBus
{
    private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;
    private const int BusTypeOffset = 28; // STORAGE_DEVICE_DESCRIPTOR.BusType

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] inBuf, int inSize,
        byte[] outBuf, int outSize, out int returned, IntPtr overlapped);

    /// <summary>Kesin olarak dahili bir sabit disk mi? USB, FireWire, SD kart, ağ ve öğrenilemeyenler için false.</summary>
    public static bool IsInternal(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            if (root is not { Length: 3 } || new DriveInfo(root).DriveType != DriveType.Fixed) return false;

            using var h = CreateFile($@"\\.\{root[..2]}", 0, 1 | 2 /*FILE_SHARE_READ|WRITE*/, IntPtr.Zero, 3 /*OPEN_EXISTING*/, 0, IntPtr.Zero);
            if (h.IsInvalid) return false;

            var query = new byte[12]; // StorageDeviceProperty, PropertyStandardQuery
            var descriptor = new byte[1024];
            if (!DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, query, query.Length, descriptor, descriptor.Length, out int returned, IntPtr.Zero) ||
                returned < BusTypeOffset + 4) return false;

            // 0 bilinmiyor, 4 FireWire, 7 USB, 12 SD, 13 MMC
            return BitConverter.ToInt32(descriptor, BusTypeOffset) is not (0 or 4 or 7 or 12 or 13);
        }
        catch { return false; }
    }
}
