using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using static MuniTools.Ui;

namespace MuniTools.Pages;

// ===================== Processos =====================
public class ProcPage : UserControl
{
    readonly StackPanel _list = new();
    readonly Dictionary<string, (ProcItem item, Border row)> _rows = new(StringComparer.OrdinalIgnoreCase);
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly TextBlock _summary = T("", "Sub");
    readonly TextBox _search = new() { Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
    bool _byRam, _busy;

    public ProcPage()
    {
        Content = Page("Processos", "O que está rodando agora e quanto pesa. Programas com vários processos (como navegadores) aparecem juntos.", out var root);
        _search.Foreground = B("Fg"); _search.CaretBrush = B("Fg");
        var ph = T("Procurar programa...", "Sub", 14); ph.IsHitTestVisible = false; ph.Margin = new Thickness(3, 0, 0, 0); ph.VerticalAlignment = VerticalAlignment.Center;
        _search.TextChanged += (_, _) => { ph.Visibility = _search.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; Reorder(); };
        var sg = new Grid { Margin = new Thickness(16, 0, 0, 0) }; sg.Children.Add(_search); sg.Children.Add(ph);
        var bar = new DockPanel();
        var tabs = Tabs(new[] { "Mais CPU", "Mais memória" }, i => { _byRam = i == 1; Reorder(); }); tabs.Margin = new Thickness(0); tabs.Background = B("Bg");
        DockPanel.SetDock(tabs, Dock.Left); bar.Children.Add(tabs); bar.Children.Add(sg);
        root.Children.Add(new Border { Style = S("Card"), Padding = new Thickness(10, 8, 10, 8), Child = bar });
        _summary.Margin = new Thickness(4, 0, 0, 4);
        root.Children.Add(_summary);
        _list.Children.Add(Loader("Medindo o uso de cada programa..."));
        root.Children.Add(_list);
        _timer.Tick += async (_, _) => await Tick();
        IsVisibleChanged += async (_, _) => { if (IsVisible) { _timer.Start(); await Tick(); } else _timer.Stop(); };
    }

    async Task Tick()
    {
        if (_busy) return; _busy = true;
        try
        {
            var items = await Task.Run(Procs.Sample);
            if (_rows.Count == 0) { await Task.Delay(800); items = await Task.Run(Procs.Sample); _list.Children.Clear(); }
            var names = new HashSet<string>(items.Select(i => i.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var k in _rows.Keys.Where(k => !names.Contains(k)).ToList()) { _list.Children.Remove(_rows[k].row); _rows.Remove(k); }
            foreach (var it in items)
            {
                if (_rows.TryGetValue(it.Name, out var r)) { r.item.Cpu = it.Cpu; r.item.Ram = it.Ram; r.item.Count = it.Count; }
                else _rows[it.Name] = (it, MakeRow(it));
            }
            long ram = items.Sum(i => i.Ram);
            _summary.Text = $"{items.Sum(i => i.Count)} processos  •  CPU {SensorService.I.CpuLoad:0}%  •  RAM em uso pelos programas: {Util.Size(ram)}";
            Reorder();
        }
        catch { }
        _busy = false;
    }

    Border MakeRow(ProcItem it)
    {
        var cpu = T("", wrap: false); cpu.Width = 70; cpu.TextAlignment = TextAlignment.Right; cpu.SetBinding(TextBlock.TextProperty, new Binding(nameof(ProcItem.CpuText)) { Source = it });
        var ram = T("", wrap: false); ram.Width = 90; ram.TextAlignment = TextAlignment.Right; ram.SetBinding(TextBlock.TextProperty, new Binding(nameof(ProcItem.RamText)) { Source = it });
        var cnt = T("", "Sub", wrap: false); cnt.SetBinding(TextBlock.TextProperty, new Binding(nameof(ProcItem.CountText)) { Source = it });
        var kill = Btn("Encerrar", async (_, _) =>
        {
            if (!Dialog.Ask("Encerrar programa", $"Fechar \"{it.Friendly}\" agora? Trabalho não salvo nele será perdido.", "Encerrar", "Cancelar", DlgKind.Warning)) return;
            int n = await Task.Run(() => Procs.Kill(it.Name));
            if (n == 0) Dialog.Show("Não foi possível", "O Windows não deixou encerrar este processo.", DlgKind.Warning);
            await Tick();
        });
        kill.Margin = new Thickness(16, 0, 0, 0);
        if (it.Protected) { kill.IsEnabled = false; kill.ToolTip = "Processo essencial do Windows."; }
        var left = V(H(T(it.Friendly, wrap: false), it.Friendly != it.Name ? T("  " + it.Name + ".exe", "Sub", wrap: false) : null), cnt);
        var row = Row(left, cpu, ram, kill);
        row.Padding = new Thickness(14, 6, 10, 6); row.Margin = new Thickness(0, 0, 12, 4); row.Background = B("CardBg");
        return row;
    }

    void Reorder()
    {
        var q = _search.Text.Trim();
        var order = _rows.Values.Where(r => q.Length == 0 || r.item.Friendly.Contains(q, StringComparison.OrdinalIgnoreCase) || r.item.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => _byRam ? r.item.Ram : r.item.Cpu).ThenByDescending(r => r.item.Ram).Take(80).Select(r => r.row).ToList();
        bool same = order.Count == _list.Children.Count && order.Select((r, i) => ReferenceEquals(_list.Children[i], r)).All(x => x);
        if (same) return;
        _list.Children.Clear(); foreach (var r in order) _list.Children.Add(r);
    }
}

// ===================== Teste de estresse =====================
public class StressPage : UserControl
{
    readonly Canvas _chart = new() { Height = 220, ClipToBounds = true, Background = Brushes.Transparent };
    readonly Polyline _line = new() { StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round };
    readonly Polyline _fanLine = new() { StrokeThickness = 1.5, Opacity = 0.6, StrokeDashArray = new DoubleCollection { 3, 2 } };
    readonly TextBlock _temp = T("—", "Big"), _max = T("—", "Big"), _fan = T("—", "Big"), _time = T("—", "Big"), _verdict = T("", "Sub", 14, m: new Thickness(0, 12, 0, 0));
    readonly ComboBox _dur = new() { Width = 130, Margin = new Thickness(0, 0, 8, 0) };
    readonly TextBlock _empty = new() { Text = "O gráfico aparece aqui quando o teste começar.", FontSize = 13 };
    readonly Button _go;
    readonly List<(double t, double temp, double fan)> _data = new();
    CancellationTokenSource _cts;

    public StressPage()
    {
        Content = Page("Teste de estresse", "Coloca o processador no máximo por alguns minutos e mostra se o resfriamento aguenta. Ótimo para conferir o cooler e a pasta térmica.", out var root);
        foreach (var m in new[] { 1, 3, 5, 10 }) _dur.Items.Add(new ComboBoxItem { Content = $"{m} minuto(s)", Tag = m });
        _dur.SelectedIndex = 1;
        _go = Btn("Iniciar teste", Toggle, true, "");
        root.Children.Add(Section("", "Como funciona",
            "Feche jogos e programas pesados antes. O PC vai esquentar e o cooler vai acelerar, isso é normal. O teste para sozinho se a temperatura passar de 95 °C.",
            out _, "Warn", _dur, _go));

        var stats = new UniformGrid4();
        stats.Add("Temperatura agora", _temp); stats.Add("Máxima no teste", _max); stats.Add("Cooler", _fan); stats.Add("Tempo", _time);
        root.Children.Add(stats.Panel);

        _line.Stroke = B("Accent"); _fanLine.Stroke = B("Good");
        _chart.Children.Add(_fanLine); _chart.Children.Add(_line);
        _empty.Foreground = B("SubFg"); Canvas.SetLeft(_empty, 0); Canvas.SetTop(_empty, 95); _chart.Children.Add(_empty);
        var legend = H(new Rectangle { Width = 14, Height = 3, Fill = B("Accent") }, T("  Temperatura (°C)      ", "Sub"), new Rectangle { Width = 14, Height = 3, Fill = B("Good") }, T("  Cooler (RPM)", "Sub"));
        var card = new Border { Style = S("Card"), Child = V(legend, new Border { Margin = new Thickness(0, 10, 0, 0), Child = _chart }, _verdict) };
        root.Children.Add(card);
        _chart.SizeChanged += (_, _) => Redraw();
        if (App.Demo)
        {
            var r = new Random(3);
            for (int i = 0; i <= 180; i++) { double t = 44 + 30 * (1 - Math.Exp(-i / 35.0)) + r.NextDouble() * 1.5; _data.Add((i, t, 1850 + 600 * (1 - Math.Exp(-i / 25.0)) + r.Next(-30, 30))); }
            _empty.Visibility = Visibility.Collapsed;
            _temp.Text = "73 °C"; _max.Text = "75 °C"; _fan.Text = "2440 RPM"; _time.Text = "03:00";
            _verdict.Text = "Máxima de 75 °C (começou em 44 °C): resfriamento ótimo. O cooler acelerou de 1850 para 2440 RPM, funcionando como deveria.";
            _verdict.Foreground = B("Good");
        }
        Unloaded += (_, _) => _cts?.Cancel(); // sair da tela para o teste, para o PC não ficar no máximo esquecido
    }

    class UniformGrid4
    {
        public readonly System.Windows.Controls.Primitives.UniformGrid Panel = new() { Columns = 4 };
        public void Add(string label, TextBlock value) => Panel.Children.Add(new Border { Style = S("Card"), Child = V(T(label, "Sub"), value) });
    }

    async void Toggle(object s, RoutedEventArgs e)
    {
        if (_cts != null) { _cts.Cancel(); return; }
        if (SensorService.I.CpuTempValue == null)
        {
            Dialog.Show("Sem leitura de temperatura", "O MuniTools ainda não consegue ler a temperatura do processador. Ative os sensores na tela Início e tente de novo.", DlgKind.Warning);
            return;
        }
        int minutes = (int)((ComboBoxItem)_dur.SelectedItem).Tag;
        _cts = new CancellationTokenSource(TimeSpan.FromMinutes(minutes));
        var ct = _cts.Token;
        SensorService.I.ForceFast = true;
        _data.Clear(); _verdict.Text = ""; _empty.Visibility = Visibility.Collapsed; _go.Content = "Parar teste"; _dur.IsEnabled = false;
        double startTemp = SensorService.I.CpuTempValue ?? 0, startFan = SensorService.I.FanValue ?? 0, maxT = 0;
        var workers = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => Task.Factory.StartNew(() =>
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            double x = 1.0001;
            while (!ct.IsCancellationRequested) for (int i = 0; i < 2_000_000; i++) x = Math.Sqrt(x * 1.0000001 + i) * 0.999 + Math.Sin(x);
            return x;
        }, TaskCreationOptions.LongRunning)).ToArray();

        var sw = System.Diagnostics.Stopwatch.StartNew(); bool overheat = false;
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(1000, ct); } catch { break; }
            double t = SensorService.I.CpuTempValue ?? 0, f = SensorService.I.FanValue ?? 0;
            maxT = Math.Max(maxT, t);
            _data.Add((sw.Elapsed.TotalSeconds, t, f));
            _temp.Text = $"{t:0} °C"; _max.Text = $"{maxT:0} °C"; _fan.Text = f > 0 ? $"{f:0} RPM" : "—";
            _time.Text = $"{sw.Elapsed:mm\\:ss}";
            _temp.Foreground = B(t >= 90 ? "Bad" : t >= 80 ? "Warn" : "Fg");
            Redraw();
            if (t >= 95) { overheat = true; _cts.Cancel(); }
        }
        await Task.WhenAll(workers);
        SensorService.I.ForceFast = false;
        _cts = null; _go.Content = "Iniciar teste"; _dur.IsEnabled = true;

        double endFan = _data.Count > 0 ? _data.Skip(Math.Max(0, _data.Count - 10)).Average(d => d.fan) : 0;
        string fanNote = startFan > 0 && endFan > 0 ? (endFan > startFan * 1.15 ? $" O cooler acelerou de {startFan:0} para {endFan:0} RPM, funcionando como deveria." : " O cooler quase não acelerou: confira se ele está bem conectado e se a curva de ventilação na BIOS está em modo automático.") : "";
        if (!overheat && sw.Elapsed.TotalSeconds < 60) { _verdict.Text = $"Teste interrompido cedo ({sw.Elapsed:mm\\:ss}). Para um resultado confiável, deixe rodar pelo menos 3 minutos. Máxima até aqui: {maxT:0} °C."; _verdict.Foreground = B("Warn"); }
        else if (overheat) { _verdict.Text = $"Teste interrompido: chegou a {maxT:0} °C. O resfriamento não está dando conta. Limpe a poeira, confira o cooler e troque a pasta térmica." + fanNote; _verdict.Foreground = B("Bad"); }
        else if (maxT >= 90) { _verdict.Text = $"Máxima de {maxT:0} °C: quente demais. Vale limpar o cooler e trocar a pasta térmica." + fanNote; _verdict.Foreground = B("Bad"); }
        else if (maxT >= 80) { _verdict.Text = $"Máxima de {maxT:0} °C: aceitável, mas no limite. Uma limpeza ou um cooler melhor ajudaria." + fanNote; _verdict.Foreground = B("Warn"); }
        else if (maxT > 0) { _verdict.Text = $"Máxima de {maxT:0} °C (começou em {startTemp:0} °C): resfriamento ótimo." + fanNote; _verdict.Foreground = B("Good"); }
    }

    void Redraw()
    {
        double w = _chart.ActualWidth, h = _chart.ActualHeight;
        if (w <= 0 || _data.Count < 2) { _line.Points = new(); _fanLine.Points = new(); return; }
        double tMax = Math.Max(_data[^1].t, 30);
        double lo = 25, hi = 100, fanHi = Math.Max(3000, _data.Max(d => d.fan) * 1.1);
        _line.Points = new PointCollection(_data.Select(d => new Point(d.t / tMax * w, h - (Math.Clamp(d.temp, lo, hi) - lo) / (hi - lo) * h)));
        _fanLine.Points = new PointCollection(_data.Where(d => d.fan > 0).Select(d => new Point(d.t / tMax * w, h - d.fan / fanHi * h)));
    }
}

