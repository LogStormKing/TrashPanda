using TrashPanda.Core.Localization;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using TrashPanda.Core.Junk;
using TrashPanda.Core.Util;

namespace TrashPanda.App.Converters;

public sealed class BytesConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is long l ? SizeFormatter.Format(l) : value is int i ? SizeFormatter.Format(i) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class CountConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is long l ? SizeFormatter.Count(l) : value is int i ? SizeFormatter.Count(i) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool b = value is bool v && v;
        if (Invert) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is bool b ? !b : value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is bool b ? !b : value;
}

public sealed class RiskToBrushConverter : IValueConverter
{
    private static readonly Brush Safe = Freeze(new SolidColorBrush(Color.FromRgb(0x3F, 0xB9, 0x50)));
    private static readonly Brush Caution = Freeze(new SolidColorBrush(Color.FromRgb(0xE3, 0xA0, 0x08)));

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is RiskLevel.Caution ? Caution : Safe;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class RiskToTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is RiskLevel.Caution ? Loc.T("Dikkat") : Loc.T("Güvenli");

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class VerdictToBrushConverter : IValueConverter
{
    private static readonly Brush Green = Freeze(new SolidColorBrush(Color.FromRgb(0x3F, 0xB9, 0x50)));
    private static readonly Brush Yellow = Freeze(new SolidColorBrush(Color.FromRgb(0xE3, 0xA0, 0x08)));
    private static readonly Brush Red = Freeze(new SolidColorBrush(Color.FromRgb(0xE5, 0x53, 0x4B)));
    private static readonly Brush Blue = Freeze(new SolidColorBrush(Color.FromRgb(0x4C, 0x9A, 0xFF)));

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        TrashPanda.Core.Knowledge.Verdict.Deletable => Green,
        TrashPanda.Core.Knowledge.Verdict.Caution => Yellow,
        TrashPanda.Core.Knowledge.Verdict.Keep => Red,
        _ => Blue,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class HealthToBrushConverter : IValueConverter
{
    private static readonly Brush Green = Freeze(new SolidColorBrush(Color.FromRgb(0x3F, 0xB9, 0x50)));
    private static readonly Brush Yellow = Freeze(new SolidColorBrush(Color.FromRgb(0xE3, 0xA0, 0x08)));
    private static readonly Brush Red = Freeze(new SolidColorBrush(Color.FromRgb(0xE5, 0x53, 0x4B)));
    private static readonly Brush Gray = Freeze(new SolidColorBrush(Color.FromRgb(0x90, 0x90, 0x90)));

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        TrashPanda.Core.Health.HealthLevel.Good => Green,
        TrashPanda.Core.Health.HealthLevel.Warning => Yellow,
        TrashPanda.Core.Health.HealthLevel.Bad => Red,
        _ => Gray,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Null olmayan değeri görünür yapar (Nullable sayılar için).</summary>
public sealed class NotNullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is null or "" ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Sol menü: sayfa numarası parametreye eşitse seçili. Seçilince o numarayı geri yazar.</summary>
public sealed class IndexEqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int i && int.TryParse(parameter?.ToString(), out var p) && i == p;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true && int.TryParse(parameter?.ToString(), out var p) ? p : Binding.DoNothing;
}
