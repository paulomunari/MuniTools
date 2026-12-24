using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static MuniTools.Ui;

namespace MuniTools.Pages;

public class AboutPage : UserControl
{
    readonly TextBlock _status = T("", "Sub");
    readonly Button _check;
    UpdateInfo _found;

    public AboutPage()
    {
        Content = Page("Sobre", "Versão, atualizações e onde baixar o MuniTools.", out var root);

        // ---- Cabeçalho com logo ----
        var logo = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/logo256.png")), Width = 64, Height = 64, Margin = new Thickness(0, 0, 18, 0) };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        var name = new TextBlock { FontSize = 26, FontWeight = FontWeights.SemiBold };
        name.Inlines.Add(new System.Windows.Documents.Run("Muni") { Foreground = (Brush)FindResource("Fg") });
        name.Inlines.Add(new System.Windows.Documents.Run("Tools") { Foreground = (Brush)FindResource("Accent") });
        var head = new Border { Style = (Style)FindResource("Card"),
            Child = H(logo, V(name, T($"Versão {Updater.CurrentText}   •   Cuide do seu PC", "Sub"), T("Gratuito, inclusive em empresas.", "Sub"))) };
        root.Children.Add(head);

        // ---- Atualizações ----
        _check = Btn("Procurar atualização", async (_, _) => await Check(true), true, "");
        root.Children.Add(Section("", "Atualizações", "O MuniTools baixa a versão nova do GitHub e instala por cima, mantendo suas configurações.", out var up, "Accent",
            Btn("Ver novidades", (_, _) => HelpWindow.Open(HelpWindow.WhatsNew)), _check));
        up.Children.Add(_status);
        var auto = Switch(AppSettings.I.AutoUpdate, v => { AppSettings.I.AutoUpdate = v; AppSettings.I.Save(); });
        up.Children.Add(Row(V(T("Procurar sozinho ao abrir"), T("Uma vez por dia. Sempre pergunta antes de instalar.", "Sub")), auto));
        _status.Text = AppSettings.I.LastUpdateCheck == default ? "Ainda não procurou." : $"Última verificação: {AppSettings.I.LastUpdateCheck:g}.";
        _status.Margin = new Thickness(0, 0, 0, 8);

        // ---- Idioma ----
        var lang = new ComboBox { Width = 190, VerticalAlignment = VerticalAlignment.Center };
        lang.Items.Add(new ComboBoxItem { Content = "Automático (Windows)", Tag = "auto" });
        for (int i = 0; i < L.Codes.Length; i++) lang.Items.Add(new ComboBoxItem { Content = L.Names[i], Tag = L.Codes[i] });
        string cur = string.IsNullOrEmpty(AppSettings.I.Language) ? "auto" : AppSettings.I.Language;
        foreach (ComboBoxItem it in lang.Items) if ((string)it.Tag == cur) lang.SelectedItem = it;
        lang.SelectionChanged += (_, _) =>
        {
            var code = (string)((ComboBoxItem)lang.SelectedItem).Tag;
            if (code == AppSettings.I.Language) return;
            AppSettings.I.Language = code; AppSettings.I.Save();
            if (Dialog.Ask("Reiniciar o MuniTools?", "O idioma muda depois de reiniciar o MuniTools. Reiniciar agora?", "Reiniciar agora", "Depois"))
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true }); } catch { return; }
                Application.Current.Shutdown();
            }
        };
        root.Children.Add(Section("\uF2B7", "Idioma", "Português, inglês ou espanhol. No automático, segue o idioma do Windows.", out var lg, "Accent"));
        lg.Children.Add(Row(V(T("Idioma do programa"), T("Vale para todas as telas.", "Sub")), lang));

        // ---- Links ----
        root.Children.Add(Section("", "Downloads e links", "Baixe sempre pelos canais oficiais.", out var links, "Good"));
        links.Children.Add(Row(V(T("Página do MuniTools"), T("paulomunari.com.br/MuniTools: telas, funções e download", "Sub")), Btn("Abrir página", (_, _) => Updater.Open(Updater.Page), false, "\uE8A7")));
        links.Children.Add(Row(V(T("Site oficial"), T("paulomunari.com.br: download gratuito, novidades e outros projetos", "Sub")), Btn("Abrir site", (_, _) => Updater.Open(Updater.Site), false, "")));
        links.Children.Add(Row(V(T("Contato"), T(Updater.Email + ": dúvidas, sugestões e licença comercial", "Sub")), Btn("Enviar e-mail", (_, _) => Updater.Open("mailto:" + Updater.Email), false, "\uE715")));
        links.Children.Add(Row(V(T("GitHub"), T("Código-fonte e versões anteriores", "Sub")),
            Btn("Versões", (_, _) => Updater.Open(Updater.Repo + "/releases"), false, "")));
        links.Children.Add(Row(V(T("Relatar problema"), T("Abre uma página que monta a mensagem para enviar por e-mail ou pelo GitHub", "Sub")), Btn("Relatar", (_, _) => Updater.Open(Updater.ReportUrl), false, "")));

        // ---- Licença ----
        root.Children.Add(Section("", "Licença", "Copyright © 2026 Paulo Munari. Uso e modificação liberados, inclusive em empresas (PolyForm Internal Use 1.0.0). Não é permitido vender nem redistribuir. Sem garantia: use por sua conta.", out var lic, "SubFg",
            Btn("Ver licença", (_, _) => Updater.Open(Updater.Repo + "/blob/main/LICENSE.md"))));
        lic.Children.Add(T("Usa LibreHardwareMonitor (MPL 2.0) para ler os sensores e o driver PawnIO.", "Sub"));

        if (App.Demo) _status.Text = "Você está na versão mais recente.";
    }

    async Task Check(bool manual)
    {
        if (_found != null) { await Updater.Offer(_found); return; }
        _check.IsEnabled = false; _status.Text = "Procurando...";
        try
        {
            _found = await Updater.Check();
            if (_found == null) _status.Text = $"Você está na versão mais recente ({Updater.CurrentText}).";
            else
            {
                _status.Text = $"Versão {_found.Version.ToString(3)} disponível.";
                ((TextBlock)((StackPanel)_check.Content).Children[1]).Text = "Atualizar agora";
                await Updater.Offer(_found);
            }
        }
        catch (Exception ex) { _status.Text = "Não foi possível verificar: " + ex.Message; }
        _check.IsEnabled = true;
    }
}
