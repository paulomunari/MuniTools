using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MuniTools.Pages;

public partial class UninstallPage : UserControl
{
    List<AppItem> _all = new();
    string _sort = "name";

    public UninstallPage() { InitializeComponent(); Loaded += async (_, _) => { if (_all.Count == 0) await Reload(); }; }

    async Task Reload()
    {
        Count.Text = "Carregando...";
        Loader.Visibility = Visibility.Visible;
        _all = await Task.Run(Apps.Load);
        Loader.Visibility = Visibility.Collapsed;
        Apply();
    }

    void Apply()
    {
        var q = Search.Text.Trim();
        Placeholder.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        IEnumerable<AppItem> v = _all;
        if (q.Length > 0) v = v.Where(a => a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || (a.Publisher?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false));
        v = _sort switch { "size" => v.OrderByDescending(a => a.Size), "date" => v.OrderByDescending(a => a.Installed ?? DateTime.MinValue), _ => v };
        var list = v.ToList();
        List.ItemsSource = list;
        Count.Text = $"{list.Count} programas  •  {Util.Size(list.Sum(a => a.Size))} no total (estimado)";
        foreach (var (b, k) in new[] { (SortName, "name"), (SortSize, "size"), (SortDate, "date") })
            b.Foreground = (Brush)FindResource(k == _sort ? "Accent" : "Fg");
    }

    void Filter(object s, TextChangedEventArgs e) => Apply();
    void Sort(object s, RoutedEventArgs e) { _sort = (string)((Button)s).Tag; Apply(); }

    async void Uninstall(object s, RoutedEventArgs e)
    {
        if (((FrameworkElement)s).Tag is not AppItem a) return;
        if (!Dialog.Ask($"Desinstalar {a.Name}?", "O desinstalador do próprio programa vai abrir. Siga as instruções dele. Depois eu procuro as sobras.",
                "Desinstalar", "Cancelar", DlgKind.Danger)) return;
        // sem IsEnabled=false: a lista desativada do Windows fica branca. Só bloqueia cliques e esmaece.
        var host = (UIElement)Content; host.IsHitTestVisible = false; host.Opacity = 0.55;
        try { await Task.Run(() => Apps.RunUninstaller(a)); }
        catch (Exception ex) { host.IsHitTestVisible = true; host.Opacity = 1; Dialog.Show("Não foi possível abrir o desinstalador", ex.Message, DlgKind.Error); return; }
        host.IsHitTestVisible = true; host.Opacity = 1;

        if (a.StillInstalled())
        {
            // cancelado ou não concluído: nunca mexer nas pastas de um programa que continua instalado
            Dialog.Show("O programa continua instalado", $"A desinstalação de {a.Name} foi cancelada ou não terminou. Nada foi apagado.", DlgKind.Info);
            await Reload(); return;
        }
        var left = await Task.Run(() => Apps.Leftovers(a));
        if (left.Count > 0)
        {
            if (Dialog.Ask("Programa removido. Encontrei sobras:",
                    "Estas pastas parecem ter ficado para trás. Elas vão para a Lixeira, então dá para recuperar se precisar.",
                    "Mover para a Lixeira", "Manter", DlgKind.Question, left))
            {
                int ok = 0;
                foreach (var d in left) { try { Apps.ToRecycleBin(d); ok++; } catch { } }
                if (ok == left.Count) Dialog.Show("Limpeza concluída", $"{ok} pasta(s) movida(s) para a Lixeira.", DlgKind.Success);
                else Dialog.Show("Limpeza parcial", $"{ok} de {left.Count} pasta(s) movida(s) para a Lixeira. As outras estão em uso; reinicie o PC e tente de novo.", DlgKind.Warning);
            }
        }
        else Dialog.Show($"{a.Name} foi removido", "Nenhuma sobra encontrada.", DlgKind.Success);
        await Reload();
    }
}
