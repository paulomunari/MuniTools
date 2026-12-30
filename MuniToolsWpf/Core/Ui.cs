using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace MuniTools;

/// Blocos de interface montados em código, para manter as páginas novas consistentes com o tema.
public static class Ui
{
    public static Brush B(string k) => (Brush)Application.Current.Resources[k];
    public static Style S(string k) => (Style)Application.Current.Resources[k];

    public static TextBlock T(string text, string style = null, double size = 0, string fg = null, bool wrap = true, Thickness? m = null)
    {
        var t = new TextBlock { Text = text, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis };
        if (style != null) t.Style = S(style);
        else t.Foreground = B("Fg");
        if (size > 0) t.FontSize = size;
        if (fg != null) t.Foreground = B(fg);
        if (m != null) t.Margin = m.Value;
        return t;
    }

    public static TextBlock Icon(string glyph, double size = 16, string fg = "Fg") =>
        new() { Text = glyph, Style = S("Icon"), FontSize = size, Foreground = B(fg) };

    public static Button Btn(string text, RoutedEventHandler click, bool primary = false, string glyph = null)
    {
        var b = new Button { VerticalAlignment = VerticalAlignment.Center };
        if (primary) b.Style = S("Primary");
        if (glyph == null) b.Content = text;
        else
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.Resources["Icons"], Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = text });
            b.Content = sp;
        }
        if (click != null) b.Click += click;
        return b;
    }

    public static ToggleButton Switch(bool on, Action<bool> changed)
    {
        var t = new ToggleButton { Style = S("Switch"), IsChecked = on };
        bool init = true;
        t.Checked += (_, _) => { if (!init) changed(true); };
        t.Unchecked += (_, _) => { if (!init) changed(false); };
        init = false;
        return t;
    }

    public static StackPanel H(params UIElement[] c)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var e in c) if (e != null) s.Children.Add(e);
        return s;
    }

    public static StackPanel V(params UIElement[] c)
    {
        var s = new StackPanel();
        foreach (var e in c) if (e != null) s.Children.Add(e);
        return s;
    }

    public static Border Badge(string text, string fg = "SubFg") => new()
    {
        Background = B("Line"), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 11, Foreground = B(fg) }
    };

    /// Página padrão: título, subtítulo e uma coluna de conteúdo com rolagem.
    public static ScrollViewer Page(string title, string sub, out StackPanel root)
    {
        root = new StackPanel { Margin = new Thickness(32, 28, 20, 28), MaxWidth = 1320 };
        root.Children.Add(T(title, "H1"));
        root.Children.Add(T(sub, "Sub", m: new Thickness(0, 0, 0, 18)));
        return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    /// Cartão com ícone, título, descrição, botões à direita e um corpo para conteúdo extra.
    public static Border Section(string glyph, string title, string desc, out StackPanel body, string tint = "Accent", params UIElement[] right)
    {
        var dock = new DockPanel();
        var ic = new Grid { Width = 40, Height = 40, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top };
        ic.Children.Add(new System.Windows.Shapes.Ellipse { Fill = B(tint), Opacity = 0.16 });
        var g = Icon(glyph, 17, tint); g.HorizontalAlignment = HorizontalAlignment.Center; ic.Children.Add(g);
        DockPanel.SetDock(ic, Dock.Left); dock.Children.Add(ic);
        if (right.Length > 0)
        {
            var r = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 0, 0, 0) };
            foreach (var e in right) if (e != null) r.Children.Add(e);
            DockPanel.SetDock(r, Dock.Right); dock.Children.Add(r);
            // com pouca largura, os botões vão para baixo do texto em vez de espremê-lo
            dock.SizeChanged += (_, e) =>
            {
                if (!e.WidthChanged) return;
                double w = 0; foreach (UIElement c in r.Children) { if (c.Visibility == Visibility.Visible) w += c.DesiredSize.Width; }
                bool below = e.NewSize.Width - 72 - w < 330;
                if (below == (DockPanel.GetDock(r) == Dock.Bottom)) return;
                DockPanel.SetDock(r, below ? Dock.Bottom : Dock.Right);
                r.HorizontalAlignment = below ? HorizontalAlignment.Left : HorizontalAlignment.Right; r.Margin = below ? new Thickness(0, 12, 0, 0) : new Thickness(16, 0, 0, 0);
            };
        }
        var head = V(T(title, "H2"), desc == null ? null : T(desc, "Sub", m: new Thickness(0, 2, 0, 0)));
        head.VerticalAlignment = VerticalAlignment.Center;
        dock.Children.Add(head);
        body = new StackPanel { Margin = new Thickness(56, 0, 0, 0) };
        return new Border { Style = S("Card"), Child = V(dock, body) };
    }

    /// Linha de lista: conteúdo à esquerda, ações à direita.
    public static Border Row(UIElement left, params UIElement[] right)
    {
        var d = new DockPanel();
        var r = H(right); r.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(r, Dock.Right); d.Children.Add(r); d.Children.Add(left);
        return new Border { Background = B("Bg"), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 9, 10, 9), Margin = new Thickness(0, 8, 0, 0), Child = d };
    }

    public static Loading Loader(string text) => new() { Text = text };

    /// Abas segmentadas. Retorna o painel dos botões; onChange recebe o índice.
    public static Border Tabs(string[] names, Action<int> onChange)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        string grp = Guid.NewGuid().ToString();
        for (int i = 0; i < names.Length; i++)
        {
            int idx = i;
            var rb = new RadioButton { Content = names[i], GroupName = grp, IsChecked = i == 0, Cursor = System.Windows.Input.Cursors.Hand, Foreground = B("Fg") };
            rb.Template = TabTemplate();
            rb.Checked += (_, _) => onChange(idx);
            sp.Children.Add(rb);
        }
        return new Border { Background = B("CardBg"), CornerRadius = new CornerRadius(8), Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14), Child = sp };
    }

    static ControlTemplate _tab;
    static ControlTemplate TabTemplate()
    {
        if (_tab != null) return _tab;
        _tab = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"
<ControlTemplate TargetType='RadioButton' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Border x:Name='b' CornerRadius='6' Padding='16,7' Background='Transparent'><ContentPresenter/></Border>
  <ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Accent}'/><Setter TargetName='b' Property='TextElement.Foreground' Value='White'/></Trigger></ControlTemplate.Triggers>
</ControlTemplate>");
        return _tab;
    }

    public static TextBox Console() => new()
    {
        IsReadOnly = true, Background = B("Bg"), Foreground = B("SubFg"), BorderThickness = new Thickness(0), FontFamily = new FontFamily("Cascadia Mono, Consolas"),
        FontSize = 12, Height = 220, Padding = new Thickness(10), Margin = new Thickness(0, 12, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed
    };

    public static string PickFolder(string desc)
    {
        // seletor moderno do Explorador (o FolderBrowserDialog antigo mostra uma árvore estilo Windows XP)
        var d = new Microsoft.Win32.OpenFolderDialog { Title = desc == null ? null : L.T(desc) };
        return d.ShowDialog(Application.Current?.MainWindow) == true ? d.FolderName : null;
    }
}
