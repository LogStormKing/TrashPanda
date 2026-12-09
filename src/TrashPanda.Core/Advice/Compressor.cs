using TrashPanda.Core.Localization;
using System.Diagnostics;

namespace TrashPanda.Core.Advice;

/// <summary>Windows'un compact.exe aracıyla bir klasörü şeffaf olarak sıkıştırır (WOF / XPRESS8K).</summary>
public static class Compressor
{
    public sealed record Result(bool Success, long FreedBytes, string Message);

    public static async Task<Result> CompressAsync(string folder, IProgress<string>? progress, CancellationToken ct)
    {
        if (!Directory.Exists(folder)) return new Result(false, 0, Loc.T("Klasör bulunamadı."));
        var drive = new DriveInfo(Path.GetPathRoot(folder)!);
        if (!string.Equals(drive.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
            return new Result(false, 0, Loc.T("Sıkıştırma yalnızca NTFS sürücülerde yapılabilir."));

        long freeBefore = drive.AvailableFreeSpace;
        var psi = new ProcessStartInfo("compact.exe", $"/c /s:\"{folder.TrimEnd('\\')}\" /i /q /exe:xpress8k")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        using var p = Process.Start(psi)!;
        p.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) progress?.Report(e.Data.Trim()); };
        p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) progress?.Report(e.Data.Trim()); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        try
        {
            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // Yarım kalan sıkıştırma zararsızdır: sıkıştırılan dosyalar sıkıştırılmış kalır.
            try { p.Kill(entireProcessTree: true); } catch { }
            drive = new DriveInfo(drive.Name);
            return new Result(false, Math.Max(0, drive.AvailableFreeSpace - freeBefore), Loc.T("Sıkıştırma durduruldu."));
        }

        drive = new DriveInfo(drive.Name);
        long freed = Math.Max(0, drive.AvailableFreeSpace - freeBefore);
        return p.ExitCode == 0
            ? new Result(true, freed, Loc.T("Tamamlandı."))
            : new Result(freed > 0, freed, Loc.F("compact.exe {0} koduyla bitti; bazı dosyalar kullanımda olabilir.", p.ExitCode));
    }
}
