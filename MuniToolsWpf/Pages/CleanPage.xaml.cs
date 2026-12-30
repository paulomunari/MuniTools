using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace MuniTools.Pages;

public partial class CleanPage : UserControl
{
    readonly List<CleanItem> _items = Cleaner.Items();
    readonly HashSet<CleanItem> _default; // o que já vem marcado, menos o grupo avançado
    readonly HashSet<CheckBox> _heads = new();
    bool _analyzed, _running;

    public CleanPage()
    {
        InitializeComponent();
        _default = _items.Where(i => i.IsChecked && i.Group != "Programador (avançado)").ToHashSet();
        if (App.Demo) Loaded += (_, _) => Analyze(null, null);
        var view = new ListCollectionView(_items);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CleanItem.Group)));
        List.ItemsSource = view;
        SelBar.Setup(() => _items, i => ((CleanItem)i).IsChecked, (i, v) => ((CleanItem)i).IsChecked = v,
            i => _default.Contains(i), size: i => ((CleanItem)i).Size, changed: Recalc);
    }

    public void AnalyzeNow() { if (!_running) Analyze(null, null); }

    void Pick(object s, RoutedEventArgs e) => SelBar.Clicked(((FrameworkElement)s).Tag);

    static IEnumerable<CleanItem> InGroup(object head) => ((CollectionViewGroup)((FrameworkElement)head).Tag).Items.Cast<CleanItem>();
    void GroupLoaded(object s, RoutedEventArgs e) { _heads.Add((CheckBox)s); Heads(); }
    void GroupClick(object s, RoutedEventArgs e)
    {
        var items = InGroup(s).ToList(); bool on = !items.All(i => i.IsChecked);
        foreach (var i in items) i.IsChecked = on;
        SelBar.Refresh(); Recalc();
    }
    void Heads() { foreach (var h in _heads) h.IsChecked = InGroup(h).All(i => i.IsChecked); }

    void Recalc()
    {
        Heads();
        CleanBtn.IsEnabled = !_running && _analyzed && _items.Any(i => i.IsChecked);
        if (!_analyzed || _running) return;
        long total = _items.Where(i => i.IsChecked).Sum(i => i.Size);
        TotalText.Text = $"{Util.Size(total)} podem ser liberados";
    }

    void SetBusy(bool b)
    {
        _running = b; AnalyzeBtn.IsEnabled = !b; Busy.Visibility = b ? Visibility.Visible : Visibility.Collapsed;
        CleanBtn.IsEnabled = !b && _analyzed && _items.Any(i => i.IsChecked);
        SelBar.IsEnabled = !b; List.IsHitTestVisible = !b; SelBar.Refresh();
    }

    async void Analyze(object s, RoutedEventArgs e)
    {
        SetBusy(true);
        foreach (var it in _items)
        {
            StatusText.Text = "Verificando: " + it.Name;
            it.SizeText = "...";
            it.Size = await Task.Run(() => Cleaner.Measure(it));
        }
        _analyzed = true;
        StatusText.Text = "Marque o que quer limpar e clique em Limpar agora.";
        SetBusy(false);
        Recalc();
    }

    async void Clean(object s, RoutedEventArgs e)
    {
        var sel = _items.Where(i => i.IsChecked).ToList();
        if (_running || sel.Count == 0) return;
        if (!Dialog.Ask($"Liberar {Util.Size(sel.Sum(i => i.Size))}?",
                "Feche os navegadores antes. Esses arquivos são apagados direto (não vão para a Lixeira). Seus documentos, fotos e senhas não são tocados.",
                "Limpar agora", "Cancelar", DlgKind.Danger,
                sel.Select(i => $"{i.Name}  —  {i.SizeText}"))) return;
        using var work = Work.Begin();
        SetBusy(true);
        long freed = 0; int skipped = 0;
        foreach (var it in sel)
        {
            StatusText.Text = "Limpando: " + it.Name;
            var (f, sk) = App.Demo ? (it.Size, 0) : await Task.Run(() => Cleaner.Clean(it));
            freed += f; skipped += sk;
            it.Size = App.Demo ? 0 : await Task.Run(() => Cleaner.Measure(it));
        }
        TotalText.Text = $"Pronto! {Util.Size(freed)} liberados";
        StatusText.Text = skipped > 0 ? L.N(skipped, "{0} arquivo estava em uso e foi mantido (normal). Reinicie e limpe de novo para pegar o resto.", "{0} arquivos estavam em uso e foram mantidos (normal). Reinicie e limpe de novo para pegar o resto.") : "Tudo limpo.";
        SetBusy(false);
        Dialog.Show($"{Util.Size(freed)} liberados", StatusText.Text, DlgKind.Success);
    }
}
