using TrashPanda.Core.Localization;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace TrashPanda.App.Controls;

/// <summary>Doluluk yüzdesini halka olarak çizer; ortada yüzde yazar. %75 üstü turuncu, %90 üstü kırmızı.</summary>
public sealed class RingChart : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(RingChart),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeWidthProperty = DependencyProperty.Register(
        nameof(StrokeWidth), typeof(double), typeof(RingChart),
        new FrameworkPropertyMetadata(9.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>0–100.</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double StrokeWidth { get => (double)GetValue(StrokeWidthProperty); set => SetValue(StrokeWidthProperty, value); }

    private static readonly Brush Track = Freeze(new SolidColorBrush(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush Ok = Freeze(new SolidColorBrush(Color.FromRgb(0x3F, 0xB9, 0x8C)));
    private static readonly Brush Warn = Freeze(new SolidColorBrush(Color.FromRgb(0xF0, 0x9A, 0x3E)));
    private static readonly Brush Bad = Freeze(new SolidColorBrush(Color.FromRgb(0xE5, 0x56, 0x4B)));

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }

    protected override Size MeasureOverride(Size available) => new(84, 84);

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        double r = (size - StrokeWidth) / 2;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        double v = Math.Clamp(Value, 0, 100);

        dc.DrawEllipse(null, new Pen((Brush?)TryFindResource("BarTrackBrush") ?? Track, StrokeWidth), center, r, r);

        var brush = v >= 90 ? Bad : v >= 75 ? Warn : Ok;
        var pen = new Pen(brush, StrokeWidth) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (v >= 99.9)
        {
            dc.DrawEllipse(null, pen, center, r, r);
        }
        else if (v > 0.1)
        {
            double angle = v / 100 * 2 * Math.PI;
            var start = new Point(center.X, center.Y - r);
            var end = new Point(center.X + r * Math.Sin(angle), center.Y - r * Math.Cos(angle));
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(start, false, false);
                ctx.ArcTo(end, new Size(r, r), 0, v > 50, SweepDirection.Clockwise, true, false);
            }
            geo.Freeze();
            dc.DrawGeometry(null, pen, geo);
        }

        var text = new FormattedText(Loc.IsEnglish ? $"{v:0}%" : $"%{v:0}", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            size * 0.22, (Brush?)TryFindResource("TextFillColorPrimaryBrush") ?? Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
    }
}
