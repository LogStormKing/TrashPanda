using TrashPanda.Core.Localization;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using TrashPanda.Core.Util;

namespace TrashPanda.App.Controls;

public sealed record UsagePoint(DateTime Time, long Used, long Total);
public sealed record UsageSeries(string Name, IReadOnlyList<UsagePoint> Points);

/// <summary>Sürücülerin zaman içindeki doluluk yüzdesini çizgi grafik olarak çizer.</summary>
public sealed class UsageChart : FrameworkElement
{
    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(
        nameof(Series), typeof(IReadOnlyList<UsageSeries>), typeof(UsageChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<UsageSeries>? Series
    {
        get => (IReadOnlyList<UsageSeries>?)GetValue(SeriesProperty);
        set => SetValue(SeriesProperty, value);
    }

    public static readonly DependencyProperty TextBrushProperty = BrushProperty(nameof(TextBrush), Brushes.White);
    public static readonly DependencyProperty MutedBrushProperty = BrushProperty(nameof(MutedBrush), Brushes.Gray);
    public static readonly DependencyProperty GridBrushProperty = BrushProperty(nameof(GridBrush), Brushes.Gray);

    private static DependencyProperty BrushProperty(string name, Brush fallback) => DependencyProperty.Register(
        name, typeof(Brush), typeof(UsageChart), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Renkler temadan gelir: açık temada beyaz yazı okunmaz.</summary>
    public Brush TextBrush { get => (Brush)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public Brush MutedBrush { get => (Brush)GetValue(MutedBrushProperty); set => SetValue(MutedBrushProperty, value); }
    public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    private static readonly Color[] Palette =
    [
        Color.FromRgb(0x4C, 0x9A, 0xFF), Color.FromRgb(0x3F, 0xB9, 0x50), Color.FromRgb(0xE3, 0xA0, 0x08),
        Color.FromRgb(0xD2, 0x6B, 0xD6), Color.FromRgb(0x2F, 0xC4, 0xC4), Color.FromRgb(0xE5, 0x53, 0x4B),
    ];

    private static readonly Typeface Font = new("Segoe UI");

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        var grid = new Pen(GridBrush, 1);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        var series = Series?.Where(s => s.Points.Count > 0).ToList();
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        if (series is null || series.Count == 0 || w < 100 || h < 60)
        {
            Text(dc, Loc.T("Grafik için tarama geçmişi gerekir."), new Point(8, h / 2 - 8), MutedBrush, dip);
            return;
        }

        const double left = 44, right = 12, top = 10, bottom = 42;
        var plot = new Rect(left, top, w - left - right, h - top - bottom);

        // Y ekseni: doluluk yüzdesi; aralığı verilere göre daralt.
        var pcts = series.SelectMany(s => s.Points.Select(p => p.Total > 0 ? p.Used * 100.0 / p.Total : 0)).ToList();
        double minY = Math.Max(0, Math.Floor((pcts.Min() - 5) / 10) * 10), maxY = Math.Min(100, Math.Ceiling((pcts.Max() + 5) / 10) * 10);
        if (maxY - minY < 10) maxY = Math.Min(100, minY + 10);

        var times = series.SelectMany(s => s.Points.Select(p => p.Time)).ToList();
        DateTime t0 = times.Min(), t1 = times.Max();
        double span = Math.Max(1, (t1 - t0).TotalSeconds);

        double X(DateTime t) => times.Count == 1 || t0 == t1 ? plot.Left + plot.Width / 2 : plot.Left + (t - t0).TotalSeconds / span * plot.Width;
        double Y(double pct) => plot.Bottom - (pct - minY) / (maxY - minY) * plot.Height;

        double step = Math.Max(5, Math.Ceiling((maxY - minY) / 4 / 5) * 5);
        maxY = minY + step * Math.Ceiling((maxY - minY) / step);
        for (double v = minY; v <= maxY + 0.1; v += step)
        {
            dc.DrawLine(grid, new Point(plot.Left, Y(v)), new Point(plot.Right, Y(v)));
            Text(dc, $"%{v:0}", new Point(4, Y(v) - 8), MutedBrush, dip);
        }
        Text(dc, t0.ToString("dd.MM.yyyy"), new Point(plot.Left, plot.Bottom + 4), MutedBrush, dip);
        if (t1 != t0) Text(dc, t1.ToString("dd.MM.yyyy"), new Point(plot.Right - 62, plot.Bottom + 4), MutedBrush, dip);

        double legendX = plot.Left;
        for (int i = 0; i < series.Count; i++)
        {
            var s = series[i];
            var brush = Freeze(new SolidColorBrush(Palette[i % Palette.Length]));
            var pen = Freeze(new Pen(brush, 2) { LineJoin = PenLineJoin.Round });
            var pts = s.Points.Select(p => new Point(X(p.Time), Y(p.Total > 0 ? p.Used * 100.0 / p.Total : 0))).ToList();

            if (pts.Count > 1)
            {
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(pts[0], false, false);
                    ctx.PolyLineTo(pts.Skip(1).ToList(), true, true);
                }
                geo.Freeze();
                dc.DrawGeometry(null, pen, geo);
            }
            foreach (var p in pts) dc.DrawEllipse(brush, null, p, 3, 3);

            var last = s.Points[^1];
            var label = $"{s.Name}  {SizeFormatter.Format(last.Used)} / {SizeFormatter.Format(last.Total)}";
            dc.DrawRectangle(brush, null, new Rect(legendX, h - 14, 10, 10));
            var ft = Text(dc, label, new Point(legendX + 14, h - 18), TextBrush, dip);
            legendX += ft.Width + 34;
        }
    }

    private static FormattedText Text(DrawingContext dc, string s, Point at, Brush brush, double dip)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, 11, brush, dip);
        dc.DrawText(ft, at);
        return ft;
    }
}
