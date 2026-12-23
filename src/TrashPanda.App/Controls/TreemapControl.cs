using TrashPanda.Core.Localization;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TrashPanda.Core.Scanning;
using TrashPanda.Core.Util;

namespace TrashPanda.App.Controls;

public enum TreemapAction { ShowInExplorer, Recycle, Quarantine, DeletePermanent }

public sealed class TreemapActionEventArgs(DirNode node, TreemapAction action) : EventArgs
{
    public DirNode Node { get; } = node;
    public TreemapAction Action { get; } = action;
}

/// <summary>
/// Klasörleri boyutlarıyla orantılı dikdörtgenler olarak çizen "squarified treemap".
/// Her klasörün içi birkaç seviye iç içe gösterilir; tıklanan klasörün içine girilir.
/// </summary>
public sealed class TreemapControl : FrameworkElement
{
    private const int MaxDepth = 3;
    private const double HeaderHeight = 17;

    public static readonly DependencyProperty RootNodeProperty = DependencyProperty.Register(
        nameof(RootNode), typeof(DirNode), typeof(TreemapControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Değiştirildiğinde (silme sonrası) harita yeniden çizilir.</summary>
    public static readonly DependencyProperty VersionProperty = DependencyProperty.Register(
        nameof(Version), typeof(int), typeof(TreemapControl),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public DirNode? RootNode
    {
        get => (DirNode?)GetValue(RootNodeProperty);
        set => SetValue(RootNodeProperty, value);
    }

    public int Version
    {
        get => (int)GetValue(VersionProperty);
        set => SetValue(VersionProperty, value);
    }

    /// <summary>Bir klasöre tıklandı (içine girilmek isteniyor).</summary>
    public event EventHandler<DirNode>? NodeActivated;

    /// <summary>Sağ tık menüsünden bir işlem seçildi.</summary>
    public event EventHandler<TreemapActionEventArgs>? NodeAction;

    private sealed record Hit(Rect Rect, DirNode Owner, bool IsFiles, long Size, int Depth);

    private readonly List<Hit> _hits = [];
    private readonly ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };
    private Hit? _hover;

    private static readonly Typeface Font = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Pen Border = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(200, 20, 20, 24)), 1));
    private static readonly Pen HoverPen = Freeze(new Pen(Brushes.White, 2));

    private static Pen Freeze(Pen p) { p.Freeze(); return p; }

    public TreemapControl()
    {
        ToolTip = _tip;
        ToolTipService.SetInitialShowDelay(this, 150);
        ToolTipService.SetBetweenShowDelay(this, 0);
        Focusable = true;
        ClipToBounds = true;
    }

    // ------------------------------------------------------------------ Çizim

    private sealed record Item(DirNode Owner, DirNode? Dir, long Size, string Label);

    protected override void OnRender(DrawingContext dc)
    {
        _hits.Clear();
        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(28, 28, 32)), null, bounds);

        var root = RootNode;
        if (root is null || root.Size <= 0 || bounds.Width < 10 || bounds.Height < 10) return;

        var items = ItemsOf(root);
        var rects = Squarify(items, bounds);
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        for (int i = 0; i < rects.Count; i++)
        {
            double hue = (i * 137.508) % 360;
            DrawItem(dc, rects[i].Item, rects[i].Rect, hue, 0, dip);
        }

        if (_hover is not null)
            dc.DrawRectangle(null, HoverPen, _hover.Rect);
    }

    private void DrawItem(DrawingContext dc, Item item, Rect r, double hue, int depth, double dip)
    {
        if (r.Width < 1.5 || r.Height < 1.5) return;

        bool isFiles = item.Dir is null;
        var fill = new SolidColorBrush(Hsl(hue, isFiles ? 0.18 : 0.55, Math.Max(0.16, 0.42 - depth * 0.07)));
        dc.DrawRectangle(fill, Border, r);
        _hits.Add(new Hit(r, item.Dir ?? item.Owner, isFiles, item.Size, depth));

        bool canNest = item.Dir is { Children.Length: > 0 } && depth < MaxDepth && r.Width > 60 && r.Height > HeaderHeight + 24;
        if (canNest)
        {
            DrawText(dc, $"{item.Label}  {SizeFormatter.Format(item.Size)}", new Rect(r.X + 4, r.Y + 1, r.Width - 8, HeaderHeight), dip, 11);
            var inner = new Rect(r.X + 2, r.Y + HeaderHeight, Math.Max(0, r.Width - 4), Math.Max(0, r.Height - HeaderHeight - 2));
            foreach (var (child, childRect) in Squarify(ItemsOf(item.Dir!), inner))
                DrawItem(dc, child, childRect, hue, depth + 1, dip);
        }
        else if (r.Width > 46 && r.Height > 16)
        {
            DrawText(dc, item.Label, new Rect(r.X + 4, r.Y + 2, r.Width - 8, r.Height - 4), dip, 11);
            if (r.Height > 32)
                DrawText(dc, SizeFormatter.Format(item.Size), new Rect(r.X + 4, r.Y + 16, r.Width - 8, r.Height - 18), dip, 10, 0.75);
        }
    }

    private static void DrawText(DrawingContext dc, string text, Rect r, double dip, double size, double opacity = 1)
    {
        if (r.Width < 12 || r.Height < 10) return;
        var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, size,
            new SolidColorBrush(Color.FromArgb((byte)(255 * opacity), 255, 255, 255)), dip)
        {
            MaxTextWidth = r.Width,
            MaxTextHeight = Math.Max(1, r.Height),
            Trimming = TextTrimming.CharacterEllipsis,
            MaxLineCount = 1,
        };
        dc.DrawText(ft, r.TopLeft);
    }

    private static List<Item> ItemsOf(DirNode node)
    {
        var items = new List<Item>(node.Children.Length + 1);
        foreach (var c in node.Children)
            if (c.Size > 0) items.Add(new Item(node, c, c.Size, c.Name));
        if (node.DirectFileBytes > 0)
            items.Add(new Item(node, null, node.DirectFileBytes, Loc.F("Dosyalar ({0})", SizeFormatter.Count(node.DirectFileCount))));
        items.Sort((a, b) => b.Size.CompareTo(a.Size));
        return items;
    }

    // ------------------------------------------------------------------ Squarified yerleşim

    private static List<(Item Item, Rect Rect)> Squarify(List<Item> items, Rect bounds)
    {
        var result = new List<(Item, Rect)>(items.Count);
        double total = items.Sum(i => (double)i.Size);
        if (total <= 0 || bounds.Width <= 0 || bounds.Height <= 0) return result;

        double scale = bounds.Width * bounds.Height / total;
        var rect = bounds;
        int start = 0;

        while (start < items.Count && rect.Width > 0.5 && rect.Height > 0.5)
        {
            double side = Math.Min(rect.Width, rect.Height);
            int end = start;
            double rowArea = 0, worst = double.MaxValue;

            // Satıra eleman eklemek en kötü en/boy oranını kötüleştirene kadar ekle.
            while (end < items.Count)
            {
                double area = items[end].Size * scale;
                double newArea = rowArea + area;
                double newWorst = Worst(items, start, end, newArea, side, scale);
                if (end > start && newWorst > worst) break;
                rowArea = newArea;
                worst = newWorst;
                end++;
            }

            bool horizontal = rect.Width >= rect.Height; // satırı kısa kenar boyunca diz
            double thickness = rowArea / side;
            double pos = horizontal ? rect.Y : rect.X;
            for (int i = start; i < end; i++)
            {
                double length = items[i].Size * scale / thickness;
                var r = horizontal
                    ? new Rect(rect.X, pos, thickness, length)
                    : new Rect(pos, rect.Y, length, thickness);
                result.Add((items[i], r));
                pos += length;
            }

            rect = horizontal
                ? new Rect(rect.X + thickness, rect.Y, Math.Max(0, rect.Width - thickness), rect.Height)
                : new Rect(rect.X, rect.Y + thickness, rect.Width, Math.Max(0, rect.Height - thickness));
            start = end;
        }
        return result;
    }

    private static double Worst(List<Item> items, int start, int endInclusive, double rowArea, double side, double scale)
    {
        double max = items[start].Size * scale, min = items[endInclusive].Size * scale;
        double s2 = side * side, a2 = rowArea * rowArea;
        return Math.Max(s2 * max / a2, a2 / (s2 * Math.Max(min, 1e-9)));
    }

    // ------------------------------------------------------------------ Fare

    private Hit? HitAt(Point p)
    {
        for (int i = _hits.Count - 1; i >= 0; i--)
            if (_hits[i].Rect.Contains(p)) return _hits[i];
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = HitAt(e.GetPosition(this));
        if (ReferenceEquals(hit, _hover)) return;
        _hover = hit;
        InvalidateVisual();

        if (hit is null)
        {
            _tip.IsOpen = false;
            return;
        }
        var path = hit.Owner.FullPath;
        _tip.Content = hit.IsFiles
            ? Loc.F("{0}\nBu klasördeki dosyalar: {1}", path, SizeFormatter.Format(hit.Size))
            : Loc.F("{0}\n{1} · {2} dosya\nİçine girmek için tıklayın, işlemler için sağ tıklayın.", path, SizeFormatter.Format(hit.Size), SizeFormatter.Count(hit.Owner.FileCount));
        _tip.IsOpen = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        _tip.IsOpen = false;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var hit = HitAt(e.GetPosition(this));
        if (hit is null) return;
        // Dosya bloğuna tıklandıysa o klasöre gir; klasöre tıklandıysa o klasöre gir.
        var target = hit.Owner;
        if (target.Children.Length > 0 || target.DirectFileCount > 0)
            NodeActivated?.Invoke(this, target);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        var hit = HitAt(e.GetPosition(this));
        if (hit is null || hit.IsFiles) return;
        _tip.IsOpen = false;

        var node = hit.Owner;
        var menu = new ContextMenu();
        void Add(string header, TreemapAction action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => NodeAction?.Invoke(this, new TreemapActionEventArgs(node, action));
            menu.Items.Add(item);
        }
        menu.Items.Add(new MenuItem { Header = node.FullPath, IsEnabled = false });
        menu.Items.Add(new Separator());
        Add(Loc.T("Dosya Gezgini'nde göster"), TreemapAction.ShowInExplorer);
        Add(Loc.T("Karantinaya al"), TreemapAction.Quarantine);
        Add(Loc.T("Çöp Kutusu'na gönder"), TreemapAction.Recycle);
        Add(Loc.T("Kalıcı olarak sil…"), TreemapAction.DeletePermanent);
        menu.PlacementTarget = this;
        menu.IsOpen = true;
        e.Handled = true;
    }

    // ------------------------------------------------------------------ Renk

    private static Color Hsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s;
        double x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        double m = l - c / 2;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }
}
