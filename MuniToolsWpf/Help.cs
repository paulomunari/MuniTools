using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using static MuniTools.Ui;

namespace MuniTools;

/// Ajuda do programa: como usar, novidades, dados e relato de problema.
/// Cobre a janela principal com um fundo escuro; Esc, Fechar e clique fora fecham.
public class HelpWindow : Window
{
    public const int HowTo = 0, WhatsNew = 1, Data = 2, Report = 3;
    static readonly string[] Names = { "Como usar", "Novidades", "Meus dados", "Relatar problema" };

    public static bool IsOpen => Application.Current.Windows.OfType<HelpWindow>().Any();

    /// Abre a ajuda numa das partes. Com onlyNews, mostra só as novidades da versão instalada e o botão "Entendi".
    public static void Open(int part = HowTo, bool onlyNews = false)
    {
        if (!IsOpen) new HelpWindow(MainWindow.Instance, part, onlyNews).ShowDialog();
    }

    public HelpWindow(Window owner, int part, bool onlyNews)
    {
        Title = "Ajuda do MuniTools";
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = owner.FontFamily; FontSize = owner.FontSize;
        Owner = owner;
        var area = (FrameworkElement)owner.Content;
        var pos = PresentationSource.FromVisual(area).CompositionTarget.TransformFromDevice.Transform(area.PointToScreen(new Point()));
        Left = pos.X; Top = pos.Y; Width = area.ActualWidth; Height = area.ActualHeight;

        var close = new Button { Content = "\uE8BB", FontFamily = (FontFamily)Application.Current.Resources["Icons"], FontSize = 12, Style = S("Ghost"), Width = 40, Height = 40, Padding = new Thickness(0), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, ToolTip = "Fechar" };
        AutomationProperties.SetName(close, L.T("Fechar"));
        close.Click += (_, _) => Close();

        var head = new DockPanel { Margin = new Thickness(26, 20, 16, 14) };
        DockPanel.SetDock(close, Dock.Right); head.Children.Add(close);
        head.Children.Add(onlyNews
            ? V(T("Novidades do MuniTools", size: 20), T($"Você está na versão {Updater.CurrentText}.", "Sub"))
            : V(T("Ajuda", size: 20), T($"MuniTools {Updater.CurrentText}", "Sub")));
        ((TextBlock)((StackPanel)head.Children[1]).Children[0]).FontWeight = FontWeights.SemiBold;

        var body = new ScrollViewer { Padding = new Thickness(26, 0, 22, 22), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);

        if (onlyNews)
        {
            var ok = Btn("Entendi", (_, _) => Close(), true);
            ok.HorizontalAlignment = HorizontalAlignment.Right; ok.Margin = new Thickness(0); ok.MinWidth = 110; ok.IsDefault = true;
            var foot = new Border { Background = B("Side"), CornerRadius = new CornerRadius(0, 0, 12, 12), Padding = new Thickness(20, 14, 20, 14), Child = ok };
            DockPanel.SetDock(foot, Dock.Bottom); root.Children.Add(foot);
            body.Content = NewsPart(true);
            Loaded += (_, _) => ok.Focus();
        }
        else
        {
            void Show(int i)
            {
                body.Content = i switch { WhatsNew => NewsPart(), Data => DataPart(), Report => ReportPart(), _ => HowToPart() };
                body.ScrollToTop();
            }
            var tabs = Tabs(Names, Show);
            tabs.Background = B("Bg"); tabs.Margin = new Thickness(26, 0, 22, 16);
            DockPanel.SetDock(tabs, Dock.Top); root.Children.Add(tabs);
            var tab = (RadioButton)((StackPanel)tabs.Child).Children[part];
            foreach (RadioButton r in ((StackPanel)tabs.Child).Children) r.GotKeyboardFocus += (_, _) => r.IsChecked = true; // setas do teclado trocam de aba
            if (part == 0) Show(0); else tab.IsChecked = true;
            Loaded += (_, _) => tab.Focus();
        }
        root.Children.Add(body);

        var card = new Border
        {
            Background = B("CardBg"), CornerRadius = new CornerRadius(12), BorderBrush = B("Line"), BorderThickness = new Thickness(1),
            Width = 720, Margin = new Thickness(24), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Child = root,
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.5, Color = Colors.Black }
        };
        // as partes têm tamanhos diferentes: altura fixa para a janela não pular ao trocar de aba
        if (!onlyNews) card.Height = Math.Min(600, Math.Max(0, Height - 48));
        var back = new Border { Background = new SolidColorBrush(Color.FromArgb(0xA0, 0, 0, 0)), Child = card };
        if (owner.WindowState != WindowState.Maximized) back.CornerRadius = new CornerRadius(0, 0, 8, 8);
        back.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == back) Close(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        Content = back;
    }

    // ---------- partes ----------
    static UIElement HowToPart()
    {
        var steps = new[]
        {
            "A tela Início mostra como está o PC agora: temperatura, memória e espaço livre.",
            "Para uma melhora geral, abra Acelerar (1 clique). Desmarque o que não quiser antes de começar.",
            "Para liberar espaço, abra Limpeza, veja o que foi encontrado e escolha o que limpar.",
            "Não achou uma função? Procure no campo do menu (Ctrl+F) com suas palavras, como \"internet lenta\".",
            "Mudou de ideia? Os ajustes da tela Otimizar podem ser desligados lá mesmo.",
            "Antes de mudanças maiores, crie um ponto de restauração em Reparar e backup.",
        };
        var sp = new StackPanel();
        for (int i = 0; i < steps.Length; i++)
        {
            var n = new Grid { Width = 28, Height = 28, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
            n.Children.Add(new System.Windows.Shapes.Ellipse { Fill = B("Accent"), Opacity = 0.18 });
            n.Children.Add(new TextBlock { Text = (i + 1).ToString(), Foreground = B("Accent"), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            var t = T(steps[i]); t.VerticalAlignment = VerticalAlignment.Center; t.LineHeight = 20;
            var d = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            DockPanel.SetDock(n, Dock.Left); d.Children.Add(n); d.Children.Add(t);
            sp.Children.Add(d);
        }
        return sp;
    }

    /// Com onlyCurrent (janela que abre depois de atualizar), só a versão instalada; na ajuda, todas.
    static UIElement NewsPart(bool onlyCurrent = false)
    {
        var sp = new StackPanel();
        foreach (var e in News.All.Where(e => !onlyCurrent || e.Version == Updater.CurrentText))
        {
            var ver = T("Versão " + e.Version, "H2");
            var date = T(e.Date.ToString("d"), "Sub", m: new Thickness(10, 0, 0, 0)); date.VerticalAlignment = VerticalAlignment.Center;
            var line = H(ver, date, e.Version == Updater.CurrentText ? Badge("Sua versão", "Good") : null);
            line.Margin = new Thickness(0, sp.Children.Count == 0 ? 0 : 14, 0, 4);
            sp.Children.Add(line);
            foreach (var it in e.Items) sp.Children.Add(Item(it));
        }
        return sp;
    }

    static UIElement DataPart()
    {
        var path = T(AppSettings.FolderText, wrap: false); path.FontFamily = new FontFamily("Cascadia Mono, Consolas"); path.FontSize = 12.5; path.VerticalAlignment = VerticalAlignment.Center;
        return V(
            Head("O que fica salvo neste PC", true),
            Para("Suas configurações, o registro das limpezas automáticas e a lista usada para desfazer a organização dos Downloads. Fica tudo nesta pasta:"),
            Row(path, Btn("Abrir pasta", (_, _) => Util.OpenInExplorer(AppSettings.Folder))),
            Para("Para ter uma cópia, copie essa pasta. Se você desinstalar o MuniTools, ela continua no PC, a não ser que você marque a opção de apagar também as configurações.", 10),
            Para("Ajustes, bloqueios e limpezas agendadas ficam no próprio Windows. Antes de bloquear anúncios, o MuniTools guarda uma cópia do arquivo hosts original."),

            Head("O que vai para a internet"),
            Para("O MuniTools não tem conta nem estatísticas de uso e não envia seus arquivos. Ele só usa a internet nestes casos:"),
            Item("Atualização do MuniTools: cerca de uma vez por dia, ao abrir, consulta o GitHub e informa a versão que você usa. Dá para desligar em Sobre e atualizações."),
            Item("Senha vazada: sua senha não sai do PC. Só os 5 primeiros caracteres de um código gerado a partir dela (hash) vão para o serviço Have I Been Pwned."),
            Item("Rede e internet: o teste de velocidade troca dados aleatórios com a Cloudflare, e o teste de conexão chama o Google e a Cloudflare."),
            Item("Bloqueio de anúncios: baixa do GitHub uma lista pública de endereços."),
            Item("Atualizações, antivírus e reparo: usam o Windows Update, o winget e o Defender, que falam com a Microsoft e com os sites dos programas atualizados."),
            Item("Procurar driver: abre no navegador uma busca do Google com o nome do dispositivo."),
            Para("Como em qualquer acesso à internet, esses serviços veem o endereço IP da sua conexão.", 6),

            Head("O que dá para recuperar"),
            Item("Vão para a Lixeira: duplicados, arquivos grandes, instaladores antigos e sobras de programas desinstalados."),
            Item("São apagados direto: os itens marcados na Limpeza, que também pode esvaziar a Lixeira, e o que você puser no Destruidor de arquivos."),
            Item("Acelerar (1 clique) pede ao Windows um ponto de restauração antes de começar, se esse item estiver marcado. Ele desfaz mudanças no sistema, mas não recupera arquivos pessoais."));
    }

    static UIElement ReportPart()
    {
        var go = Btn("Relatar problema", (_, _) => Updater.Open(Updater.ReportUrl), true, "\uE8A7");
        go.HorizontalAlignment = HorizontalAlignment.Left; go.Margin = new Thickness(0, 8, 0, 0);
        AutomationProperties.SetName(go, L.T("Relatar problema"));
        return V(
            Para("Achou um erro ou tem uma sugestão? O botão abre no navegador uma página que monta a mensagem para você enviar por e-mail ou pelo GitHub."),
            Para("O MuniTools informa à página só o nome do programa, a versão e o idioma. Nada é enviado até você mandar."),
            go);
    }

    static TextBlock Head(string text, bool first = false) => T(text, "H2", m: new Thickness(0, first ? 0 : 14, 0, 6));

    static TextBlock Para(string text, double top = 0)
    {
        var t = T(text, fg: "SubFg", m: new Thickness(0, top, 0, 8)); t.LineHeight = 20;
        return t;
    }

    static DockPanel Item(string text)
    {
        var dot = new System.Windows.Shapes.Ellipse { Width = 5, Height = 5, Fill = B("Accent"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, 8, 11, 0) };
        var t = T(text); t.LineHeight = 20;
        var d = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
        DockPanel.SetDock(dot, Dock.Left); d.Children.Add(dot); d.Children.Add(t);
        return d;
    }
}
