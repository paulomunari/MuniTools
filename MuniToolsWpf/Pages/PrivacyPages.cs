using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static MuniTools.Ui;

namespace MuniTools.Pages;

// ===================== Privacidade =====================
public class PrivacyPage : UserControl
{
    readonly StackPanel _perms = new();
    readonly TextBlock _adStatus = T("", "Sub", m: new Thickness(0, 8, 0, 0));
    readonly PasswordBox _pwd = new() { Width = 280, Height = 34, Padding = new Thickness(10, 6, 10, 6), BorderThickness = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center };
    readonly TextBlock _pwdResult = T("", m: new Thickness(0, 10, 0, 0));
    bool _loaded;

    public PrivacyPage()
    {
        Content = Page("Privacidade", "Veja quem usa sua câmera e microfone, bloqueie anúncios e rastreadores e descubra se suas senhas vazaram.", out var root);

        root.Children.Add(Section("", "Câmera, microfone e localização", "Desligue o acesso geral ou veja quais apps usaram cada recurso e quando.", out var pb, "Accent"));
        pb.Children.Add(_perms);

        // ---- Bloqueador ----
        root.Children.Add(Section("", "Bloqueador de anúncios e rastreadores", "Bloqueia propagandas, rastreadores e sites maliciosos em todos os navegadores e programas de uma vez.", out var ab, "Good"));
        ab.Children.Add(Row(V(T("Opção 1: DNS com bloqueio (AdGuard)  •  recomendado"), T("Leve e não muda nada no seu PC além do DNS. Dá para voltar ao normal na tela Rede e internet.", "Sub")),
            Btn("Ativar", async (_, _) =>
            {
                await Task.Run(() => { foreach (var a in Net.Adapters()) Net.SetDns(a.Name, new[] { "94.140.14.14", "94.140.15.15" }); });
                Dialog.Show("Bloqueio ativado", "O DNS do AdGuard está ativo. Anúncios e rastreadores serão bloqueados em todo o PC.", DlgKind.Success);
            }, true)));
        var hostsBtn = Btn("", null);
        async Task RefreshHosts()
        {
            bool on = await Task.Run(() => Privacy.HostsBlockOn);
            hostsBtn.Content = on ? "Desativar" : "Ativar";
            _adStatus.Text = on ? "Lista de bloqueio no arquivo hosts: ativa." : "";
        }
        hostsBtn.Click += async (_, _) =>
        {
            if (Privacy.HostsBlockOn) { await Task.Run(Privacy.DisableHostsBlock); await RefreshHosts(); return; }
            if (!Dialog.Ask("Bloqueio pelo arquivo hosts", "O MuniTools vai baixar a lista pública StevenBlack (cerca de 80 mil endereços de anúncios e malware) e adicioná-la ao arquivo hosts do Windows. Uma cópia do original fica salva.\n\nAlguns antivírus avisam quando o arquivo hosts muda; isso é esperado.",
                "Ativar", "Cancelar", DlgKind.Question)) return;
            await Dialog.Progress("Ativando bloqueio", "Baixando a lista de bloqueio...", () => Privacy.EnableHostsBlock(),
                n => ("Bloqueio ativado", $"{n:N0} endereços de anúncios e rastreadores bloqueados.", DlgKind.Success));
            await RefreshHosts();
        };
        ab.Children.Add(Row(V(T("Opção 2: lista de bloqueio no arquivo hosts"), T("Funciona mesmo com outro DNS. Mais completa, mas a lista não se atualiza sozinha.", "Sub")), hostsBtn));
        ab.Children.Add(_adStatus);

        // ---- Senhas ----
        _pwd.Background = B("Bg"); _pwd.Foreground = B("Fg"); _pwd.CaretBrush = B("Fg");
        _pwd.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) Check(s, null); };
        root.Children.Add(Section("", "Minha senha vazou?", "Confere se uma senha aparece em vazamentos de dados conhecidos (base Have I Been Pwned, mais de 900 milhões de senhas).", out var sb, "Warn"));
        var hint = T("Digite uma senha para testar", "Sub", 13); hint.IsHitTestVisible = false; hint.Margin = new Thickness(12, 0, 0, 0); hint.VerticalAlignment = VerticalAlignment.Center;
        _pwd.PasswordChanged += (_, _) => hint.Visibility = _pwd.Password.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        var pg = new Grid(); pg.Children.Add(_pwd); pg.Children.Add(hint);
        var pwBox = new Border { Background = B("Bg"), CornerRadius = new CornerRadius(6), BorderBrush = B("Line"), BorderThickness = new Thickness(1), Child = pg };
        sb.Children.Add(new Border { Margin = new Thickness(0, 10, 0, 0), Child = H(pwBox, new Border { Width = 8 }, Btn("Verificar", Check, true)) });
        sb.Children.Add(T("A senha nunca sai do seu PC: só os 5 primeiros caracteres de uma \"impressão digital\" dela (hash SHA-1) são enviados, e a comparação final é feita aqui.", "Sub", m: new Thickness(0, 6, 0, 0)));
        sb.Children.Add(_pwdResult);
        var email = Btn("Verificar meu e-mail no site", (_, _) => Util.OpenUrl("https://haveibeenpwned.com/"), false, "");
        email.HorizontalAlignment = HorizontalAlignment.Left; email.Margin = new Thickness(0, 10, 0, 0);
        sb.Children.Add(email);

        Loaded += async (_, _) => { if (_loaded) return; _loaded = true; await RefreshHosts(); await LoadPerms(); };
    }

    async Task LoadPerms()
    {
        _perms.Children.Clear(); _perms.Children.Add(Loader("Lendo permissões..."));
        var data = await Task.Run(() => Privacy.Caps.Select(c => (c, on: Privacy.Get(c.key), desk: Privacy.Get(c.key, "NonPackaged"), apps: Privacy.Apps(c.key))).ToList());
        _perms.Children.Clear();
        foreach (var (c, on, desk, apps) in data)
        {
            var cap = c;
            var recent = apps.Where(a => a.LastUsed != null).OrderByDescending(a => a.LastUsed).FirstOrDefault();
            var sub = recent == null ? "Nenhum uso registrado." : $"Último uso: {recent.Name}, em {recent.LastUsed:dd/MM/yyyy HH:mm}";
            var head = Row(H(Icon(cap.glyph, 16), V(T("  " + cap.name), T("  " + sub, "Sub"))), Switch(on, v => Privacy.SetAllowed(cap.key, null, v)));
            var list = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            list.Children.Add(Row(V(T("Programas de desktop (Chrome, Zoom, Discord...)"), T("Liga ou desliga o acesso para todos os programas comuns de uma vez.", "Sub")), Switch(desk, v => Privacy.SetAllowed(cap.key, "NonPackaged", v))));
            foreach (var a in apps.Take(25))
            {
                var app = a;
                var when = T(app.LastUsed is DateTime d ? $"usou em {d:dd/MM/yyyy HH:mm}" : "nunca usou", "Sub", wrap: false);
                UIElement right = app.Desktop ? when : H(when, new Border { Width = 12 }, Switch(app.Allowed, v => Privacy.SetAllowed(cap.key, app.Key, v)));
                list.Children.Add(Row(V(T(app.Name, wrap: false), app.Desktop ? T("Programa de desktop", "Sub") : null), right));
            }
            var exp = new Expander { Header = apps.Count > 0 ? $"Ver {apps.Count} app(s) que pediram acesso" : "Ajustes para programas de desktop", Content = list, Margin = new Thickness(14, 6, 0, 4) };
            _perms.Children.Add(head); _perms.Children.Add(exp);
        }
    }

    async void Check(object s, RoutedEventArgs e)
    {
        var p = _pwd.Password;
        if (string.IsNullOrEmpty(p)) return;
        _pwdResult.Text = "Verificando..."; _pwdResult.Foreground = B("SubFg");
        try
        {
            long n = await Privacy.PwnedCount(p);
            _pwd.Clear();
            if (n == 0) { _pwdResult.Text = "Boa notícia: essa senha não aparece em nenhum vazamento conhecido."; _pwdResult.Foreground = B("Good"); }
            else { _pwdResult.Text = $"Essa senha apareceu {n:N0} vez(es) em vazamentos. Troque-a em todos os lugares onde ela é usada."; _pwdResult.Foreground = B("Bad"); }
        }
        catch (Exception ex) { _pwdResult.Text = "Não foi possível verificar agora: " + ex.Message; _pwdResult.Foreground = B("Warn"); }
    }
}

