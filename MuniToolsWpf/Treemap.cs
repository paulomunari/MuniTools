using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MuniTools;

public class Treemap : FrameworkElement
{
    DNode _cur;
    readonly List<(Rect r, DNode n)> _rects = new();
    public event Action<DNode> Navigate;
    static readonly Color[] Pal = {
        Color.FromRgb(76,141,255), Color.FromRgb(61,214,140), Color.FromRgb(245,160,60), Color.FromRgb(170,110,255),
        Color.FromRgb(255,92,110), Color.FromRgb(50,200,210), Color.FromRgb(230,200,70), Color.FromRgb(240,110,190)
    };

    public Treemap() { ToolTip = new ToolTip(); ToolTipService.SetInitialShowDelay(this, 200); Cursor = Cursors.Hand; }

    public void Show(DNode n) { _cur = n; InvalidateVisual(); }

    /// Solta as pastas guardadas (fora da tela, o OnRender não roda para limpar a lista).
    public void Clear() { _rects.Clear(); if (ToolTip is ToolTip t) t.Content = null; Show(null); }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var hit = Hit(e.GetPosition(this));
        while (hit != null && hit.Parent != _cur && hit.Parent != null) hit = hit.Parent;
        if (hit is { IsDir: true, Children.Count: > 0 }) Navigate?.Invoke(hit);
    }
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { if (_cur?.Parent != null) Navigate?.Invoke(_cur.Parent); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        var h = Hit(e.GetPosition(this));
        if (ToolTip is ToolTip t) t.Content = h == null ? null : $"{(h.IsGroup ? h.Name + " em " : "")}{h.Path}\n{Util.Size(h.Size)}";
    }
    DNode Hit(Point p) => _rects.LastOrDefault(x => x.r.Contains(p)).n;

    protected override void OnRender(DrawingContext dc)
    {
        _rects.Clear();
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(20, 21, 25)), null, new Rect(RenderSize));
        if (_cur != null) Layout(dc, _cur, new Rect(0, 0, ActualWidth, ActualHeight), 0, -1);
    }

    void Layout(DrawingContext dc, DNode n, Rect area, int depth, int colorIdx)
    {
        var items = n.Children.Where(c => c.Size > 0).ToList();
        if (items.Count == 0 || area.Width < 4 || area.Height < 4) return;
        double total = items.Sum(c => (double)c.Size);
        var rects = new List<Rect>();
        Squarify(items.Select(c => c.Size * area.Width * area.Height / total).ToList(), area, rects);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (int i = 0; i < items.Count; i++)
        {
            var c = items[i]; var r = rects[i];
            if (r.Width < 1 || r.Height < 1) continue;
            int ci = colorIdx >= 0 ? colorIdx : i % Pal.Length;
            var col = Pal[ci];
            double k = depth == 0 ? 0.55 : (c.IsDir ? 0.8 : 0.65);
            if (c.IsGroup) k *= 0.6;
            var fill = new LinearGradientBrush(Color.FromRgb((byte)(col.R * k), (byte)(col.G * k), (byte)(col.B * k)),
                                               Color.FromRgb((byte)(col.R * k * 0.7), (byte)(col.G * k * 0.7), (byte)(col.B * k * 0.7)), 45);
            dc.DrawRectangle(fill, new Pen(new SolidColorBrush(Color.FromRgb(20, 21, 25)), 1), r);
            _rects.Add((r, c));
            if (r.Width > 70 && r.Height > 18)
            {
                var ft = new FormattedText($"{c.Name}  {Util.Size(c.Size)}", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 11.5, Brushes.White, dpi) { MaxTextWidth = r.Width - 8, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                dc.DrawText(ft, new Point(r.X + 5, r.Y + 3));
            }
            if (depth < 1 && c.IsDir && r.Width > 50 && r.Height > 50)
                Layout(dc, c, new Rect(r.X + 3, r.Y + 21, r.Width - 6, r.Height - 24), depth + 1, ci);
        }
    }

    static void Squarify(List<double> vals, Rect r, List<Rect> outp)
    {
        int i = 0;
        while (i < vals.Count)
        {
            double side = Math.Min(r.Width, r.Height);
            int j = i; double sum = 0, best = double.MaxValue, mx = 0;
            while (j < vals.Count)
            {
                double s2 = sum + vals[j], mx2 = Math.Max(mx, vals[j]), mn = Math.Max(vals[j], 1e-9);
                double worst = Math.Max(side * side * mx2 / (s2 * s2), s2 * s2 / (side * side * mn));
                if (worst > best) break;
                best = worst; sum = s2; mx = mx2; j++;
            }
            if (sum <= 0 || side <= 0) { for (; i < vals.Count; i++) outp.Add(Rect.Empty); return; }
            bool horiz = r.Width >= r.Height;
            double thick = sum / side, pos = horiz ? r.Y : r.X;
            for (int q = i; q < j; q++)
            {
                double len = vals[q] / thick;
                outp.Add(horiz ? new Rect(r.X, pos, thick, len) : new Rect(pos, r.Y, len, thick));
                pos += len;
            }
            r = horiz ? new Rect(r.X + thick, r.Y, Math.Max(0, r.Width - thick), r.Height)
                      : new Rect(r.X, r.Y + thick, r.Width, Math.Max(0, r.Height - thick));
            i = j;
        }
    }
}
