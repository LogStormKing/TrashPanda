using TrashPanda.Core.Localization;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using Wpf.Ui.Controls;
using UiMessageBox = Wpf.Ui.Controls.MessageBox;
using UiMessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

namespace TrashPanda.App.Services;

public static class Dialogs
{
    /// <summary>Evet/Hayır onayı. Evet seçilirse true.</summary>
    public static async Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false)
    {
        var box = new UiMessageBox
        {
            Title = title,
            Content = new System.Windows.Controls.TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 460,
            },
            PrimaryButtonText = confirmText,
            PrimaryButtonAppearance = danger ? ControlAppearance.Danger : ControlAppearance.Primary,
            CloseButtonText = Loc.T("Vazgeç"),
            Owner = Application.Current.MainWindow,
        };
        var result = await box.ShowDialogAsync();
        return result == UiMessageBoxResult.Primary;
    }

    public static async Task InfoAsync(string title, string message)
    {
        var box = new UiMessageBox
        {
            Title = title,
            Content = new System.Windows.Controls.TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 460,
            },
            CloseButtonText = Loc.T("Tamam"),
            Owner = Application.Current.MainWindow,
        };
        await box.ShowDialogAsync();
    }
}

public static class Shell
{
    /// <summary>Dosya Gezgini'nde öğeyi seçili olarak gösterir.</summary>
    public static void ShowInExplorer(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (Directory.Exists(path) && Path.GetPathRoot(path) == path)
                Process.Start("explorer.exe", $"\"{path}\"");
            else
                Process.Start("explorer.exe", $"/select,\"{path}\"");
        }
        catch { }
    }

    /// <summary>Bir dosyayı, programı ya da "ms-settings:" adresini Windows'un varsayılan yoluyla açar.</summary>
    public static void Open(string target)
    {
        if (string.IsNullOrEmpty(target)) return;
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
    }

    /// <summary>Uygulamayı yönetici olarak yeniden başlatır. Kullanıcı UAC'yi reddederse false.</summary>
    public static bool RestartAsAdmin()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null) return false;
            Process.Start(new ProcessStartInfo(exe, SingleInstance.RestartArgument) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
            return true;
        }
        catch (Win32Exception)
        {
            return false; // kullanıcı iptal etti
        }
    }
}
