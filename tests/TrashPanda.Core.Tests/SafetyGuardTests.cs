using TrashPanda.Core.Safety;

namespace TrashPanda.Core.Tests;

public class SafetyGuardTests
{
    private static string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
    private static string Local => F(Environment.SpecialFolder.LocalApplicationData);
    private static string AppData => Path.GetDirectoryName(Local)!;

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
    };

    [Theory]
    [MemberData(nameof(Protected))]
    public void Critical_paths_are_protected(string path) => Assert.NotNull(SafetyGuard.GetProtectionReason(path));

    public static TheoryData<string> Allowed => new()
    {
        Path.Join(Local, "BirProgram"),
        Path.Join(F(Environment.SpecialFolder.Desktop), "eski.zip"),
        F(Environment.SpecialFolder.UserProfile) + "X",
        F(Environment.SpecialFolder.Windows) + ".old",
        AppData + "2",
        @"D:\Oyunlar",
    };

    [Theory]
    [MemberData(nameof(Allowed))]
    public void Ordinary_paths_can_be_deleted(string path) => Assert.Null(SafetyGuard.GetProtectionReason(path));
}
