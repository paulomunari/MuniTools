using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static MuniTools.Ui;

namespace MuniTools.Pages;

/// Verificação completa: vírus, imagem do Windows, arquivos do sistema e disco, em sequência.
public class ScanPage : UserControl
{
    /// Uma etapa na tela: caixa de marcação, opção, estado e resultado.
    class Step
    {
        public string Name, Tool, Typical;
        public string Blocked;             // por que não pode rodar agora
        public bool Unmarked;              // desmarcada só porque não pode rodar
        public bool Repairing;             // mexendo em arquivos do sistema: parar no meio não é bom
        public Func<CancellationToken, Task<StepResult>> Run;
        public StepResult Result;
        public readonly CheckBox Box = new() { IsChecked = true, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 14, 0) };
        public readonly ComboBox Option = new() { MinWidth = 230, HorizontalAlignment = HorizontalAlignment.Left };
        public readonly WrapPanel Options = new() { Margin = new Thickness(0, 8, 0, 0) };
        public readonly TextBlock Text = T("", m: new Thickness(0, 8, 0, 0)), State = new() { FontSize = 11 };
        public Border Badge;
        public bool On => Blocked == null && Box.IsChecked == true;
    }

    readonly Step _virus, _dism, _sfc, _disk;
    readonly List<Step> _steps;
    readonly SelectionBar _sel = new();
    readonly StackPanel _list = new(), _summary = new(), _threats = new(), _sched = new();
    readonly Border _summaryCard, _threatCard, _admin;
    readonly Button _start, _stop, _offline, _repair, _details, _pick;
    readonly TextBlock _now = T("", "Sub", m: new Thickness(0, 12, 0, 0)), _folder = T("", "Sub", wrap: false);
    readonly ProgressBar _bar = new() { Height = 6, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed, Maximum = 100 };
    readonly TextBox _console = Ui.Console();
    readonly ComboBox _repairDisk = new() { MinWidth = 200, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(500) };

    // saída técnica: escrita por outra thread, mostrada pelo relógio da tela
    readonly List<string> _log = new();
    bool _logChanged; readonly ScanProgress _progress = new();
    CancellationTokenSource _cts;
    Step _current; int _index, _count; DateTime _since;
    string _path; bool _busyAction;

    public ScanPage()
    {
        Content = Page("Verificação completa", "Procura vírus, arquivos corrompidos e erros no disco com as ferramentas do próprio Windows.", out var root);

        _virus = new() { Name = "Vírus e outras ameaças", Tool = "Microsoft Defender", Run = c => Scans.Virus(_virus.Option.SelectedIndex + 1, _path, Line, c) };
        Options(_virus, "Rápida: locais mais atacados", "Completa: todos os arquivos", "Pasta ou disco escolhido");
        _dism = new() { Name = "Imagem do Windows", Tool = "DISM", Typical = "5 a 40 min", Run = c => Scans.Dism(_dism.Option.SelectedIndex == 0, Line, () => { _dism.Repairing = true; _progress.Reset(); }, c) };
        Options(_dism, "Completa: procura danos agora", "Rápida: lê o último registro");
        _sfc = new() { Name = "Arquivos do sistema", Tool = "SFC", Typical = "2 a 15 min", Run = c => { _sfc.Repairing = true; return Scans.Sfc(Line, c, n => _progress.Parts = n); } };
        _disk = new() { Name = "Sistema de arquivos do disco", Tool = "chkdsk", Typical = "2 a 10 min", Run = c => Scans.Disk(DiskOf(_disk.Option), Line, c) };
        _steps = new() { _virus, _dism, _sfc, _disk };
        _pick = Btn("Escolher...", (_, _) => PickPath()); _pick.Margin = new Thickness(8, 0, 0, 0);
        _virus.Options.Children.Add(_pick); _virus.Options.Children.Add(_folder);
        _folder.VerticalAlignment = VerticalAlignment.Center; _folder.MaxWidth = 320; _folder.Margin = new Thickness(8, 0, 0, 0);
        _pick.Visibility = _folder.Visibility = Visibility.Collapsed;
        _virus.Option.SelectionChanged += (_, _) => _pick.Visibility = _folder.Visibility = _virus.Option.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;

        _admin = Row(H(Icon("\uE7BA", 14, "Warn"), T("  Abra o MuniTools como administrador para usar esta tela.", fg: "Warn")));
        _admin.Margin = new Thickness(0, 0, 0, 14); _admin.Visibility = Visibility.Collapsed;
        root.Children.Add(_admin);

        // ---- Etapas ----
        _start = Btn("Verificar agora", Start, true, "\uE721");
        _stop = Btn("Parar", Stop, false, "\uE71A"); _stop.Visibility = Visibility.Collapsed;
        root.Children.Add(Section("\uE9D5", "O que verificar", "Uma etapa roda depois da outra. Você pode continuar usando o PC e trocar de tela.", out var body, "Accent", _start, _stop));
        _sel.Margin = new Thickness(0, 12, 0, 0);
        body.Children.Add(_sel);
        body.Children.Add(_list);
        Describe(_virus, "Procura programas maliciosos e trata o que achar.");
        Describe(_dism, "Confere a cópia que o Windows usa para se consertar. Se houver dano, baixa os arquivos certos da Microsoft.");
        Describe(_sfc, "Compara os arquivos do Windows com os originais e troca os corrompidos.");
        Describe(_disk, "Procura erros na organização dos arquivos, sem reiniciar e sem desligar o disco.");
        _sel.Setup(() => _steps, o => ((Step)o).Box.IsChecked == true, (o, v) => ((Step)o).Box.IsChecked = v,
            recommended: o => { var s = (Step)o; if (s == _virus || s == _dism) s.Option.SelectedIndex = 0; return true; }, // volta também ao modo indicado
            selectable: o => ((Step)o).Blocked == null, changed: Buttons);

        _now.Visibility = Visibility.Collapsed;
        body.Children.Add(_now);
        _bar.Foreground = B("Accent"); _bar.Background = B("Line"); _bar.BorderThickness = new Thickness(0);
        body.Children.Add(_bar);
        _details = Btn("Mostrar detalhes técnicos", (_, _) => ToggleLog());
        _details.Style = S("Ghost"); _details.HorizontalAlignment = HorizontalAlignment.Left; _details.Margin = new Thickness(0, 10, 0, 0); _details.Visibility = Visibility.Collapsed;
        body.Children.Add(_details); body.Children.Add(_console);

        // ---- Resumo e ameaças ----
        _summaryCard = Section("\uE8FD", "Resumo", null, out var sb); sb.Children.Add(_summary);
        _summaryCard.Visibility = Visibility.Collapsed; root.Children.Add(_summaryCard);
        _threatCard = Section("\uE83D", "Ameaças encontradas", "O que o Defender achou nesta verificação e o que ainda está pendente.", out var tb, "Bad",
            Btn("Abrir Segurança do Windows", (_, _) => { if (!DemoStop()) Util.OpenUrl("windowsdefender://threat"); }));
        tb.Children.Add(_threats); _threatCard.Visibility = Visibility.Collapsed; root.Children.Add(_threatCard);

        // ---- Ações que reiniciam ----
        _offline = Btn("Reiniciar e verificar...", Offline);
        root.Children.Add(Section("\uE777", "Verificação de vírus fora do Windows",
            "Para vírus que se escondem com o Windows aberto. O PC reinicia, o Defender verifica por cerca de 15 minutos e o Windows volta sozinho.", out _, "Warn", _offline));

        _repair = Btn("Agendar reparo...", Repair);
        root.Children.Add(Section("\uEDA2", "Reparar o disco ao reiniciar",
            "Use quando a verificação achar erros no disco. O reparo acontece antes de o Windows abrir e pode demorar.", out var db, "Warn", _repairDisk, _repair));
        db.Children.Add(T("Este agendamento sempre faz o reparo. O comando chkntfs /c é diferente: só age se o Windows já tiver marcado o disco com problema.", "Sub", m: new Thickness(0, 8, 0, 0)));
        db.Children.Add(_sched);

        _tick.Tick += (_, _) => Tick();
        FillDisks();
        if (App.Demo) FillDemo();
        Buttons();
        Loaded += async (_, _) => await Refresh();
    }

    // ================= montagem =================
    static void Options(Step s, params string[] names)
    {
        foreach (var n in names) s.Option.Items.Add(new ComboBoxItem { Content = n });
        s.Option.SelectedIndex = 0;
    }

    void Describe(Step s, string desc)
    {
        s.Badge = new Border { Background = B("Line"), CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 2, 8, 3), VerticalAlignment = VerticalAlignment.Top, Child = s.State, Visibility = Visibility.Collapsed };
        s.Text.Visibility = Visibility.Collapsed;
        if (s != _sfc) s.Options.Children.Insert(0, s.Option);
        var title = H(T(s.Name, wrap: false), Badge(s.Tool));
        var row = Row(V(title, T(desc, "Sub", m: new Thickness(0, 3, 0, 0)), s == _sfc ? null : s.Options, s.Text), s.Badge);
        DockPanel.SetDock(s.Box, Dock.Left);
        ((DockPanel)row.Child).Children.Insert(0, s.Box);
        s.Box.Click += (_, _) => _sel.Clicked(s);
        _list.Children.Add(row);
    }

    static string DiskOf(ComboBox c) => (c.SelectedItem as ComboBoxItem)?.Tag as string;

    void FillDisks()
    {
        var disks = Scans.Disks();
        foreach (var c in new[] { _disk.Option, _repairDisk })
        {
            var cur = DiskOf(c);
            c.Items.Clear();
            foreach (var d in disks) c.Items.Add(new ComboBoxItem { Content = d.Text, Tag = d.Letter });
            c.SelectedItem = c.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == cur) ?? c.Items.Cast<ComboBoxItem>().FirstOrDefault();
        }
    }

    /// Relê discos, estado do Defender e agendamentos ao abrir a tela.
    async Task Refresh()
    {
        if (_cts != null) return;
        var (def, sched) = await Task.Run(() => (Scans.Defender(), App.Demo ? new List<string>() : Scans.Scheduled()));
        if (_cts != null || _busyAction) return;
        if (!App.Demo) FillDisks();
        bool admin = App.Demo || Scans.IsAdmin; var no = admin ? null : Scans.NeedAdmin.Text;
        _admin.Visibility = admin ? Visibility.Collapsed : Visibility.Visible;
        Block(_virus, def.Why ?? no); Block(_dism, no); Block(_sfc, no);
        Block(_disk, no ?? (_disk.Option.Items.Count == 0 ? "Nenhum disco fixo com o sistema NTFS foi encontrado." : null));
        _sel.Refresh(); ShowScheduled(sched); Buttons();
    }

    static void Block(Step s, string why)
    {
        s.Blocked = why;
        // etapa que não pode rodar fica desmarcada; se voltar a poder, a marca volta
        if (why != null && s.Box.IsChecked == true) { s.Box.IsChecked = false; s.Unmarked = true; }
        else if (why == null && s.Unmarked) { s.Box.IsChecked = true; s.Unmarked = false; }
        s.Box.IsEnabled = why == null; s.Options.Visibility = why == null ? Visibility.Visible : Visibility.Collapsed;
        if (why != null) { s.Badge.Visibility = Visibility.Collapsed; Say(s, why, "Warn"); }
        else if (s.Result == null) s.Text.Visibility = Visibility.Collapsed;
        else ShowResult(s);
    }

    static void Say(Step s, string text, string color) { s.Text.Text = text; s.Text.Foreground = B(color); s.Text.Visibility = Visibility.Visible; }

    void Buttons()
    {
        bool run = _cts != null, free = !run && !_busyAction, admin = App.Demo || Scans.IsAdmin;
        _start.Visibility = run ? Visibility.Collapsed : Visibility.Visible; _stop.Visibility = run ? Visibility.Visible : Visibility.Collapsed;
        _start.IsEnabled = free && _steps.Any(s => s.On);
        _offline.IsEnabled = free && admin && _virus.Blocked == null;
        _repair.IsEnabled = free && admin && _repairDisk.Items.Count > 0;
        // bloqueia mouse e teclado das opções enquanto roda
        foreach (var e in _steps.SelectMany(s => new UIElement[] { s.Box, s.Option, _pick })) e.IsEnabled = free && !_steps.Any(s => s.Box == e && s.Blocked != null);
        _sel.IsEnabled = free;
    }

    static void Taken() => Dialog.Show("Já existe uma verificação rodando", "Espere ela terminar, ou pare na tela em que ela começou.", DlgKind.Info);

    internal static bool DemoStop()
    {
        if (App.Demo) Dialog.Show("Modo demonstração", "Aqui nada é executado de verdade.");
        return App.Demo;
    }

    bool PickPath()
    {
        var f = PickFolder("Escolha a pasta ou o disco para procurar vírus");
        if (f == null) return false;
        _path = f; _folder.Text = f; _folder.ToolTip = f;
        return true;
    }

    // ================= verificação =================
    async void Start(object sender, RoutedEventArgs e)
    {
        if (DemoStop() || _cts != null || _busyAction) return;
        var todo = _steps.Where(s => s.On).ToList();
        if (todo.Count == 0) return;
        if (todo.Contains(_virus) && _virus.Option.SelectedIndex == 2 && _path == null && !PickPath()) return;
        if (!Scans.TryBegin()) { Taken(); return; }
        var cts = _cts = new CancellationTokenSource();
        try
        {
            foreach (var s in _steps)
            {
                s.Result = null; s.Text.Visibility = Visibility.Collapsed; Mark(s, s.On ? "Na fila" : null, "SubFg");
                if (s.Blocked != null) Say(s, s.Blocked, "Warn");
            }
            lock (_log) { _log.Clear(); _logChanged = true; }
            _summaryCard.Visibility = _threatCard.Visibility = Visibility.Collapsed;
            _now.Visibility = _bar.Visibility = _details.Visibility = Visibility.Visible;
            _virus.Typical = _virus.Option.SelectedIndex switch { 0 => "2 a 15 min", 1 => "de uma a várias horas", _ => null };
            _count = todo.Count; _index = 0; Buttons(); _tick.Start();
            var began = DateTime.Now;
            foreach (var s in todo)
            {
                _index++;
                if (cts.IsCancellationRequested) { Finish(s, new(ScanLevel.Stopped, "Não foi verificado.")); continue; }
                _current = s; _since = DateTime.Now; s.Repairing = false; _progress.Reset();
                Mark(s, "Verificando", "Accent"); Line("==== " + s.Tool + " ====", false); Tick();
                StepResult r;
                try { r = await s.Run(cts.Token); }
                catch (OperationCanceledException) { r = new(ScanLevel.Stopped, "Parada antes do fim. O resultado não é conhecido."); }
                catch (Exception ex) { Line(ex.Message, false); r = new(ScanLevel.Unknown, "Não foi possível fazer esta etapa.", "Veja os detalhes técnicos e tente de novo."); }
                ScanProgress.Remember(KeyOf(s), DateTime.Now - _since, r); Finish(s, r);
            }
            ShowThreats(todo.Contains(_virus) ? await Task.Run(() => (Scans.Threats(began.AddSeconds(-5)) ?? new()).Union(Scans.Threats(null) ?? new()).ToList()) : new());
            ShowSummary();
        }
        finally
        {
            _tick.Stop(); Tick(); _current = null; _cts = null; cts.Dispose(); Scans.End();
            _now.Visibility = _bar.Visibility = Visibility.Collapsed; Buttons();
        }
    }

    static void Finish(Step s, StepResult r) { s.Result = r; s.Repairing = false; ShowResult(s); }

    static void ShowResult(Step s)
    {
        var (name, color) = Look(s.Result.Level);
        Mark(s, name, color); Say(s, s.Result.Text, color);
    }

    static (string name, string color) Look(ScanLevel l) => l switch
    {
        ScanLevel.Good => ("Tudo certo", "Good"), ScanLevel.Fixed => ("Consertado", "Good"), ScanLevel.Warn => ("Aviso", "Warn"), ScanLevel.Bad => ("Problema", "Bad"),
        ScanLevel.Stopped => ("Parada", "SubFg"), _ => ("Sem resposta", "Warn")
    };

    static void Mark(Step s, string text, string color)
    {
        s.Badge.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
        if (text != null) { s.State.Text = text; s.State.Foreground = B(color); }
    }

    void Stop(object sender, RoutedEventArgs e)
    {
        var cts = _cts; if (cts == null) return;
        if (_current?.Repairing == true && !Dialog.Ask("Parar durante um reparo?",
            "O Windows pode estar trocando arquivos do sistema agora. Parar no meio pode deixar o reparo incompleto. O mais seguro é esperar esta etapa terminar.", "Parar mesmo assim", "Continuar verificando", DlgKind.Danger)) return;
        if (_cts == cts) cts.Cancel(); // pode ter terminado enquanto a pergunta estava aberta
    }

    // ================= andamento =================
    void Line(string l, bool replace)
    {
        _progress.Feed(l);
        lock (_log)
        {
            if (_log.Count > 0 && (replace || ScanProgress.IsBar(l) && ScanProgress.IsBar(_log[^1]))) _log[^1] = l; else _log.Add(l);
            if (_log.Count > 2000) _log.RemoveRange(0, 500);
            _logChanged = true;
        }
    }

    /// Nome da verificação para lembrar quanto levou. Pasta escolhida varia demais para comparar.
    string KeyOf(Step s) => s == _sfc ? "SFC" : s == _disk ? "chkdsk " + DiskOf(s.Option) : s == _virus && s.Option.SelectedIndex == 2 ? null : s.Tool + " " + s.Option.SelectedIndex;

    void Tick()
    {
        if (_current != null)
        {
            var t = DateTime.Now - _since; int p = _progress.Percent;
            _bar.IsIndeterminate = p < 0; if (p >= 0) Motion.To(_bar, p);
            _now.Text = $"Etapa {_index} de {_count}: {_current.Name}  •  rodando há {ScanProgress.Clock(t)}" + _progress.Text(_current.Typical, KeyOf(_current))
                + (_current.Repairing ? "  •  não desligue o PC" : "");
        }
        if (_console.Visibility != Visibility.Visible) return;
        string text = null;
        lock (_log) if (_logChanged) { text = string.Join("\n", _log); _logChanged = false; }
        if (text != null) { _console.Text = text; _console.ScrollToEnd(); }
    }

    void ToggleLog()
    {
        bool show = _console.Visibility != Visibility.Visible;
        _console.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _details.Content = show ? "Esconder detalhes técnicos" : "Mostrar detalhes técnicos";
        lock (_log) _logChanged = true;
        Tick();
    }

    // ================= resumo =================
    void ShowSummary()
    {
        _summary.Children.Clear();
        var done = _steps.Where(s => s.Result != null).ToList();
        int bad = done.Count(s => s.Result.Level is ScanLevel.Bad or ScanLevel.Warn), unsure = done.Count(s => s.Result.Level is ScanLevel.Unknown or ScanLevel.Stopped);
        var text = bad > 0 ? L.N(bad, "{0} etapa precisa da sua atenção.", "{0} etapas precisam da sua atenção.")
            : unsure == done.Count ? "Nenhuma etapa terminou, então não dá para dizer como o PC está."
            : unsure > 0 ? L.N(unsure, "{0} etapa ficou sem resposta. As outras não têm problema pendente.", "{0} etapas ficaram sem resposta. As outras não têm problema pendente.")
            : "Nenhum problema pendente no que foi verificado.";
        _summary.Children.Add(T(text, size: 15, fg: bad + unsure > 0 ? "Warn" : "Good", m: new Thickness(0, 6, 0, 4)));
        foreach (var s in done)
        {
            var c = Look(s.Result.Level).color;
            var ic = Icon(c == "Good" ? "\uE73E" : c == "SubFg" ? "\uE71A" : "\uE7BA", 13, c); ic.Margin = new Thickness(0, 3, 12, 0); ic.VerticalAlignment = VerticalAlignment.Top;
            var d = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(ic, Dock.Left); d.Children.Add(ic);
            d.Children.Add(V(T(s.Name), T(s.Result.Text, "Sub"), s.Result.Next == null ? null : NextStep(s.Result.Next)));
            _summary.Children.Add(d);
        }
        _summaryCard.Visibility = Visibility.Visible;
    }

    static UIElement NextStep(string next)
    {
        var d = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
        var l = T("O que fazer:", fg: "Accent", wrap: false, m: new Thickness(0, 0, 6, 0)); DockPanel.SetDock(l, Dock.Left);
        d.Children.Add(l); d.Children.Add(T(next));
        return d;
    }

    void ShowThreats(List<ThreatInfo> list)
    {
        _threats.Children.Clear();
        _threatCard.Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var t in list.Take(30))
            _threats.Children.Add(Row(V(T(t.Name), T(t.Where, "Sub"), T(t.Date.ToString("g"), "Sub")), Badge(t.Pending ? "Pendente" : "Tratada", t.Pending ? "Bad" : "Good")));
        if (list.Count > 30) _threats.Children.Add(T("A lista completa está na Segurança do Windows.", "Sub", m: new Thickness(0, 8, 0, 0)));
    }

    // ================= ações com reinício =================
    async void Offline(object sender, RoutedEventArgs e)
    {
        if (!Dialog.Ask("Reiniciar para procurar vírus?", "O PC vai reiniciar em instantes e ficar cerca de 15 minutos sem poder ser usado. Salve seu trabalho e feche os programas antes de continuar.",
            "Já salvei, reiniciar", "Cancelar", DlgKind.Danger) || DemoStop()) return;
        await Exclusive(async () =>
        {
            var err = await Scans.OfflineScan();
            if (err == null) Dialog.Show("Verificação aceita", "O Windows vai reiniciar em instantes. O resultado aparece depois no histórico da Segurança do Windows.", DlgKind.Success);
            else Dialog.Show("Não foi possível", "O Windows recusou a verificação de vírus fora do sistema. Tente pela Segurança do Windows, em Opções de verificação.", DlgKind.Warning, new[] { err });
        });
    }

    async void Repair(object sender, RoutedEventArgs e)
    {
        var disk = DiskOf(_repairDisk); if (disk == null) return;
        bool sys = disk == Scans.SystemDisk;
        if (!Dialog.Ask($"Reparar o disco {disk}?", sys
                ? "O reparo começa na próxima vez que você reiniciar e pode levar de minutos a horas, sem poder usar o PC. Copie antes os arquivos importantes. Você pode cancelar enquanto não reiniciar."
                : "Se nenhum programa estiver usando este disco, o reparo começa agora e ele fica indisponível até terminar, sem opção de parar. Se estiver em uso, fica para a próxima reinicialização. Feche os arquivos abertos nele e copie o que for importante.",
            sys ? "Agendar reparo" : "Reparar", "Cancelar", DlgKind.Danger) || DemoStop()) return;
        await Exclusive(async () =>
        {
            await Dialog.Progress("Preparando o reparo", $"Falando com o Windows sobre o disco {disk}. Se o reparo começar agora, pode demorar.",
                () => Task.Run(() => Scans.ScheduleRepair(disk)),
                r => r switch
                {
                    0 => ("Reparo terminado", $"O Windows terminou o reparo do disco {disk}. Verifique o disco de novo para confirmar.", DlgKind.Success),
                    1 => ("Reparo agendado", $"O disco {disk} será reparado na próxima vez que você reiniciar o PC.", DlgKind.Success),
                    _ => ("Não foi possível", $"O Windows não aceitou o reparo do disco {disk} (código {r}).", DlgKind.Warning)
                });
            ShowScheduled(await Task.Run(Scans.Scheduled));
        });
    }

    void ShowScheduled(List<string> disks)
    {
        _sched.Children.Clear();
        if (disks.Count == 0) return;
        _sched.Children.Add(Row(H(Icon("\uE823", 14, "Warn"), T("  Reparo marcado para a próxima reinicialização:", wrap: false), T("  " + string.Join(", ", disks), wrap: false)), Btn("Cancelar reparo", CancelRepair)));
    }

    async void CancelRepair(object sender, RoutedEventArgs e)
    {
        if (!Dialog.Ask("Cancelar o reparo do disco?", "A verificação de discos ao ligar volta ao padrão do Windows, em todos os discos. Se você excluiu algum disco dela com o chkntfs /x, precisará excluir de novo.", "Cancelar reparo", "Manter")) return;
        await Exclusive(async () =>
        {
            if (!await Scans.CancelRepair()) Dialog.Show("Não foi possível", "O reparo do disco continua marcado para a próxima reinicialização.", DlgKind.Warning);
            ShowScheduled(await Task.Run(Scans.Scheduled));
        });
    }

    /// Uma ação por vez, e nunca junto com a verificação.
    async Task Exclusive(Func<Task> work)
    {
        if (_cts != null || _busyAction) return;
        if (!Scans.TryBegin()) { Taken(); return; }
        _busyAction = true; Buttons();
        try { await work(); }
        catch (Exception ex) { Dialog.Show("Algo deu errado", "O Windows não concluiu o pedido. Tente de novo.", DlgKind.Error, new[] { ex.Message }); }
        finally { _busyAction = false; Scans.End(); Buttons(); }
    }

    // ================= demonstração =================
    void FillDemo()
    {
        Finish(_virus, Scans.VirusResult(0, "", new()));
        Finish(_dism, Scans.DismCheck(0, "No component store corruption detected.", true));
        Finish(_sfc, Scans.SfcResult(SfcVerdict.Fixed, 0));
        Finish(_disk, Scans.DiskResult("C:", 0, 1));
        lock (_log) _log.AddRange(new[] { "==== DISM ====", "[==========================100.0%==========================]", "No component store corruption detected." });
        _details.Visibility = Visibility.Visible;
        ShowSummary();
    }
}
