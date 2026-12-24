using Microsoft.Win32;
using TrashPanda.Core.Localization;

namespace TrashPanda.Core.Junk;

internal static class WindowsUpdateState
{
    private static readonly string[] PendingKeys =
    [
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending",
    ];

    /// <summary>İndirilmiş ama kurulumu bitmemiş güncelleme varsa açıklaması; o zaman indirme önbelleği hâlâ gereklidir.</summary>
    public static string? BlockedReason()
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            foreach (var path in PendingKeys)
                using (var key = machine.OpenSubKey(path))
                    if (key is not null)
                        return Loc.T("Kurulumu bitmemiş bir Windows güncellemesi var. Bilgisayarı yeniden başlattıktan sonra temizleyin.");
        }
        catch { }
        return null;
    }
}
