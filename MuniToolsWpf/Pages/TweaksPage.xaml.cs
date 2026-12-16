using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace MuniTools.Pages;

public partial class TweaksPage : UserControl
{
    readonly List<Tweak> _tweaks = Tweaks.All();

    public TweaksPage()
    {
        InitializeComponent();
        foreach (var t in _tweaks) t.Refresh();
        var view = new ListCollectionView(_tweaks);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Tweak.Category)));
        List.ItemsSource = view;
    }

    async void Restore(object s, RoutedEventArgs e)
    {
        await Dialog.Progress("Criando ponto de restauração...", "Isso pode levar até 1 minuto.", () => Task.Run(Tweaks.CreateRestorePoint),
            c => c == 0 ? ("Ponto de restauração criado", "Se algo der errado, dá para voltar o Windows a este momento em \"Restauração do Sistema\".", DlgKind.Success)
                        : ("Não foi possível criar", "A Proteção do Sistema pode estar desligada no disco C:.", DlgKind.Warning));
    }

    void ApplyRecommended(object s, RoutedEventArgs e)
    {
        var rec = _tweaks.Where(t => t.Recommended && !t.IsOn).ToList();
        if (rec.Count == 0) { Status.Text = "Os recomendados já estão aplicados."; return; }
        if (!Dialog.Ask("Aplicar ajustes recomendados?",
                "São ajustes seguros e todos podem ser desfeitos depois. Se quiser ainda mais segurança, crie um ponto de restauração antes.",
                "Aplicar", "Cancelar", DlgKind.Question, rec.Select(r => r.Name))) return;
        foreach (var t in rec) t.IsOn = true;
        Status.Text = L.N(rec.Count(t => t.IsOn), "{0} ajuste aplicado. Reinicie o PC para efeito completo.", "{0} ajustes aplicados. Reinicie o PC para efeito completo.");
        Dialog.Show("Pronto!", Status.Text, DlgKind.Success);
    }
}
