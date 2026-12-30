using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MuniTools;

/// Menu da bandeja no visual do programa: situação do PC, atalhos para as telas e sair.
public class TrayMenu : ContextMenuStrip
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    static Color P(string key) { var c = Palette.I[key]; return Color.FromArgb(c.R, c.G, c.B); }
    static Color Back => P("CardBg"); static Color Hover => P("CardHover"); static Color Edge => P("Line"); static Color Text1 => P("Fg"); static Color Text2 => P("SubFg");
    readonly List<(ToolStripMenuItem item, string glyph, string color)> _icons = new();
    readonly Timer _fade = new() { Interval = 15 };
    readonly ToolStripMenuItem _status;

    /// links: chave da tela, ícone e nome (os mesmos do menu lateral).
    public TrayMenu(Action open, (string key, string glyph, string text)[] links, Action<string> go, Action exit, Func<string> status)
    {
        Renderer = new Dark(); Font = new Font("Segoe UI", 9.5f); ShowImageMargin = true;
        int px = (int)Math.Round(18 * DeviceDpi / 96.0); ImageScalingSize = new Size(px, px);
        _status = new ToolStripMenuItem(status()) { Enabled = false, Padding = new Padding(0, 5, 0, 5) }; Items.Add(_status);
        Items.Add(new ToolStripSeparator());
        Add("\uE8A7", L.T("Abrir MuniTools"), open, "Accent").Font = new Font(Font, FontStyle.Bold);
        foreach (var (key, glyph, text) in links) Add(glyph, text, () => go(key), "SubFg");
        Items.Add(new ToolStripSeparator());
        var theme = Add("\uE790", "", () => Theme.Set(Theme.Light ? Theme.Dark : Theme.LightMode), "SubFg");
        Add("\uE7E8", L.T("Sair"), exit, "SubFg");
        void Dress()
        {
            BackColor = Back; ForeColor = Text1; theme.Text = L.T(Theme.Light ? "Usar tema escuro" : "Usar tema claro");
            foreach (var (it, glyph, color) in _icons) { var old = it.Image; it.ForeColor = Text1; it.Image = Glyph(glyph, P(color), ImageScalingSize.Width); old?.Dispose(); }
        }
        Dress(); Theme.Changed += Dress;
        // aparece aos poucos, como os menus do Windows
        _fade.Tick += (_, _) => { Opacity = Math.Min(1, Opacity + 0.14); if (Opacity >= 1) _fade.Stop(); };
        Opening += (_, _) => { _status.Text = status(); if (Motion.On) { Opacity = 0.1; _fade.Start(); } };
        Closed += (_, _) => { _fade.Stop(); Opacity = 1; };
        HandleCreated += (_, _) => { int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4); }; // cantos arredondados no Windows 11
    }

    ToolStripMenuItem Add(string glyph, string text, Action click, string color)
    {
        var it = new ToolStripMenuItem(text.Replace("&", "&&"), null, (_, _) => click()) { Padding = new Padding(0, 5, 0, 5) };
        Items.Add(it); _icons.Add((it, glyph, color)); return it;
    }

    static Bitmap Glyph(string g, Color c, int px)
    {
        var name = FontFamily.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
        var b = new Bitmap(px, px); using var gr = Graphics.FromImage(b); using var f = new Font(name, px * 0.82f, GraphicsUnit.Pixel); using var br = new SolidBrush(c);
        gr.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        gr.DrawString(g, f, br, new RectangleF(0, 0, px, px), sf); return b;
    }

    sealed class Dark : ToolStripProfessionalRenderer
    {
        public Dark() { RoundedEdges = false; }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { using var b = new SolidBrush(Back); e.Graphics.FillRectangle(b, e.AffectedBounds); }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { using var p = new Pen(Edge); e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1); }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            using var b = new SolidBrush(Hover); e.Graphics.FillRectangle(b, 4, 1, e.Item.Width - 8, e.Item.Height - 2);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) =>
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, new Rectangle(e.TextRectangle.X, 0, e.TextRectangle.Width, e.Item.Height), e.Item.Enabled ? Text1 : Text2, e.TextFormat | TextFormatFlags.VerticalCenter);
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) { using var p = new Pen(Edge); int y = e.Item.Height / 2; e.Graphics.DrawLine(p, 10, y, e.Item.Width - 10, y); }
    }
}
