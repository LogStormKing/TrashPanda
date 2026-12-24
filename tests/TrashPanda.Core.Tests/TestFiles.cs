using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using TrashPanda.Core.Logging;

namespace TrashPanda.Core.Tests;

/// <summary>Testlerin ortak kurduğu özel durumlar: bağlantılar, erişim engeli, geçici silme günlüğü.</summary>
internal static class TestFiles
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string link, string existing, IntPtr security);

    public static void HardLink(string link, string existing) => Assert.True(CreateHardLink(link, existing, IntPtr.Zero));

    public static void Junction(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true })!;
        p.WaitForExit();
        Assert.True(Directory.Exists(link), "junction oluşturulamadı");
    }

    /// <summary>Sonu nokta ya da boşlukla biten adlar yalnızca \\?\ önekiyle oluşturulabilir.</summary>
    public static string RawFile(string folder, string name)
    {
        Directory.CreateDirectory(@"\\?\" + folder);
        var file = $@"{folder}\{name}";
        File.WriteAllBytes(@"\\?\" + file, new byte[10]);
        return file;
    }

    /// <summary>Bu kullanıcıya verilen hakkı yasaklar; dönen nesne kapatılınca yasak kalkar.</summary>
    public static IDisposable Deny(string path, FileSystemRights rights)
    {
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, rights, AccessControlType.Deny);
        void Change(bool add)
        {
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            FileSystemSecurity acl = info is DirectoryInfo d ? d.GetAccessControl(AccessControlSections.Access) : ((FileInfo)info).GetAccessControl(AccessControlSections.Access);
            if (add) acl.AddAccessRule(rule); else acl.RemoveAccessRule(rule);
            if (info is DirectoryInfo dir) dir.SetAccessControl((DirectorySecurity)acl); else ((FileInfo)info).SetAccessControl((FileSecurity)acl);
        }
        Change(add: true);
        return new Undo(() => { if (Directory.Exists(path) || File.Exists(path)) Change(add: false); });
    }

    /// <summary>Silme günlüğünü geçici klasöre yazdırır; gerçek günlük değişmez.</summary>
    public static IDisposable TemporaryLog(TempDir t)
    {
        var original = DeletionLog.FilePath;
        DeletionLog.FilePath = Path.Combine(t.Path, "log.jsonl");
        return new Undo(() => DeletionLog.FilePath = original);
    }

    private sealed class Undo(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
