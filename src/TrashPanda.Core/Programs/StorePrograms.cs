using TrashPanda.Core.Localization;
using TrashPanda.Core.Junk;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace TrashPanda.Core.Programs;

/// <summary>
/// Microsoft Store (MSIX/AppX) uygulamalarını Windows paket yöneticisinden okur ve kaldırır.
/// Yalnızca mevcut kullanıcının paketlerine bakılır; yönetici izni gerekmez.
/// </summary>
public static class StorePrograms
{
    // Kaldırılabilen ama Windows'un parçası olan paketler: kaldırılırsa Store, oyunlar,
    // widget'lar ya da dil ayarları bozulabilir.
    private static readonly string[] WindowsComponentPrefixes =
    [
        "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller",
        "Microsoft.GamingServices", "Microsoft.XboxIdentityProvider", "Microsoft.Xbox.TCUI",
        "Microsoft.XboxGameOverlay", "Microsoft.XboxGamingOverlay", "Microsoft.XboxSpeechToTextOverlay",
        "MicrosoftWindows.Client.WebExperience", "Microsoft.LanguageExperiencePack", "Microsoft.SecHealthUI",
        "Microsoft.Windows.", "MicrosoftWindows.", "Microsoft.WindowsAppRuntime", "Microsoft.UI.Xaml",
        "Microsoft.VCLibs", "Microsoft.NET.", "Microsoft.WebpImageExtension", "Microsoft.HEIFImageExtension",
        "Microsoft.HEVCVideoExtension", "Microsoft.VP9VideoExtensions", "Microsoft.WebMediaExtensions",
        "Microsoft.RawImageExtension", "Microsoft.AV1VideoExtension", "Microsoft.MPEG2VideoExtension",
        "Microsoft.ApplicationCompatibilityEnhancements", "Microsoft.OneDriveSync", "Microsoft.Winget",
    ];

    private static string? GetWarning(string packageName)
    {
        foreach (var p in WindowsComponentPrefixes)
            if (packageName.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                return Loc.T("Bu bir Windows bileşenidir. Kaldırılırsa Microsoft Store, oyunlar, medya dosyalarının açılması ya da başka Windows özellikleri düzgün çalışmayabilir.");
        return null;
    }

    public static List<InstalledProgram> GetAll(CancellationToken ct = default)
    {
        IEnumerable<Package> packages;
        try
        {
            packages = new PackageManager().FindPackagesForUser(string.Empty).ToList();
        }
        catch
        {
            return [];
        }

        var candidates = new List<(Package Pkg, string Family)>();
        foreach (var p in packages)
        {
            try
            {
                // Çalışma zamanı kütüphaneleri, dil paketleri ve Windows'un kaldırılamaz
                // sistem bileşenleri listelenmez.
                if (p.IsFramework || p.IsResourcePackage) continue;
                if (p.SignatureKind == PackageSignatureKind.System) continue;
                candidates.Add((p, p.Id.FamilyName));
            }
            catch { }
        }

        // Paket paketi (bundle) ve ana paket aynı uygulama için iki kez görünebilir.
        var unique = candidates
            .GroupBy(c => c.Family, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(c => SafeIsBundle(c.Pkg) ? 1 : 0).First())
            .ToList();

        var result = new InstalledProgram?[unique.Count];
        Parallel.For(0, unique.Count, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 4 }, i =>
        {
            result[i] = ToProgram(unique[i].Pkg, unique[i].Family, ct);
        });

        return result.OfType<InstalledProgram>().ToList();
    }

    private static bool SafeIsBundle(Package p)
    {
        try { return p.IsBundle; } catch { return false; }
    }

    private static InstalledProgram? ToProgram(Package p, string family, CancellationToken ct)
    {
        try
        {
            var name = SafeGet(() => p.DisplayName);
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                name = p.Id.Name;

            var v = p.Id.Version;
            var location = SafeGet(() => p.InstalledPath);

            // Boyut = uygulama dosyaları + uygulamanın kullanıcı verileri (%LOCALAPPDATA%\Packages\...)
            long size = 0;
            if (!string.IsNullOrEmpty(location) && Directory.Exists(location))
                size += JunkScanner.MeasureDirectory(location, ct).Size;

            var dataDir = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", family);
            if (Directory.Exists(dataDir))
                size += JunkScanner.MeasureDirectory(dataDir, ct).Size;

            DateTime? installed = null;
            try { installed = p.InstalledDate.LocalDateTime; } catch { }

            return new InstalledProgram
            {
                Kind = ProgramKind.Store,
                PackageFullName = p.Id.FullName,
                Name = name.Trim(),
                Publisher = SafeGet(() => p.PublisherDisplayName)?.Trim(),
                Version = $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}",
                InstallDate = installed,
                EstimatedBytes = size,
                SizeIsMeasured = true,
                InstallLocation = string.IsNullOrEmpty(location) ? null : location,
                Scope = Loc.T("Bu kullanıcı"),
                Warning = GetWarning(p.Id.Name),
            };
        }
        catch
        {
            return null;
        }
    }

    private static string? SafeGet(Func<string> get)
    {
        try { return get(); } catch { return null; }
    }

    /// <summary>Store uygulamasını mevcut kullanıcı için kaldırır.</summary>
    /// <returns>Başarılıysa null, değilse hata açıklaması.</returns>
    public static async Task<string?> RemoveAsync(string packageFullName)
    {
        try
        {
            var result = await new PackageManager().RemovePackageAsync(packageFullName).AsTask();
            if (result.ExtendedErrorCode is null || result.ExtendedErrorCode.HResult == 0) return null;
            return string.IsNullOrWhiteSpace(result.ErrorText) ? result.ExtendedErrorCode.Message : result.ErrorText;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}
