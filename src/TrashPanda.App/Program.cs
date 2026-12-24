using System.Runtime.CompilerServices;
using TrashPanda.App.Services;
using TrashPanda.Core.Util;

namespace TrashPanda.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (SecureExtraction.IsNeeded(AdminHelper.IsAdministrator(), SecureExtraction.IsSingleFile, args))
            return SecureExtraction.Relaunch(args);
        SecureExtraction.ForgetFolder();
        return RunApp();
    }

    /// <summary>Ayrı yöntem: WPF, yukarıdaki denetim bitmeden yüklenmesin.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunApp()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
