using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace MuniTools;

/// Indicador de carregamento: anel girando + mensagem. Use Text e Visibility.
public class Loading : StackPanel
{
    readonly TextBlock _text;
    readonly RotateTransform _rot = new();
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(Loading),
        new PropertyMetadata("Carregando...", (d, e) => ((Loading)d)._text.Text = (string)e.NewValue));
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public Loading()
    {
        HorizontalAlignment = HorizontalAlignment.Center; Margin = new Thickness(0, 40, 0, 40);
        var size = 40.0;
        var grid = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center };
        grid.Children.Add(new Ellipse { Stroke = (Brush)Application.Current.Resources["Line"], StrokeThickness = 4 });
        var arc = new Path
        {
            Stroke = (Brush)Application.Current.Resources["Accent"], StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Data = Geometry.Parse($"M {size / 2},2 A {size / 2 - 2},{size / 2 - 2} 0 0 1 {size - 2},{size / 2}"),
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _rot
        };
        grid.Children.Add(arc);
        Children.Add(grid);
        _text = new TextBlock { Text = Text, Foreground = (Brush)Application.Current.Resources["SubFg"], Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 13.5, TextAlignment = TextAlignment.Center };
        Children.Add(_text);

        var anim = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever };
        IsVisibleChanged += (_, _) => { if (IsVisible) _rot.BeginAnimation(RotateTransform.AngleProperty, anim); else _rot.BeginAnimation(RotateTransform.AngleProperty, null); };
    }
}
