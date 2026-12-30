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
    List<AppItem> _shown = new();
    string _sort = "name";
    bool _running, _stop;

    public UninstallPage()
    {
        InitializeComponent();
        SelBar.Setup(() => _shown, a => ((AppItem)a).Selected, (a, v) => ((AppItem)a).Selected = v, size: a => ((AppItem)a).Size, changed: Marks);
        Loaded += async (_, _) => { if (_all.Count == 0) await Reload(); };
    }

    async Task Reload()
    {
        Count.Text = "Carregando...";
        Loader.Visibility = Visibility.Visible;
        var marked = _all.Where(a => a.Selected).Select(a => a.Key).ToHashSet(); // quem continua na lista continua marcado
        _all = App.Demo ? DemoApps() : await Task.Run(Apps.Load);
        foreach (var a in _all) a.Selected = marked.Contains(a.Key);
        Loader.Visibility = Visibility.Collapsed; SelRow.Visibility = Visibility.Visible;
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
        List.ItemsSource = _shown = list;
        var total = Util.Size(list.Sum(a => a.Size));
        Count.Text = list.Count == 1 ? $"1 programa  •  {total} no total (estimado)" : $"{list.Count} programas  •  {total} no total (estimado)";
        SelBar.Refresh(); Marks();
        foreach (var (b, k) in new[] { (SortName, "name"), (SortSize, "size"), (SortDate, "date") })
            b.Foreground = (Brush)FindResource(k == _sort ? "Accent" : "Fg");
    }

    List<AppItem> Hidden() { var seen = _shown.ToHashSet(); return _all.Where(a => a.Selected && !seen.Contains(a)).ToList(); }

    /// Botão e aviso: marcados que o filtro escondeu continuam valendo, então aparecem escritos.
    void Marks()
    {
        int n = _all.Count(a => a.Selected), hidden = Hidden().Count;
        MarkedBtn.IsEnabled = n > 0; MarkedBtn.Content = n > 0 ? $"Desinstalar marcados ({n})" : "Desinstalar marcados";
        HiddenNote.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
        HiddenNote.Text = L.N(hidden, "Mais {0} marcado, escondido pelo filtro", "Mais {0} marcados, escondidos pelo filtro");
    }

    void Pick(object s, RoutedEventArgs e) => SelBar.Clicked(((FrameworkElement)s).Tag);
    void Filter(object s, TextChangedEventArgs e) => Apply();
    void Sort(object s, RoutedEventArgs e) { _sort = (string)((Button)s).Tag; Apply(); }

    async void Uninstall(object s, RoutedEventArgs e)
    {
        if (((FrameworkElement)s).Tag is not AppItem a || _running) return;
        if (!Dialog.Ask($"Desinstalar {a.Name}?", "O desinstalador do próprio programa vai abrir. Siga as instruções dele. Depois eu procuro as sobras.",
                "Desinstalar", "Cancelar", DlgKind.Danger)) return;
        using var work = Work.Begin();
        // sem IsEnabled=false: a lista desativada do Windows fica branca. Só bloqueia cliques e esmaece.
        Lock(true);
        try { await Task.Run(() => Run(a)); }
        catch (Exception ex) { Lock(false); Dialog.Show("Não foi possível abrir o desinstalador", ex.Message, DlgKind.Error); return; }
        Lock(false);

        if (Still(a))
        {
            // cancelado ou não concluído: nunca mexer nas pastas de um programa que continua instalado
            Dialog.Show("O programa continua instalado", $"A desinstalação de {a.Name} foi cancelada ou não terminou. Nada foi apagado.", DlgKind.Info);
            await Reload(); return;
        }
        var left = await Task.Run(() => Left(a));
        if (left.Count > 0) await OfferLeftovers("Programa removido. Encontrei sobras:", left);
        else Dialog.Show($"{a.Name} foi removido", "Nenhuma sobra encontrada.", DlgKind.Success);
        await Reload();
    }

    async Task OfferLeftovers(string title, List<string> left)
    {
        if (!Dialog.Ask(title, "Estas pastas parecem ter ficado para trás. Elas vão para a Lixeira, então dá para recuperar se precisar.",
                "Mover para a Lixeira", "Manter", DlgKind.Question, left)) return;
        int ok = await Task.Run(() =>
        {
            int n = 0;
            foreach (var d in left) { try { if (!App.Demo && System.IO.Directory.Exists(d)) Apps.ToRecycleBin(d); n++; } catch { } }
            return n;
        });
        if (ok == left.Count) Dialog.Show("Limpeza concluída", $"{ok} pasta(s) movida(s) para a Lixeira.", DlgKind.Success);
        else Dialog.Show("Limpeza parcial", $"{ok} de {left.Count} pasta(s) movida(s) para a Lixeira. As outras estão em uso; reinicie o PC e tente de novo.", DlgKind.Warning);
    }

    void Lock(bool on)
    {
        _running = on;
        foreach (var el in new UIElement[] { FilterCard, SelRow, List }) { el.IsHitTestVisible = !on; el.Opacity = on ? 0.55 : 1; }
    }

    // ---------- vários de uma vez ----------
    async void UninstallMarked(object s, RoutedEventArgs e)
    {
        var sel = _all.Where(a => a.Selected).ToList();
        if (_running || sel.Count == 0) return;
        var hidden = Hidden().ToHashSet();
        if (!Dialog.Ask(L.N(sel.Count, "Desinstalar {0} programa?", "Desinstalar {0} programas?"),
                "Sai um por vez: o desinstalador de cada programa abre e você segue as instruções dele. Dá para parar entre um e outro. No fim eu procuro as sobras.",
                "Desinstalar", "Cancelar", DlgKind.Danger, sel.Select(a => hidden.Contains(a) ? $"{a.Name}  (escondido pelo filtro)" : a.Name))) return;

        using var work = Work.Begin();
        _stop = false; Lock(true);
        RunCard.Visibility = Visibility.Visible; RunBar.Maximum = sel.Count; StopBtn.IsEnabled = true;
        List<UninstallResult> res;
        try
        {
            res = await Task.Run(() => Apps.RunMany(sel, Run, Still, Left, () => _stop, i => Dispatcher.Invoke(() =>
            {
                RunText.Text = $"Desinstalando {i + 1} de {sel.Count}: {sel[i].Name}"; RunBar.Value = i;
                StopBtn.Visibility = i < sel.Count - 1 ? Visibility.Visible : Visibility.Collapsed;
                if (!_stop) RunSub.Text = "Siga as instruções do desinstalador que abriu. Espero ele terminar para passar ao próximo.";
            })));
        }
        finally { RunCard.Visibility = Visibility.Collapsed; Lock(false); }

        var left = res.SelectMany(r => r.Left).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var (title, msg, kind) = Summary(res, left.Count);
        Dialog.Show(title, msg, kind, res.OrderBy(r => r.State).Select(Line));
        if (left.Count > 0) await OfferLeftovers("Encontrei sobras dos programas removidos:", left);
        await Reload();
    }

    void Stop(object s, RoutedEventArgs e) { _stop = true; StopBtn.IsEnabled = false; RunSub.Text = "Vou parar assim que este programa terminar."; }

    /// Resumo do lote: só conta como removido o que saiu mesmo da lista do Windows.
    public static (string title, string msg, DlgKind kind) Summary(List<UninstallResult> res, int leftovers)
    {
        int ok = res.Count(r => r.State == UninstallState.Removed);
        if (ok == res.Count) return (L.N(ok, "{0} programa removido", "{0} programas removidos"), leftovers == 0 ? "Nenhuma sobra encontrada." : "Em seguida mostro as sobras que encontrei.", DlgKind.Success);
        return (ok == 0 ? "Nenhum programa foi removido" : $"{ok} de {res.Count} programas removidos", "Não mexi nas pastas dos programas que continuam instalados. Eles seguem marcados, se quiser tentar de novo.", DlgKind.Warning);
    }

    public static string Line(UninstallResult r) => r.State switch
    {
        UninstallState.Removed => $"{r.App.Name}: removido",
        UninstallState.StillInstalled => $"{r.App.Name}: continua instalado (cancelado ou não terminou)",
        UninstallState.Failed => $"{r.App.Name}: o desinstalador não abriu ou falhou ({r.Error})",
        _ => $"{r.App.Name}: não iniciado, porque você parou antes",
    };

    // ---------- ações reais ou de exemplo (--demo não toca no PC) ----------
    readonly HashSet<string> _demoGone = new();
    void Run(AppItem a) { if (!App.Demo) Apps.RunUninstaller(a); else { System.Threading.Thread.Sleep(1200); lock (_demoGone) _demoGone.Add(a.Name); } }
    bool Still(AppItem a) { if (!App.Demo) return a.StillInstalled(); lock (_demoGone) return !_demoGone.Contains(a.Name); }
    static List<string> Left(AppItem a) => App.Demo ? new() : Apps.Leftovers(a);

    List<AppItem> DemoApps()
    {
        AppItem A(string name, string pub, string ver, double mb, int days) => new()
        {
            Name = name, Publisher = pub, Version = ver, Size = (long)(mb * 1048576), Installed = DateTime.Today.AddDays(-days),
            Uninstall = $"\"C:\\Program Files\\{name}\\unins000.exe\"", Location = $@"C:\Program Files\{name}", RegPath = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{name}"
        };
        return new List<AppItem>
        {
            A("Agenda Demo", "Demo Studio", "4.2.0", 86, 410), A("Browser Demo", "Demo Web", "131.0", 540, 4), A("Music Player Demo", "Demo Media", "3.9.2", 128, 720),
            A("Office Demo", "Demo Docs", "2024.2", 3150, 208), A("PDF Reader Demo", "Demo Docs", "23.1", 264, 612), A("Photo Editor Demo", "Demo Studio", "7.5.1", 1480, 33),
            A("Racing Demo", "Demo Games", "1.18", 42600, 150), A("Video Converter Demo", "Demo Media", "11.0.3", 312, 95),
        }.Where(a => !_demoGone.Contains(a.Name)).ToList();
    }
}
