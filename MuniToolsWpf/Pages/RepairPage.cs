using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static MuniTools.Ui;

namespace MuniTools.Pages;

/// Backup (pontos de restauração e drivers), reparo do Windows e dispositivos com problema.
public class RepairPage : UserControl
{
    readonly StackPanel _points = new(), _devices = new();
    readonly TextBox _console = Ui.Console();
    readonly TextBlock _repairStatus = T("", "Sub", m: new Thickness(0, 10, 0, 0));
    readonly Button _sfc, _full, _chk; Button _details;
    readonly ProgressBar _bar = new() { Height = 6, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed, Maximum = 100 };
    readonly TextBlock _elapsed = T("", "Sub", m: new Thickness(0, 6, 0, 0));
    bool _loaded;

    public RepairPage()
    {
        Content = Page("Reparar e backup", "Crie uma rede de segurança antes de mexer no PC e conserte o Windows quando ele começar a dar problema.", out var root);

        // ---- Pontos de restauração ----
        root.Children.Add(Section("", "Pontos de restauração",
            "Uma \"foto\" do sistema. Se algo der errado depois de instalar um programa ou driver, você volta para ela. Seus arquivos pessoais não são afetados.",
            out var pb, "Accent", Btn("Criar agora", CreatePoint, true, ""), Btn("Voltar a um ponto...", (_, _) => Backup.OpenRestore())));
        pb.Children.Add(_points);

        // ---- Backup de drivers ----
        root.Children.Add(Section("", "Backup de drivers",
            "Salva uma cópia de todos os drivers instalados. Útil antes de formatar: depois é só apontar o Windows para essa pasta.",
            out _, "Accent", Btn("Salvar drivers...", ExportDrivers, false, "")));

        // ---- Reparar Windows ----
        _sfc = Btn("Verificação rápida", (_, _) => RunRepair(0), false);
        _full = Btn("Reparo completo", (_, _) => RunRepair(1), true);
        _chk = Btn("Verificar disco", (_, _) => RunRepair(2), false);
        root.Children.Add(Section("", "Verificar e reparar o Windows",
            "Procura arquivos do sistema corrompidos e conserta. Use quando o PC estiver travando, dando tela azul ou com recursos que pararam de funcionar.",
            out var rb, "Good"));
        var acts = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) }; foreach (var b in new[] { _full, _sfc, _chk }) acts.Children.Add(b); rb.Children.Add(acts);
        rb.Children.Add(V(T("Reparo completo (DISM e SFC): 5 a 40 min. Confere tudo e, se precisar, baixa arquivos da Microsoft.", "Sub", m: new Thickness(0, 8, 0, 0)), T("Verificação rápida (SFC): 2 a 15 min. Confere os arquivos do sistema e troca os corrompidos.", "Sub", m: new Thickness(0, 3, 0, 0)), T("Verificar disco (chkdsk): 2 a 10 min. Procura erros no sistema de arquivos, sem reiniciar.", "Sub", m: new Thickness(0, 3, 0, 0))));
        rb.Children.Add(_repairStatus); _repairStatus.Visibility = _elapsed.Visibility = Visibility.Collapsed;
        _bar.Foreground = B("Accent"); _bar.Background = B("Line"); _bar.BorderThickness = new Thickness(0);
        rb.Children.Add(_bar); rb.Children.Add(_elapsed);
        _details = Btn("Mostrar detalhes técnicos", (_, _) =>
        {
            bool show = _console.Visibility != Visibility.Visible;
            _console.Visibility = show ? Visibility.Visible : Visibility.Collapsed; _details.Content = show ? "Esconder detalhes técnicos" : "Mostrar detalhes técnicos";
            if (show) _console.ScrollToEnd();
        });
        _details.Style = S("Ghost"); _details.HorizontalAlignment = HorizontalAlignment.Left; _details.Margin = new Thickness(0, 8, 0, 0); _details.Visibility = Visibility.Collapsed;
        rb.Children.Add(_details); rb.Children.Add(_console);

        // ---- Dispositivos ----
        root.Children.Add(Section("", "Dispositivos com problema",
            "Peças do PC sem driver ou com erro (os que aparecem com ponto de exclamação no Gerenciador de Dispositivos).",
            out var db, "Warn", Btn("Procurar de novo", async (_, _) => await LoadDevices(true)), Btn("Gerenciador de Dispositivos", (_, _) => Devices.OpenManager())));
        db.Children.Add(_devices);

        Loaded += async (_, _) => { if (_loaded) return; _loaded = true; await Task.WhenAll(LoadPoints(), LoadDevices(false)); };
    }

    async Task LoadPoints()
    {
        _points.Children.Clear(); _points.Children.Add(Loader("Lendo pontos de restauração..."));
        var list = await Task.Run(Backup.Points);
        _points.Children.Clear();
        if (list.Count == 0)
        {
            bool prot = await Task.Run(Backup.ProtectionOn);
            _points.Children.Add(Row(T(prot ? "Nenhum ponto de restauração encontrado. Recomendado criar um agora."
                : "A Proteção do Sistema está desligada, por isso não há pontos de restauração. \"Criar agora\" liga a proteção e já cria o primeiro.", fg: "Warn")));
            return;
        }
        foreach (var p in list.Take(6))
            _points.Children.Add(Row(H(Icon("", 14, "SubFg"), T($"  {p.Date:dd/MM/yyyy HH:mm}", wrap: false), T("   " + p.Desc, "Sub", wrap: false))));
        if (list.Count > 6) _points.Children.Add(T($"e mais {list.Count - 6} ponto(s) mais antigos.", "Sub", m: new Thickness(0, 6, 0, 0)));
    }

    async void CreatePoint(object s, RoutedEventArgs e)
    {
        if (ScanPage.DemoStop()) return;
        var before = (await Task.Run(Backup.Points)).Count;
        await Dialog.Progress("Criando ponto de restauração", "Isso leva de 30 segundos a alguns minutos...",
            () => Task.Run(() => { Tweaks.CreateRestorePoint(); return Backup.Points().Count; }),
            n => n > before ? ("Pronto", "Ponto de restauração criado. Se algo der errado, use \"Voltar a um ponto...\".", DlgKind.Success)
                            : ("Não foi possível", "O Windows não criou o ponto. Verifique se a Proteção do Sistema está ativada no disco C:.", DlgKind.Warning));
        await LoadPoints();
    }

    async void ExportDrivers(object s, RoutedEventArgs e)
    {
        if (ScanPage.DemoStop()) return;
        var folder = PickFolder("Escolha onde salvar o backup dos drivers (de preferência um pendrive ou HD externo)");
        if (folder == null) return;
        await Dialog.Progress("Salvando drivers", "Copiando todos os drivers instalados...",
            () => Task.Run(() => Backup.ExportDrivers(folder)),
            r => r.count > 0 ? ("Backup concluído", L.N(r.count, "{0} driver salvo em:", "{0} drivers salvos em:") + "\n" + r.folder, DlgKind.Success) : ("Nada foi salvo", "Não foi possível exportar os drivers.", DlgKind.Warning));
    }

    async void RunRepair(int kind)
    {
        if (ScanPage.DemoStop()) return;
        if (!Scans.TryBegin()) { Dialog.Show("Já existe uma verificação rodando", "Espere ela terminar, ou pare na tela em que ela começou.", DlgKind.Info); return; }
        _sfc.IsEnabled = _full.IsEnabled = _chk.IsEnabled = false;
        _console.Text = ""; _details.Visibility = _repairStatus.Visibility = _elapsed.Visibility = Visibility.Visible;
        _repairStatus.Foreground = B("SubFg");
        _bar.Visibility = Visibility.Visible; _bar.IsIndeterminate = true; _bar.Value = 0;
        var started = DateTime.Now; string typical = kind == 0 ? "2 a 15 min" : kind == 1 ? "5 a 40 min" : "2 a 10 min", key = kind == 0 ? "SFC" : kind == 1 ? "completo" : "chkdsk C:";
        var progress = new ScanProgress();
        var clock = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        void Tick()
        {
            int p = progress.Percent; _bar.IsIndeterminate = p < 0; if (p >= 0) Motion.To(_bar, p);
            _elapsed.Text = $"Em andamento há {ScanProgress.Clock(DateTime.Now - started)}" + progress.Text(typical, key) + "  •  pode continuar usando o PC";
        }
        clock.Tick += (_, _) => Tick(); clock.Start(); Tick();
        string last = "";
        void Line(string l, bool replace)
        {
            l = l.TrimEnd(); if (l.Length == 0) return;
            progress.Feed(l); if (ScanProgress.IsBar(l) && ScanProgress.IsBar(last)) replace = true; last = l;
            Dispatcher.Invoke(() =>
            {
                if (replace && _console.Text.Length > 0)
                {
                    int i = _console.Text.TrimEnd('\n').LastIndexOf('\n');
                    _console.Text = (i < 0 ? "" : _console.Text[..(i + 1)]) + l + "\n";
                }
                else _console.AppendText(l + "\n");
                _console.ScrollToEnd();
            });
        }
        var results = new List<StepResult>();
        try
        {
            if (kind == 1)
            {
                _repairStatus.Text = "Etapa 1 de 2: conferindo e consertando a imagem do Windows (DISM)...";
                results.Add(await Scans.Dism(true, Line, () => { }, default));
            }
            if (kind <= 1)
            {
                _repairStatus.Text = kind == 1 ? "Etapa 2 de 2: verificando os arquivos do sistema (SFC)..." : "Verificando os arquivos do sistema (SFC)...";
                progress.Reset();
                results.Add(await Scans.Sfc(Line, default, n => progress.Parts = n));
            }
            else
            {
                _repairStatus.Text = "Verificando o disco C: (chkdsk, sem reiniciar)...";
                results.Add(await Scans.Disk("C:", Line, default));
            }
        }
        catch (Exception ex) { Line("Erro: " + ex.Message, false); results.Add(new(ScanLevel.Unknown, "Não foi possível fazer esta etapa.", "Veja os detalhes técnicos e tente de novo.")); }
        finally { Scans.End(); }

        // cada etapa conta: uma falha do DISM não some se o SFC terminar bem
        bool good = results.All(r => r.Level is ScanLevel.Good or ScanLevel.Fixed);
        clock.Stop(); _bar.Visibility = Visibility.Collapsed;
        _elapsed.Text = $"Levou {ScanProgress.Clock(DateTime.Now - started)}.";
        ScanProgress.Remember(key, DateTime.Now - started, results.FirstOrDefault(r => r.Level is ScanLevel.Unknown or ScanLevel.Stopped) ?? results[^1]);
        _repairStatus.Text = string.Join("\n", results.SelectMany(r => new[] { r.Text, r.Next }).Where(x => x != null).Distinct());
        _repairStatus.Foreground = B(good ? "Good" : "Warn");
        _sfc.IsEnabled = _full.IsEnabled = _chk.IsEnabled = true;
    }

    async Task LoadDevices(bool rescan)
    {
        _devices.Children.Clear(); _devices.Children.Add(Loader(rescan ? "Procurando dispositivos e drivers..." : "Verificando dispositivos..."));
        var list = await Task.Run(() => { if (rescan) Devices.Rescan(); return Devices.Problems(); });
        _devices.Children.Clear();
        if (list.Count == 0) { _devices.Children.Add(Row(H(Icon("", 14, "Good"), T("  Todos os dispositivos estão funcionando.", fg: "Good")))); return; }
        foreach (var d in list)
        {
            var dev = d;
            _devices.Children.Add(Row(V(T(dev.Name, wrap: false), T(dev.Meaning, "Sub")),
                Btn("Procurar driver", (_, _) => Util.OpenUrl("https://www.google.com/search?q=" + Uri.EscapeDataString(dev.Name + " driver"))),
                Btn("Copiar ID", (_, _) => Clipboard.SetText(dev.Id ?? ""))));
        }
        _devices.Children.Add(T("Dica: o Windows Update (tela Atualizações) também instala drivers. Se não resolver, procure no site do fabricante da placa-mãe.", "Sub", m: new Thickness(0, 8, 0, 0)));
    }
}
