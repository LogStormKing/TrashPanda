using TrashPanda.Core.Localization;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;

namespace TrashPanda.Core.Programs;

public enum ProgramKind
{
    /// <summary>Klasik masaüstü programı (kendi kaldırıcısı var).</summary>
    Desktop,
    /// <summary>Microsoft Store / MSIX paketi.</summary>
    Store,
}

public sealed record InstalledProgram
{
    public ProgramKind Kind { get; init; } = ProgramKind.Desktop;

    /// <summary>Store uygulamaları için paket tam adı (kaldırmada kullanılır).</summary>
    public string? PackageFullName { get; init; }

    /// <summary>true: boyut klasörler ölçülerek bulundu; false: programın bildirdiği tahmin.</summary>
    public bool SizeIsMeasured { get; init; }

    /// <summary>Doluysa: kaldırmadan önce kullanıcıya gösterilecek ek uyarı (Windows bileşeni vb.).</summary>
    public string? Warning { get; init; }

    public required string Name { get; init; }
    public string? Publisher { get; init; }
    public string? Version { get; init; }
    public DateTime? InstallDate { get; init; }

    /// <summary>Programın kayıt defterine yazdığı tahmini boyut (bayt). 0 = bilinmiyor.</summary>
    public long EstimatedBytes { get; init; }

    public string? InstallLocation { get; init; }
    public string? UninstallString { get; init; }
    public string? QuietUninstallString { get; init; }

    /// <summary>"Tüm kullanıcılar" ya da "Bu kullanıcı".</summary>
    public required string Scope { get; init; }

    public bool CanUninstall => Kind == ProgramKind.Store
        ? !string.IsNullOrEmpty(PackageFullName)
        : !string.IsNullOrWhiteSpace(UninstallString);
}

/// <summary>Windows'un "Uygulamalar" listesinin kaynağı olan kayıt defteri anahtarlarını okur.</summary>
public static class InstalledPrograms
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static List<InstalledProgram> GetAll()
    {
        var list = new List<InstalledProgram>();
        Read(RegistryHive.LocalMachine, RegistryView.Registry64, Loc.T("Tüm kullanıcılar"), list);
        Read(RegistryHive.LocalMachine, RegistryView.Registry32, Loc.T("Tüm kullanıcılar"), list);
        Read(RegistryHive.CurrentUser, RegistryView.Registry64, Loc.T("Bu kullanıcı"), list);
        Read(RegistryHive.CurrentUser, RegistryView.Registry32, Loc.T("Bu kullanıcı"), list);

        // Aynı program birden fazla anahtarda görünebilir.
        return list
            .GroupBy(p => (p.Name.ToLowerInvariant(), (p.Version ?? "").ToLowerInvariant()))
            .Select(g => g.OrderByDescending(p => p.EstimatedBytes).First())
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static void Read(RegistryHive hive, RegistryView view, string scope, List<InstalledProgram> list)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var root = baseKey.OpenSubKey(UninstallKey);
            if (root is null) return;

            foreach (var subName in root.GetSubKeyNames())
            {
                try
                {
                    using var k = root.OpenSubKey(subName);
                    if (k is null) continue;

                    var name = (k.GetValue("DisplayName") as string)?.Trim();
                    if (string.IsNullOrEmpty(name)) continue;
                    if (k.GetValue("SystemComponent") is int sc && sc == 1) continue;
                    if (k.GetValue("ParentKeyName") is string) continue; // güncelleme/yama kayıtları
                    var release = k.GetValue("ReleaseType") as string ?? "";
                    if (release.Contains("Update", StringComparison.OrdinalIgnoreCase) ||
                        release.Contains("Hotfix", StringComparison.OrdinalIgnoreCase)) continue;

                    var uninstall = k.GetValue("UninstallString") as string;
                    var location = CleanPath(k.GetValue("InstallLocation") as string);

                    long estimated = k.GetValue("EstimatedSize") is int kb && kb > 0 ? kb * 1024L : 0;

                    list.Add(new InstalledProgram
                    {
                        Name = name,
                        Publisher = (k.GetValue("Publisher") as string)?.Trim(),
                        Version = (k.GetValue("DisplayVersion") as string)?.Trim(),
                        InstallDate = ParseDate(k.GetValue("InstallDate") as string),
                        EstimatedBytes = estimated,
                        InstallLocation = location,
                        UninstallString = uninstall,
                        QuietUninstallString = k.GetValue("QuietUninstallString") as string,
                        Scope = scope,
                    });
                }
                catch { }
            }
        }
        catch { }
    }

    private static string? CleanPath(string? p)
    {
        if (string.IsNullOrWhiteSpace(p)) return null;
        p = p.Trim().Trim('"').TrimEnd('\\');
        return p.Length >= 3 && Directory.Exists(p) ? p : null;
    }

    private static DateTime? ParseDate(string? s) =>
        DateTime.TryParseExact(s?.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>
    /// Programın kendi kaldırma aracını başlatır (gerekiyorsa Windows yönetici izni sorar).
    /// </summary>
    public static Process? StartUninstall(InstalledProgram program)
    {
        if (!program.CanUninstall) return null;
        var (exe, args) = SplitCommand(program.UninstallString!.Trim());

        // MsiExec /I = "değiştir" ekranı; kaldırma için /X kullanılır.
        if (Path.GetFileName(exe).Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(exe).Equals("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            args = System.Text.RegularExpressions.Regex.Replace(args, @"(?i)/I\s*\{", "/X{");
        }

        return Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });
    }

    internal static (string Exe, string Args) SplitCommand(string command)
    {
        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            if (end > 0) return (command[1..end], command[(end + 1)..].Trim());
        }

        int exeIdx = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
        {
            int cut = exeIdx + 4;
            return (command[..cut], command[cut..].Trim());
        }

        int space = command.IndexOf(' ');
        return space > 0 ? (command[..space], command[(space + 1)..]) : (command, "");
    }
}
