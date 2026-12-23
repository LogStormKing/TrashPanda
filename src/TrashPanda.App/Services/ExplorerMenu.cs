using TrashPanda.Core.Localization;
using Microsoft.Win32;

namespace TrashPanda.App.Services;

/// <summary>Dosya Gezgini'nde klasöre / sürücüye sağ tıklayınca "TrashPanda ile analiz et" öğesi (yalnızca bu kullanıcı için, HKCU).</summary>
public static class ExplorerMenu
{
    public const string Argument = "--analyze";
    private const string Key = "TrashPanda";

    private static readonly (string Root, string Placeholder)[] Targets =
    [
        (@"Software\Classes\Directory\shell", "%1"),
        (@"Software\Classes\Directory\Background\shell", "%V"),
        (@"Software\Classes\Drive\shell", "%1"),
    ];

    public static bool IsRegistered()
    {
        using var k = Registry.CurrentUser.OpenSubKey($@"{Targets[0].Root}\{Key}\command");
        var cmd = k?.GetValue(null) as string;
        return cmd is not null && Environment.ProcessPath is { } exe && cmd.Contains(exe, StringComparison.OrdinalIgnoreCase);
    }

    public static void Register()
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException(Loc.T("Uygulama yolu bulunamadı."));
        foreach (var (root, ph) in Targets)
        {
            using var k = Registry.CurrentUser.CreateSubKey($@"{root}\{Key}");
            k.SetValue("MUIVerb", Loc.T("TrashPanda ile analiz et"));
            k.SetValue("Icon", $"\"{exe}\",0");
            using var c = k.CreateSubKey("command");
            c.SetValue(null, $"\"{exe}\" {Argument} \"{ph}\"");
        }
    }

    public static void Unregister()
    {
        foreach (var (root, _) in Targets)
            Registry.CurrentUser.DeleteSubKeyTree($@"{root}\{Key}", throwOnMissingSubKey: false);
    }
}