// ===================== Rede: conexões e firewall (anexado à página Rede) =====================
public static class NetAdvanced
{
    public static Border Build()
    {
        var list = new StackPanel();
        var refresh = Btn("Atualizar", null, false, "");
        var sec = Section("", "Quem está usando a internet", "Programas conectados agora e portas abertas para a rede. Bloqueie um programa para impedir que ele acesse a internet.",
            out var body, "Accent", refresh);
        body.Children.Add(list);
        async Task Load()
        {
            list.Children.Clear(); list.Children.Add(Loader("Lendo conexões..."));
            var (conns, blocked) = await Task.Run(() => (Conns.Load(), Conns.Blocked()));
            list.Children.Clear();
            foreach (var c in conns.Take(40))
            {
                var g = c;
                var info = g.Established > 0 ? $"{g.Established} conexão(ões)" + (g.Remotes.Count > 0 ? "  •  " + string.Join(", ", g.Remotes) : "") : "";
                if (g.Listening.Count > 0) info += (info.Length > 0 ? "  •  " : "") + "aguardando conexões nas portas " + string.Join(", ", g.Listening.Take(6)) + (g.Listening.Count > 6 ? "..." : "");
                bool isBlocked = g.Path != null && blocked.Contains(g.Path, StringComparer.OrdinalIgnoreCase);
                UIElement act = g.Path == null || g.Name.Equals("svchost", StringComparison.OrdinalIgnoreCase) ? T("Sistema", "Sub")
                    : Btn(isBlocked ? "Desbloquear" : "Bloquear internet", async (_, _) =>
                    {
                        if (isBlocked) await Task.Run(() => Conns.Unblock(g.Path));
                        else
                        {
                            if (!Dialog.Ask("Bloquear internet", $"Impedir que \"{g.Name}\" acesse a internet? Dá para desbloquear aqui depois.", "Bloquear", "Cancelar", DlgKind.Warning)) return;
                            await Task.Run(() => Conns.Block(g.Path));
                        }
                        await Load();
                    });
                list.Children.Add(Row(V(H(T(g.Name, wrap: false), isBlocked ? Badge("Bloqueado", "Bad") : null), T(info, "Sub")), act));
            }
            var orphan = blocked.Where(b => !conns.Any(c => string.Equals(c.Path, b, StringComparison.OrdinalIgnoreCase))).ToList();
            if (orphan.Count > 0)
            {
                list.Children.Add(T("Programas bloqueados pelo MuniTools", "H2", m: new Thickness(0, 14, 0, 0)));
                foreach (var b in orphan) { var path = b; list.Children.Add(Row(V(T(Path.GetFileName(path)), T(path, "Sub", wrap: false)), Btn("Desbloquear", async (_, _) => { await Task.Run(() => Conns.Unblock(path)); await Load(); }))); }
            }
        }
        refresh.Click += async (_, _) => await Load();
        sec.Loaded += async (_, _) => { if (sec.Tag == null) { sec.Tag = 1; await Load(); } };
        return sec;
    }
}