// ===================== Energia e bateria =====================
public class PowerPage : UserControl
{
    readonly StackPanel _plans = new(), _battery = new();
    bool _loaded;

    public PowerPage()
    {
        Content = Page("Energia e bateria", "Escolha entre economizar energia ou ter o máximo de desempenho, e veja a saúde da bateria (em notebooks).", out var root);
        root.Children.Add(Section("", "Plano de energia", "Equilibrado é o ideal para a maioria. Alto desempenho deixa o PC mais rápido, mas gasta mais energia e esquenta um pouco mais.",
            out var pb, "Accent", Btn("Adicionar \"Desempenho máximo\"", async (_, _) => { await Task.Run(Power.AddUltimate); await LoadPlans(); })));
        pb.Children.Add(_plans);
        root.Children.Add(Section("", "Bateria", null, out var bb, "Good"));
        bb.Children.Add(_battery);
        Loaded += async (_, _) => { if (_loaded) return; _loaded = true; await Task.WhenAll(LoadPlans(), LoadBattery()); };
    }

    static string Hint(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("máximo") || n.Contains("ultimate") || n.Contains("supremo")) return "Desempenho máximo: sem economia nenhuma. Bom para jogos e edição em PCs de mesa.";
        if (n.Contains("alto") || n.Contains("high")) return "Mais rápido, gasta mais energia.";
        if (n.Contains("econom") || n.Contains("saver")) return "Gasta menos, mas deixa o PC mais lento.";
        if (n.Contains("equilib") || n.Contains("balanced")) return "Recomendado: acelera quando precisa e economiza quando está parado.";
        return "";
    }

    async Task LoadPlans()
    {
        _plans.Children.Clear(); _plans.Children.Add(Loader("Lendo planos de energia..."));
        var list = await Task.Run(Power.Plans);
        _plans.Children.Clear();
        foreach (var p in list)
        {
            var plan = p;
            UIElement right = plan.Active ? H(Icon("", 14, "Good"), T("  Ativo", fg: "Good")) : Btn("Ativar", async (_, _) => { await Task.Run(() => Power.SetActive(plan.Guid)); await LoadPlans(); });
            _plans.Children.Add(Row(V(T(plan.Name), T(Hint(plan.Name), "Sub")), right));
        }
    }

    async Task LoadBattery()
    {
        _battery.Children.Add(Loader("Lendo a bateria..."));
        var b = await Task.Run(Power.Battery);
        _battery.Children.Clear();
        if (b == null) { _battery.Children.Add(T("Este PC não tem bateria (computador de mesa).", "Sub", m: new Thickness(0, 6, 0, 0))); return; }
        int health = b.Design > 0 && b.Full > 0 ? (int)Math.Round(b.Full * 100.0 / b.Design) : -1;
        _battery.Children.Add(T($"Carga atual: {b.Charge}%", m: new Thickness(0, 6, 0, 0)));
        if (health > 0)
        {
            var hb = T($"Saúde: {Math.Min(health, 100)}% da capacidade original", "H2");
            hb.Foreground = B(health >= 80 ? "Good" : health >= 60 ? "Warn" : "Bad");
            _battery.Children.Add(hb);
            _battery.Children.Add(T(health >= 80 ? "A bateria está em bom estado." : health >= 60 ? "A bateria já perdeu bastante capacidade. Dura menos longe da tomada."
                : "A bateria está bem gasta. Considere trocar.", "Sub"));
        }
        _battery.Children.Add(H(Btn("Relatório completo", async (_, _) =>
        {
            var f = await Task.Run(Power.Report);
            if (f != null) Util.OpenUrl(f);
        }, false, "")));
        ((FrameworkElement)_battery.Children[^1]).Margin = new Thickness(0, 10, 0, 0);
    }
}
