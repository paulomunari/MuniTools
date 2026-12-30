using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace MuniTools;

/// Cores do programa. Os pincéis do App.xaml são ligados a este objeto, então trocar a paleta muda todas as telas de uma vez.
public class Palette : INotifyPropertyChanged
{
    static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    static readonly Dictionary<string, (Color dark, Color light)> All = new()
    {
        ["Bg"] = (C(0x1B1C21), C(0xF3F4F7)), ["Side"] = (C(0x141519), C(0xE8EAEF)), ["CardBg"] = (C(0x24262D), C(0xFFFFFF)), ["CardHover"] = (C(0x2E3139), C(0xDDE2EB)),
        ["Line"] = (C(0x363943), C(0xD8DCE5)), ["LineHover"] = (C(0x41454F), C(0xC9CFDB)), ["Thumb"] = (C(0x555A66), C(0xA3AAB8)),
        ["Fg"] = (C(0xECECEF), C(0x1B1D24)), ["SubFg"] = (C(0x9A9FAB), C(0x5A6170)), ["Accent"] = (C(0x4C8DFF), C(0x2A69DB)),
        ["Good"] = (C(0x3DD68C), C(0x137A48)), ["Warn"] = (C(0xF5C04A), C(0x8A5A00)), ["Bad"] = (C(0xFF5C5C), C(0xC92A35)),
        ["WarnBg"] = (C(0x3A3220), C(0xFFF1CF)), ["AccentBg"] = (C(0x1E2F4D), C(0xDCE8FF)), ["GoodBg"] = (C(0x1F3A2C), C(0xDDF5E7)),
    };
    public static Palette I { get; } = new();
    public bool Light { get; private set; }
    public Color this[string key] => Light ? All[key].light : All[key].dark;
    public event PropertyChangedEventHandler PropertyChanged;
    public void Use(bool light) { if (light == Light) return; Light = light; PropertyChanged?.Invoke(this, new("Item[]")); }
}

/// Tema escolhido pela pessoa: escuro, claro ou igual ao do Windows.
public static class Theme
{
    public const string Dark = "escuro", LightMode = "claro", Auto = "auto";
    static string _forced; // --tema, para capturas
    public static bool Light => Palette.I.Light;
    public static string Mode => _forced ?? AppSettings.I.Theme;
    public static event Action Changed;

    static bool Wanted()
    {
        if (Mode != Auto) return Mode == LightMode;
        try { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return k?.GetValue("AppsUseLightTheme") is int v && v == 1; } catch { return false; }
    }

    public static void Init(string forced)
    {
        _forced = forced; Palette.I.Use(Wanted());
        // no automático, acompanha a troca feita nas Configurações do Windows
        SystemEvents.UserPreferenceChanged += (_, e) => { if (e.Category == UserPreferenceCategory.General && Mode == Auto) Application.Current?.Dispatcher.BeginInvoke(Apply); };
    }

    public static void Set(string mode)
    {
        if (_forced != null || App.Demo) _forced = mode; else { AppSettings.I.Theme = mode; AppSettings.I.Save(); }
        Apply();
    }

    static void Apply()
    {
        bool light = Wanted();
        if (light != Light)
        {
            var fade = Freeze(MainWindow.Instance);
            Palette.I.Use(light); fade?.Invoke();
        }
        Changed?.Invoke();
    }

    /// Cobre a janela com uma foto do tema antigo, que some aos poucos sobre o novo. É uma imagem só: não redesenha as telas a cada quadro.
    static Action Freeze(Window w)
    {
        if (!Motion.On || w == null || !w.IsVisible || w.WindowState == WindowState.Minimized || w.Content is not Grid root || root.ActualWidth < 1) return null;
        try
        {
            var dpi = VisualTreeHelper.GetDpi(root); var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(area.Width * dpi.DpiScaleX), (int)Math.Ceiling(area.Height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            var back = new DrawingVisual(); using (var d = back.RenderOpen()) d.DrawRectangle(w.Background, null, area);
            bmp.Render(back); bmp.Render(root); bmp.Freeze();
            var img = new Image { Source = bmp, Stretch = Stretch.Fill, IsHitTestVisible = false };
            Grid.SetColumnSpan(img, Math.Max(1, root.ColumnDefinitions.Count)); Panel.SetZIndex(img, 1000); root.Children.Add(img);
            return () =>
            {
                var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(280)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
                a.Completed += (_, _) => root.Children.Remove(img);
                img.BeginAnimation(UIElement.OpacityProperty, a);
            };
        }
        catch { return null; } // sem memória para a imagem: troca direto
    }
}
