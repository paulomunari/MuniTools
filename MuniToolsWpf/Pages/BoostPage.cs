using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static MuniTools.Ui;

namespace MuniTools.Pages;

/// Aceleração em 1 clique para quem está usando pela primeira vez: tudo seguro e reversível.
public class BoostPage : UserControl
{
    record Step(string Glyph, string Title, string Desc, Func<Task<string>> Run)
    {
        public CheckBox Box; public TextBlock Status; public TextBlock Icon;
    }

    readonly List<Step> _steps;
    readonly Button _go;
    readonly SelectionBar _bar = new() { Margin = new Thickness(6, 10, 0, 0) };
    readonly TextBlock _summary = T("", "H2", m: new Thickness(0, 4, 0, 0));
    bool _running;

    public BoostPage()
    {
        Content = Page("Acelerar meu PC", "Faz em um clique o que mais deixa o PC lento, só com ajustes seguros. Antes de tudo é criado um ponto de restauração para você poder voltar atrás.", out var root);

        _steps = new()
        {
            new("", "Criar ponto de restauração", "A rede de segurança: se algo não ficar bom, dá para voltar.", async () =>
            {
                int before = (await Task.Run(Backup.Points)).Count;
                await Task.Run(Tweaks.CreateRestorePoint);
                return (await Task.Run(Backup.Points)).Count > before ? "Criado." : "O Windows não criou (pode já existir um de hoje).";
            }),
            new("", "Limpar arquivos inúteis", "Temporários, Lixeira, caches de navegadores e sobras do Windows Update.", async () =>
            {
                long freed = await Task.Run(() => Cleaner.Items().Where(i => i.IsChecked).Sum(i => { try { return Cleaner.Clean(i).freed; } catch { return 0L; } }));
                return $"{Util.Size(freed)} liberados.";
            }),
            new("", "Aplicar ajustes recomendados", "Desliga propagandas, sugestões e rastreamento do Windows e acelera menus. Tudo pode ser desfeito na tela Otimizar.", async () =>
            {
                int n = await Task.Run(() =>
                {
                    int c = 0;
                    foreach (var t in Tweaks.All().Where(t => t.Recommended))
                        try { if (!Tweaks.IsApplied(t)) { Tweaks.Set(t, true); c++; } } catch { }
                    return c;
                });
                return n == 0 ? "Já estavam aplicados." : $"{n} ajuste(s) aplicados.";
            }),
            new("", "Remover apps desnecessários", "Notícias, Clima, Clipchamp, Solitaire e outros que vêm com o Windows. Dá para reinstalar pela Store.", async () =>
            {
                var bloat = await Task.Run(() => Appx.Load().Where(a => a.Bloat).ToList());
                int n = await Task.Run(() => bloat.Count(Appx.Remove));
                return bloat.Count == 0 ? "Nenhum encontrado." : $"{n} de {bloat.Count} removido(s).";
            }),
            new("", "Verificar programas na inicialização", "Conta quantos programas abrem junto com o Windows. Não desliga nada sozinho.", async () =>
            {
                int on = await Task.Run(() => { try { return StartupItems(); } catch { return -1; } });
                return on < 0 ? "Não foi possível ler." : on > 6 ? $"{on} programas iniciam com o Windows. Desligue os que não usa na tela Inicialização." : $"{on} programa(s): tudo certo.";
            }),
        };

        var card = new StackPanel();
        foreach (var s in _steps)
        {
            s.Box = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            s.Icon = Ui.Icon(s.Glyph, 18, "Accent"); s.Icon.Width = 28;
            s.Status = T("", "Sub", wrap: false); s.Status.VerticalAlignment = VerticalAlignment.Center; s.Status.MaxWidth = 420;
            s.Box.Click += (_, _) => _bar.Clicked(s);
            var left = new DockPanel();
            DockPanel.SetDock(s.Box, Dock.Left); left.Children.Add(s.Box);
            DockPanel.SetDock(s.Icon, Dock.Left); left.Children.Add(s.Icon);
            left.Children.Add(V(T(s.Title, "H2"), T(s.Desc, "Sub")));
            var row = Row(left, s.Status); row.Padding = new Thickness(16, 12, 16, 12);
            card.Children.Add(row);
        }
        _go = Btn("Acelerar agora", Go, true, ""); _go.Padding = new Thickness(24, 10, 24, 10); _go.FontSize = 15;
        var head = new DockPanel();
        DockPanel.SetDock(_go, Dock.Right); head.Children.Add(_go);
        head.Children.Add(V(T("O que vai ser feito", "H2"), T("Leva de 2 a 5 minutos. Pode continuar usando o PC enquanto isso.", "Sub")));
        root.Children.Add(new Border { Style = S("Card"), Child = V(head, _bar, card, _summary) });
        _bar.Setup(() => _steps, s => ((Step)s).Box.IsChecked == true, (s, v) => ((Step)s).Box.IsChecked = v, _ => true,
            changed: () => _go.IsEnabled = !_running && _steps.Any(s => s.Box.IsChecked == true));
        root.Children.Add(T("Quer mais? Depois rode o Teste de estresse para conferir o resfriamento e veja Espaço em disco para achar o que está ocupando o SSD.", "Sub", m: new Thickness(4, 4, 0, 0)));
    }

    static int StartupItems()
    {
        int n = 0;
        foreach (var hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
        {
            using var k = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            using var a = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
            if (k == null) continue;
            foreach (var name in k.GetValueNames())
            {
                var b = a?.GetValue(name) as byte[];
                if (b == null || b.Length == 0 || b[0] % 2 == 0) n++;
            }
        }
        return n;
    }

    async void Go(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        var todo = _steps.Where(s => s.Box.IsChecked == true).ToList();
        if (todo.Count == 0) return;
        using var work = Work.Begin();
        _running = true; _go.IsEnabled = false; _go.Content = "Acelerando...";
        _bar.IsEnabled = false;
        foreach (var s in _steps) s.Box.IsEnabled = false;
        _summary.Text = "";
        foreach (var s in todo)
        {
            s.Status.Text = "Fazendo..."; s.Status.Foreground = B("Accent"); s.Icon.Text = "";
            try
            {
                string r;
                if (App.Demo) { await Task.Delay(500); r = "Concluído"; } else r = await s.Run();
                s.Status.Text = r; s.Status.Foreground = B("Good"); s.Icon.Text = ""; s.Icon.Foreground = B("Good");
            }
            catch (Exception ex) { s.Status.Text = "Falhou: " + ex.Message; s.Status.Foreground = B("Warn"); s.Icon.Text = ""; s.Icon.Foreground = B("Warn"); }
        }
        if (!App.Demo) { AppSettings.I.BoostDone = true; AppSettings.I.Save(); }
        _summary.Text = "Pronto! Reinicie o PC para todos os ajustes fazerem efeito.";
        _summary.Foreground = B("Good");
        _go.Content = "Concluído"; _running = false;
    }
}
