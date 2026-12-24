using TrashPanda.Core.Safety;

namespace TrashPanda.Core.Tests;

public class SafetyGuardTests
{
    private static string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
    private static string Local => F(Environment.SpecialFolder.LocalApplicationData);
    private static string AppData => Path.GetDirectoryName(Local)!;

    private static string Profile => F(Environment.SpecialFolder.UserProfile);
    private static string Users => Path.GetDirectoryName(F(Environment.SpecialFolder.UserProfile))!;

    public static TheoryData<string> Protected => new()
    {
        AppData,
        AppData + "\\",
        AppData.ToUpperInvariant(),
        AppData.Replace('\\', '/'),
        Path.Join(Local, "Temp", ".."),
        Local,
        F(Environment.SpecialFolder.ApplicationData),
        F(Environment.SpecialFolder.UserProfile),
        Path.GetDirectoryName(F(Environment.SpecialFolder.UserProfile))!,
        F(Environment.SpecialFolder.Desktop),
        F(Environment.SpecialFolder.MyDocuments),
        F(Environment.SpecialFolder.CommonApplicationData),
        F(Environment.SpecialFolder.Windows),
        Path.Join(F(Environment.SpecialFolder.Windows), "System32", "kernel32.dll"),
        Path.Join(F(Environment.SpecialFolder.ProgramFiles), "Program", "a.exe"),
        Path.GetPathRoot(Local)!,
        @"C:\pagefile.sys",
        @"C:\$Recycle.Bin",
        @"D:\System Volume Information",
        Path.Join(Users, "BaskaKullanici"),
        Path.Join(Users, "BaskaKullanici", "Documents", "a.docx"),
        F(Environment.SpecialFolder.UserProfile) + "X",
        Path.Join(Users, "Public"),
        Path.Join(F(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Crypto"),
        Path.Join(F(Environment.SpecialFolder.CommonApplicationData), "Package Cache"),
        Path.Join(Local, "Microsoft"),
        Path.Join(Local, "Packages"),
        Path.Join(AppData, "LocalLow"),
        Path.Join(F(Environment.SpecialFolder.ApplicationData), "Microsoft"),
        Path.Join(F(Environment.SpecialFolder.ApplicationData), "Microsoft", "Protect", "anahtar"),
        Path.Join(Local, "Microsoft", "Credentials"),
        @"C:\Boot",
        @"C:\EFI\Microsoft",
        @"C:\Recovery\WindowsRE",
        @"C:\$WinREAgent",
        @"D:\TrashPanda.Karantina",
        @"D:\TrashPanda.Karantina\0123456789ab\a.txt",
        Path.Join(Local, "TrashPanda", "Karantina", "0123456789ab"),
        Path.Join(Local, "TrashPanda"),
        Path.Join(Profile, "Downloads"),
        F(Environment.SpecialFolder.MyPictures),
        F(Environment.SpecialFolder.MyVideos),
        F(Environment.SpecialFolder.MyMusic),
        Path.Join(Profile, "OneDrive"),
        Path.Join(Profile, "Saved Games"),
        Path.Join(Profile, ".ssh"),
        Path.Join(Profile, ".ssh", "id_ed25519"),
        @"\\?\" + Path.Join(F(Environment.SpecialFolder.Windows), "System32", "kernel32.dll"),
        @"\\.\" + Path.Join(F(Environment.SpecialFolder.Windows), "System32", "kernel32.dll"),
        @"\\localhost\" + F(Environment.SpecialFolder.Windows).Replace(":", "$"),
        @"\\127.0.0.1\" + F(Environment.SpecialFolder.Windows).Replace(":", "$") + @"\System32\kernel32.dll",
        $@"\\{Environment.MachineName}\ADMIN$\System32\kernel32.dll",
        Path.Join(Local, "Bir.", "a.txt"),
        Path.Join(Local, "Bir "),
    };

    [Theory]
    [MemberData(nameof(Protected))]
    public void Critical_paths_are_protected(string path) => Assert.NotNull(SafetyGuard.GetProtectionReason(path));

    public static TheoryData<string> Allowed => new()
    {
        Path.Join(Local, "BirProgram"),
        Path.Join(F(Environment.SpecialFolder.Desktop), "eski.zip"),
        F(Environment.SpecialFolder.Windows) + ".old",
        Path.Join(Users, "Public", "Videos", "a.mp4"),
        Path.Join(Local, "Microsoft", "Teams"),
        Path.Join(F(Environment.SpecialFolder.CommonApplicationData), "BirProgram"),
        @"D:\Boot2",
        @"D:\oyun\Boot",
        @"D:\TrashPanda.Karantina-yedek",
        AppData + "2",
        @"D:\Oyunlar",
        Path.Join(Profile, "Downloads", "kurulum.exe"),
        Path.Join(F(Environment.SpecialFolder.MyPictures), "eski", "a.jpg"),
        Path.Join(Local, ".gizli", "a.b.txt"),
        @"\\sunucu-yok-1234\C$\Windows\a.txt",
    };

    [Theory]
    [MemberData(nameof(Allowed))]
    public void Ordinary_paths_can_be_deleted(string path) => Assert.Null(SafetyGuard.GetProtectionReason(path));
}
