using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MuniTools.Pages;

public partial class SecurityPage : UserControl, IReloadable
{
    public SecurityPage() { InitializeComponent(); Loaded += async (_, _) => { if (List.ItemsSource == null) await Load(); }; }

    async Task Load()
    {
        RefreshBtn.IsEnabled = false; Busy.Visibility = Visibility.Visible; Loader.Visibility = Visibility.Visible; List.Opacity = 0.4;
        var items = await Task.Run(Security.Run);
        List.ItemsSource = items;
        SensorService.I.SetSecurity(items);
        int bad = items.Count(i => i.Level >= 2), warn = items.Count(i => i.Level == 1), ok = items.Count - bad - warn;
        string key = bad > 0 ? "Bad" : warn > 0 ? "Warn" : "Good";
        ScoreCircle.Fill = (Brush)FindResource(key); ScoreGlyph.Foreground = (Brush)FindResource(key);
        ScoreGlyph.Text = bad > 0 ? "" : warn > 0 ? "" : "";
        ScoreTitle.Text = bad > 0 ? "Seu PC está desprotegido em algum ponto" : warn > 0 ? "Bem protegido, com pontos a melhorar" : "Seu PC está protegido";
        ScoreSub.Text = $"{ok} de {items.Count} proteções em ordem" + (bad + warn > 0 ? $"  •  {bad} crítica(s), {warn} recomendação(ões)" : "");
        RefreshBtn.IsEnabled = true; Busy.Visibility = Visibility.Collapsed; Loader.Visibility = Visibility.Collapsed; List.Opacity = 1;
    }

    async void Refresh(object s, RoutedEventArgs e) => await Load();

    public Task Reload() => Load();
}
