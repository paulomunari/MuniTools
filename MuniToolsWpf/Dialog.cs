using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace MuniTools;

public enum DlgKind { Question, Info, Success, Warning, Error, Danger }

/// Janela de diálogo no tema do MuniTools (substitui o MessageBox cinza).
public class Dialog : Window
{
    bool _result;
    readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    readonly TextBlock _msg, _title;
    readonly ProgressBar _bar = new() { IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed };
    readonly Grid _iconHost = new() { Width = 46, Height = 46, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 18, 0) };
    bool _canClose = true;

    static Brush R(string k) => (Brush)Application.Current.Resources[k];

    Dialog(string title, string message, DlgKind kind, IEnumerable<string> items)
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Foreground = Ui.B("Fg");
        ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Topmost = Application.Current.MainWindow == null;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 13.5;
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w is not Dialog) ?? Application.Current.MainWindow;
        if (owner != null && owner.IsLoaded && owner != this) Owner = owner; else WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _title = new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = R("Fg"), TextWrapping = TextWrapping.Wrap };
        _msg = new TextBlock { Text = message, Foreground = R("SubFg"), FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), LineHeight = 20 };

        SetKind(kind);

        var text = new StackPanel { Width = 400 };
        text.Children.Add(_title);
        text.Children.Add(_msg);
        var list = items?.ToList();
        if (list is { Count: > 0 })
        {
            var box = new StackPanel();
            foreach (var it in list)
                box.Children.Add(new TextBlock { Text = "•  " + it, Foreground = R("Fg"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
            text.Children.Add(new Border { Background = R("Bg"), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 12, 0, 0),
                Child = new ScrollViewer { MaxHeight = 220, Content = box } });
        }
        text.Children.Add(_bar);

        var top = new DockPanel { Margin = new Thickness(24, 24, 24, 20) };
        DockPanel.SetDock(_iconHost, Dock.Left);
        top.Children.Add(_iconHost); top.Children.Add(text);

        var footer = new Border { Background = R("Side"), CornerRadius = new CornerRadius(0, 0, 12, 12), Padding = new Thickness(20, 14, 12, 14), Child = _buttons };
        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer); root.Children.Add(top);

        Content = new Border
        {
            Background = R("CardBg"), CornerRadius = new CornerRadius(12), BorderBrush = R("Line"), BorderThickness = new Thickness(1),
            Margin = new Thickness(18), Child = root,
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.5, Color = Colors.Black }
        };
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { } };
        KeyDown += (_, e) => { if (e.Key == Key.Escape && _canClose) { _result = false; Close(); } };
        Closing += (_, e) => { if (!_canClose) e.Cancel = true; };
    }

    void SetKind(DlgKind kind)
    {
        var (glyph, brush) = kind switch
        {
            DlgKind.Success => ("", R("Good")),
            DlgKind.Warning => ("", R("Warn")),
            DlgKind.Error or DlgKind.Danger => (kind == DlgKind.Danger ? "" : "", R("Bad")),
            DlgKind.Info => ("", R("Accent")),
            _ => ("", R("Accent")),
        };
        _iconHost.Children.Clear();
        _iconHost.Children.Add(new System.Windows.Shapes.Ellipse { Fill = brush, Opacity = 0.18 });
        _iconHost.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.Resources["Icons"], FontSize = 22,
            Foreground = brush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
    }

    void AddButton(string text, bool result, bool primary, bool danger = false)
    {
        var b = new Button { Content = text, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), IsDefault = primary, IsCancel = !result };
        b.Style = (Style)Application.Current.Resources[primary ? "Primary" : typeof(Button)];
        if (danger) b.Background = R("Bad");
        b.Click += (_, _) => { _result = result; Close(); };
        _buttons.Children.Add(b);
        if (primary) Loaded += (_, _) => b.Focus();
    }

    // ---------- API ----------
    public static bool Ask(string title, string message, string yes = "Sim", string no = "Cancelar",
                           DlgKind kind = DlgKind.Question, IEnumerable<string> items = null)
    {
        var disp = Application.Current.Dispatcher;
        if (!disp.CheckAccess()) return disp.Invoke(() => Ask(title, message, yes, no, kind, items));
        var d = new Dialog(title, message, kind, items);
        d.AddButton(no, false, false);
        d.AddButton(yes, true, true, kind == DlgKind.Danger);
        d.ShowDialog();
        return d._result;
    }

    public static void Show(string title, string message, DlgKind kind = DlgKind.Info, IEnumerable<string> items = null)
    {
        var disp = Application.Current.Dispatcher;
        if (!disp.CheckAccess()) { disp.Invoke(() => Show(title, message, kind, items)); return; }
        var d = new Dialog(title, message, kind, items);
        d.AddButton("OK", true, true);
        d.ShowDialog();
    }

    /// Mostra uma janela de progresso enquanto a tarefa roda; depois exibe o resultado na mesma janela.
    public static async Task<T> Progress<T>(string title, string message, Func<Task<T>> work,
                                            Func<T, (string title, string msg, DlgKind kind)> done)
    {
        var d = new Dialog(title, message, DlgKind.Info, null) { _canClose = false };
        d._bar.Visibility = Visibility.Visible;
        d.Show();
        T r = default;
        try { r = await work(); var (t, m, k) = done(r); d._title.Text = t; d._msg.Text = m; d.SetKind(k); }
        catch (Exception ex) { d._title.Text = "Algo deu errado"; d._msg.Text = ex.Message; d.SetKind(DlgKind.Error); }
        d._bar.Visibility = Visibility.Collapsed; d._canClose = true;
        var tcs = new TaskCompletionSource<bool>();
        d.AddButton("OK", true, true);
        d.Closed += (_, _) => tcs.TrySetResult(true);
        d.Activate();
        await tcs.Task;
        return r;
    }
}