// ===================== Automação =====================
public class AutoPage : UserControl
{
    bool _loaded;

    public AutoPage()
    {
        Content = Page("Automação", "Deixe o MuniTools cuidando do PC sozinho: limpeza semanal, alertas de temperatura e início junto com o Windows.", out var root);
        var holder = new StackPanel(); root.Children.Add(holder);
        Loaded += async (_, _) =>
        {
            if (_loaded) return; _loaded = true;
            holder.Children.Add(Loader("Lendo configurações..."));
            var (clean, start, last) = await Task.Run(() => (Auto.Exists(Auto.CleanTask), Auto.Exists(Auto.StartTask), Auto.LastRun()));
            holder.Children.Clear();
            Build(holder, clean, start, last);
        };
    }

    void Build(StackPanel root, bool clean, bool start, string last)
    {
        var st = AppSettings.I;

        // ---- Limpeza semanal ----
        var day = new ComboBox { Width = 130 };
        foreach (var d in new[] { "Domingo", "Segunda", "Terça", "Quarta", "Quinta", "Sexta", "Sábado" }) day.Items.Add(new ComboBoxItem { Content = d });
        day.SelectedIndex = 0;
        var hour = new ComboBox { Width = 90 };
        for (int h = 0; h < 24; h++) hour.Items.Add(new ComboBoxItem { Content = $"{h:00}:00" });
        hour.SelectedIndex = 12;
        bool on = clean;
        void Apply() { if (on) Task.Run(() => Auto.CreateClean(day.SelectedIndex, hour.SelectedIndex)); }
        day.SelectionChanged += (_, _) => Apply(); hour.SelectionChanged += (_, _) => Apply();
        var sw = Switch(clean, v => { on = v; if (v) Apply(); else Task.Run(() => Auto.Delete(Auto.CleanTask)); });
        root.Children.Add(Section("", "Limpeza automática semanal", "Limpa temporários, Lixeira e caches toda semana, sem abrir nenhuma janela. Usa os mesmos itens marcados por padrão na tela Limpeza.",
            out var cb, "Good", sw));
        var opts = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        opts.Children.Add(T("Toda ", "Sub", m: new Thickness(0, 7, 8, 0))); opts.Children.Add(day); opts.Children.Add(T("  às  ", "Sub", m: new Thickness(4, 7, 4, 0))); opts.Children.Add(hour);
        cb.Children.Add(opts);
        cb.Children.Add(T(last == null ? "Ainda não rodou nenhuma vez." : "Última limpeza: " + last, "Sub", m: new Thickness(0, 8, 0, 0)));
        cb.Children.Add(T("Se o PC estiver desligado no horário, a limpeza fica para a próxima semana.", "Sub"));

        // ---- Iniciar com o Windows ----
        root.Children.Add(Section("", "Iniciar com o Windows", "Abre o MuniTools escondido ao lado do relógio (bandeja) para vigiar a temperatura e avisar se algo passar do limite. Usa pouca memória.",
            out _, "Accent", Switch(start, v => Task.Run(() => { if (v) Auto.CreateStartup(); else Auto.Delete(Auto.StartTask); }))));

        // ---- Alertas ----
        var slider = new Slider { Minimum = 60, Maximum = 95, Value = st.TempLimit, Width = 260, IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
        var val = T($"{st.TempLimit:0} °C", "H2", m: new Thickness(12, 0, 0, 0));
        slider.ValueChanged += (_, _) => { st.TempLimit = slider.Value; SensorService.I.TempLimit = slider.Value; val.Text = $"{slider.Value:0} °C"; st.Save(); };
        root.Children.Add(Section("", "Alerta de temperatura", "Mostra um aviso perto do relógio se o processador passar do limite. Para o seu Ryzen, 75 °C é um bom limite no dia a dia.",
            out var ab, "Warn", Switch(st.Alerts, v => { st.Alerts = v; SensorService.I.AlertsEnabled = v; st.Save(); })));
        ab.Children.Add(new Border { Margin = new Thickness(0, 10, 0, 0), Child = H(T("Avisar acima de ", "Sub"), slider, val) });

        // ---- Fechar para a bandeja ----
        root.Children.Add(Section("", "Ao fechar a janela, continuar na bandeja", "Em vez de sair, o MuniTools fica rodando perto do relógio. Para sair de vez, clique com o botão direito no ícone e escolha Sair.",
            out _, "Accent", Switch(st.CloseToTray, v => { st.CloseToTray = v; st.Save(); })));

        root.Children.Add(T("Se você mover o MuniTools.exe de pasta, as automações são atualizadas sozinhas na próxima vez que abrir o programa.", "Sub", m: new Thickness(4, 4, 0, 0)));
    }
}
