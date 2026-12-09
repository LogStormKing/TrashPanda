using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace TrashPanda.App.Services;

/// <summary>Tema ve logodan gelen turuncu vurgu rengi.</summary>
public static class AppTheme
{
    public static readonly Color Accent = Color.FromRgb(0xF0, 0x9A, 0x3E);

    /// <param name="theme">"Dark", "Light" ya da "System".</param>
    public static void Apply(string theme)
    {
        var t = theme switch
        {
            "Light" => ApplicationTheme.Light,
            "System" => ApplicationThemeManager.GetSystemTheme() == SystemTheme.Light ? ApplicationTheme.Light : ApplicationTheme.Dark,
            _ => ApplicationTheme.Dark,
        };
        ApplicationThemeManager.Apply(t, WindowBackdropType.Mica, updateAccent: false);
        // Açık temada aynı turuncunun koyu tonu okunaklı kalır.
        var accent = t == ApplicationTheme.Light ? Color.FromRgb(0xC8, 0x6A, 0x12) : Accent;
        ApplicationAccentColorManager.Apply(accent, t);

        var res = System.Windows.Application.Current.Resources;
        res["MutedText"] = new SolidColorBrush(t == ApplicationTheme.Light ? Color.FromRgb(0x5F, 0x63, 0x68) : Color.FromRgb(0xA0, 0xA0, 0xA0));
        res["BarTrackBrush"] = new SolidColorBrush(t == ApplicationTheme.Light ? Color.FromArgb(0x22, 0, 0, 0) : Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
    }
}
