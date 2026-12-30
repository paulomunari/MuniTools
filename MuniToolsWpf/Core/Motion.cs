using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MuniTools;

/// Transições curtas. Ficam desligadas quando o Windows está com "Efeitos de animação" desativados e nos testes de tela.
public static class Motion
{
    public static bool On => !App.SelfTest && SystemParameters.ClientAreaAnimation;
    static readonly IEasingFunction Ease = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });
    static IEasingFunction Frozen(EasingFunctionBase e) { e.Freeze(); return e; }
    // Stop: no fim volta ao valor normal, sem prender o elemento à animação
    static DoubleAnimation Anim(double from, double to, int ms) => new(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease, FillBehavior = FillBehavior.Stop };

    /// O conteúdo novo aparece subindo alguns pixels.
    public static void Enter(FrameworkElement e, double rise = 10, int ms = 180)
    {
        if (!On || e == null) return;
        e.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, ms));
        if (e.RenderTransform is not TranslateTransform t || t.IsFrozen) e.RenderTransform = t = new TranslateTransform();
        t.BeginAnimation(TranslateTransform.YProperty, Anim(rise, 0, ms));
    }

    /// A barra desliza até o valor novo em vez de pular.
    public static void To(RangeBase bar, double value)
    {
        double from = bar.Value; if (from == value) return;
        bar.Value = value;
        if (On && value > from && bar.IsVisible) bar.BeginAnimation(RangeBase.ValueProperty, Anim(from, value, 400)); else bar.BeginAnimation(RangeBase.ValueProperty, null);
    }
}
