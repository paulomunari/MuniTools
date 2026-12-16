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
    bool _analyzed, _running;

    public CleanPage()
    {
        InitializeComponent();
        if (App.Demo) Loaded += (_, _) => Analyze(null, null);
        var view = new ListCollectionView(_items);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CleanItem.Group)));
        List.ItemsSource = view;
    }

    public void AnalyzeNow() { if (!_running) Analyze(null, null); }

    void Recalc(object s, RoutedEventArgs e)
    {
        if (!_analyzed) return;
        long total = _items.Where(i => i.IsChecked).Sum(i => i.Size);
        TotalText.Text = $"{Util.Size(total)} podem ser liberados";
    }

    void SetBusy(bool b) { _running = b; AnalyzeBtn.IsEnabled = !b; CleanBtn.IsEnabled = !b && _analyzed; Busy.Visibility = b ? Visibility.Visible : Visibility.Collapsed; }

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
        Recalc(null, null);
        StatusText.Text = "Marque o que quer limpar e clique em Limpar agora.";
        SetBusy(false);
    }

    async void Clean(object s, RoutedEventArgs e)
    {
        var sel = _items.Where(i => i.IsChecked).ToList();
        if (sel.Count == 0) return;
        if (!Dialog.Ask($"Liberar {Util.Size(sel.Sum(i => i.Size))}?",
                "Feche os navegadores antes. Esses arquivos são apagados direto (não vão para a Lixeira). Seus documentos, fotos e senhas não são tocados.",
                "Limpar agora", "Cancelar", DlgKind.Danger,
                sel.Select(i => $"{i.Name}  —  {i.SizeText}"))) return;
        SetBusy(true);
        long freed = 0; int skipped = 0;
        foreach (var it in sel)
        {
            StatusText.Text = "Limpando: " + it.Name;
            var (f, sk) = await Task.Run(() => Cleaner.Clean(it));
            freed += f; skipped += sk;
            it.Size = await Task.Run(() => Cleaner.Measure(it));
        }
        TotalText.Text = $"Pronto! {Util.Size(freed)} liberados";
        StatusText.Text = skipped > 0 ? L.N(skipped, "{0} arquivo estava em uso e foi mantido (normal). Reinicie e limpe de novo para pegar o resto.", "{0} arquivos estavam em uso e foram mantidos (normal). Reinicie e limpe de novo para pegar o resto.") : "Tudo limpo.";
        SetBusy(false);
        Dialog.Show($"{Util.Size(freed)} liberados", StatusText.Text, DlgKind.Success);
    }
}
