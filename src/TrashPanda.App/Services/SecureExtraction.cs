using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using TrashPanda.Core.Localization;
using TrashPanda.Core.Settings;

namespace TrashPanda.App.Services;

/// <summary>
/// Tek dosyalık exe, WPF'in yerel DLL'lerini açılışta %TEMP%\.net altına çıkarır. Oraya her program yazabildiği için
/// yönetici olarak açılan kopya, değiştirilmiş bir DLL'yi yönetici yetkisiyle yükleyebilirdi. Bu yüzden yönetici kopyası,
/// henüz hiçbir yerel DLL yüklenmeden, yalnızca yöneticilerin yazabildiği bir klasörle yeniden başlatılır.
/// </summary>
internal static class SecureExtraction
{
    /// <summary>Güvenli klasörle başlatılmış kopyayı belirtir.</summary>
    public const string Argument = "--secure-extraction";
    private const string FolderVariable = "DOTNET_BUNDLE_EXTRACT_BASE_DIR";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>
    /// Program tek dosyalık exe olarak mı yayınlandı? Derlemelerin o zaman diskte yeri yoktur. (Exe'nin yanındaki dosyalara
    /// bakılsaydı oraya konan bir TrashPanda.dll bu korumayı kapatabilirdi.)
    /// </summary>
    public static bool IsSingleFile
    {
        [UnconditionalSuppressMessage("SingleFile", "IL3000", Justification = "Boş dönmesi tam olarak aranan bilgi.")]
        get => typeof(SecureExtraction).Assembly.Location.Length == 0;
    }

    public static bool IsNeeded(bool isAdmin, bool isSingleFile, IReadOnlyList<string> args) =>
        isAdmin && isSingleFile && !args.Contains(Argument);

    public static DirectorySecurity AdminsOnly()
    {
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var acl = new DirectorySecurity();
        acl.SetOwner(administrators);
        acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in new[] { administrators, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
            acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        return acl;
    }

    /// <summary>Uygulamayı güvenli klasörle başlatır, kapanmasını bekler ve klasörü siler. Çıkış kodunu döndürür.</summary>
    public static int Relaunch(IReadOnlyList<string> args)
    {
        var folder = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", $"TrashPanda-{Guid.NewGuid():N}");
        try
        {
            new DirectoryInfo(folder).Create(AdminsOnly());
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            start.ArgumentList.Add(Argument);
            foreach (var a in args) start.ArgumentList.Add(a);
            start.Environment[FolderVariable] = folder;

            using var process = Process.Start(start)!;
            AllowSetForegroundWindow(process.Id);
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Exception ex)
        {
            // Güvensiz klasörle devam edilmez. WPF burada kullanılamaz: DLL'lerini tam da o klasörden yüklerdi.
            Loc.Init(AppSettings.Load().Language);
            MessageBoxW(IntPtr.Zero, Loc.T("TrashPanda yönetici olarak güvenli biçimde başlatılamadı:\n\n") + ex.Message, "TrashPanda", 0x10);
            return 1;
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch { }
        }
    }

    /// <summary>Bu kopyanın açacağı başka .NET programları dosyalarını bizim klasörümüze çıkarmasın.</summary>
    public static void ForgetFolder() => Environment.SetEnvironmentVariable(FolderVariable, null);
}
