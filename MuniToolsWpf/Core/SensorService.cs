using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;

namespace MuniTools;

public class SensorVM : Obs
{
    string _v, _min, _max; Brush _color = (Brush)Application.Current.Resources["Fg"];
    public string Name { get; init; }
    public string Value { get => _v; set => Set(ref _v, value); }
    public string Min { get => _min; set => Set(ref _min, value); }
    public string Max { get => _max; set => Set(ref _max, value); }
    public Brush Color { get => _color; set => Set(ref _color, value); }
}

public class SensorGroupVM
{
    public string Title { get; init; }
    public ObservableCollection<SensorVM> Sensors { get; } = new();
}

public class HardwareVM : Obs
{
    string _summary;
    public string Name { get; init; }
    public string Glyph { get; init; }
    public string Summary { get => _summary; set => Set(ref _summary, value); }
    public ObservableCollection<SensorGroupVM> Groups { get; } = new();
    public readonly Dictionary<SensorType, SensorGroupVM> ByType = new();
}

public record Issue(string Text, int Level)
{
    public Brush Brush => (Brush)Application.Current.Resources[Level >= 2 ? "Bad" : Level == 1 ? "Warn" : "Good"];
}

public class SensorService : Obs
{
    public static SensorService I { get; } = new();

    Computer _pc;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Dictionary<string, HardwareVM> _hw = new();
    readonly Dictionary<string, SensorVM> _sensors = new();
    readonly List<double> _hist = new();
    bool _busy;
    DateTime _lastAlert = DateTime.MinValue;

    // Sem ninguém olhando (bandeja ou minimizado), lê a cada 5 s: basta para o alerta de temperatura.
    // O teste de estresse exige 1 s sempre, para parar a tempo se esquentar demais.
    bool _background, _fast;
    public bool Background { set { _background = value; SetPace(); } }
    public bool ForceFast { set { _fast = value; SetPace(); } }
    void SetPace()
    {
        var want = TimeSpan.FromSeconds(_background && !_fast ? 5 : 1);
        if (_timer.Interval == want) return;
        _timer.Interval = want;
        if (want.TotalSeconds == 1 && _pc != null) Tick(); // ao voltar, atualiza na hora
    }

    public ObservableCollection<HardwareVM> Hardware { get; } = new();
    public ObservableCollection<Issue> Issues { get; } = new();
    public event Action<string> Alert;

    // ---- Configuração de alerta ----
    double _limit = 75; bool _alerts = true;
    public double TempLimit { get => _limit; set { Set(ref _limit, Math.Round(value)); } }
    public bool AlertsEnabled { get => _alerts; set => Set(ref _alerts, value); }

    // ---- Resumo para leigos ----
    string _cpuName = "Processador", _cpuTemp = "—", _cpuLine = "", _fan = "—", _fanLine = "", _ram = "—", _ramLine = "",
           _diskFree = "—", _diskLine = "", _gpuLine = "", _title = "Lendo sensores...", _subtitle = "", _sideStatus = "";
    double _cpuLoad, _ramPct, _diskPct;
    bool _driverMissing, _ready;
    Brush _healthBrush = (Brush)Application.Current.Resources["SubFg"], _cpuBrush = (Brush)Application.Current.Resources["Fg"],
          _fanBrush = (Brush)Application.Current.Resources["Fg"];
    string _healthGlyph = "";
    PointCollection _cpuHistory = new();

    public string CpuName { get => _cpuName; set => Set(ref _cpuName, value); }
    public string CpuTempText { get => _cpuTemp; set => Set(ref _cpuTemp, value); }
    public string CpuLine { get => _cpuLine; set => Set(ref _cpuLine, value); }
    public double CpuLoad { get => _cpuLoad; set => Set(ref _cpuLoad, value); }
    public Brush CpuBrush { get => _cpuBrush; set => Set(ref _cpuBrush, value); }
    public PointCollection CpuHistory { get => _cpuHistory; set => Set(ref _cpuHistory, value); }
    public string FanText { get => _fan; set => Set(ref _fan, value); }
    public string FanLine { get => _fanLine; set => Set(ref _fanLine, value); }
    public Brush FanBrush { get => _fanBrush; set => Set(ref _fanBrush, value); }
    public string RamText { get => _ram; set => Set(ref _ram, value); }
    public string RamLine { get => _ramLine; set => Set(ref _ramLine, value); }
    public double RamPct { get => _ramPct; set => Set(ref _ramPct, value); }
    public string DiskFreeText { get => _diskFree; set => Set(ref _diskFree, value); }
    public string DiskLine { get => _diskLine; set => Set(ref _diskLine, value); }
    public double DiskPct { get => _diskPct; set => Set(ref _diskPct, value); }
    public string GpuLine { get => _gpuLine; set => Set(ref _gpuLine, value); }
    public string HealthTitle { get => _title; set => Set(ref _title, value); }
    public string HealthSubtitle { get => _subtitle; set => Set(ref _subtitle, value); }
    public Brush HealthBrush { get => _healthBrush; set => Set(ref _healthBrush, value); }
    public string HealthGlyph { get => _healthGlyph; set => Set(ref _healthGlyph, value); }
    public bool DriverMissing { get => _driverMissing; set => Set(ref _driverMissing, value); }
    public bool Ready { get => _ready; set { Set(ref _ready, value); Raise(nameof(NotReady)); } }
    public bool NotReady => !_ready;
    public float? SsdLife { get; private set; }
    public float? CpuTempValue { get; private set; }
    public float? FanValue { get; private set; }
    List<Issue> _security = new();
    /// Problemas críticos de segurança aparecem também na tela Início.
    public void SetSecurity(IEnumerable<CheckItem> checks) =>
        _security = checks.Where(c => c.Level >= 2).Select(c => new Issue($"Segurança: {c.Title} — {c.Detail}", 2)).ToList();
    public string SideStatus { get => _sideStatus; set => Set(ref _sideStatus, value); }

    static Brush B(string k) => (Brush)Application.Current.Resources[k];

    public static bool PawnIOInstalled()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
        return k != null;
    }

    public void Start()
    {
        if (App.Demo) { StartDemo(); return; }
        if (_pc != null) return;
        Task.Run(() =>
        {
            var pc = new Computer
            {
                IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true,
                IsMemoryEnabled = true, IsStorageEnabled = true, IsControllerEnabled = true
            };
            pc.Open();
            return pc;
        }).ContinueWith(t => Application.Current.Dispatcher.Invoke(() =>
        {
            if (t.IsFaulted) { HealthTitle = "Não foi possível ler os sensores"; HealthSubtitle = t.Exception?.InnerException?.Message; return; }
            _pc = t.Result;
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
            Tick();
        }));
    }

    // ---- Modo demonstração: valores de exemplo realistas, sem ler o hardware ----
    readonly Random _rnd = new(7);
    double _dT = 44, _dF = 1850, _dL = 18;
    void StartDemo()
    {
        HardwareVM Hw(string name, string glyph, params (string group, (string n, string v, string mi, string ma)[] s)[] groups)
        {
            var h = new HardwareVM { Name = name, Glyph = glyph };
            foreach (var (g, ss) in groups)
            {
                var gv = new SensorGroupVM { Title = g };
                foreach (var (n, v, mi, ma) in ss) gv.Sensors.Add(new SensorVM { Name = n, Value = v, Min = mi, Max = ma });
                h.Groups.Add(gv);
            }
            return h;
        }
        Hardware.Clear();
        var cpu = Hw("AMD Ryzen 5 5600", "\uE950",
            ("Temperaturas", new[] { ("Núcleos (Tctl/Tdie)", "44 °C", "38 °C", "61 °C"), ("CCD1", "41 °C", "35 °C", "57 °C") }),
            ("Uso", new[] { ("Total", "18%", "2%", "74%"), ("Núcleo 1", "22%", "0%", "91%"), ("Núcleo 2", "15%", "0%", "88%") }),
            ("Frequências", new[] { ("Núcleo 1", "4,21 GHz", "3,50 GHz", "4,44 GHz"), ("Núcleo 2", "4,18 GHz", "3,50 GHz", "4,44 GHz") }),
            ("Consumo de energia", new[] { ("Pacote", "28,4 W", "11,2 W", "71,9 W") }));
        cpu.Summary = "44 °C   •   18% uso";
        var mb = Hw("Placa-mãe B550M", "\uE964",
            ("Ventoinhas", new[] { ("CPU", "1850 RPM", "1210 RPM", "2490 RPM"), ("Gabinete #1", "960 RPM", "900 RPM", "1180 RPM") }),
            ("Tensões", new[] { ("Vcore", "1,212 V", "0,950 V", "1,356 V"), ("+12V", "12,096 V", "12,000 V", "12,144 V") }));
        var gpu = Hw("NVIDIA GeForce RTX 3060", "\uE7F4",
            ("Temperaturas", new[] { ("Núcleo da GPU", "39 °C", "35 °C", "66 °C") }), ("Uso", new[] { ("Núcleo da GPU", "6%", "0%", "97%") }));
        gpu.Summary = "39 °C   •   6% uso";
        var ram = Hw("Memória 16 GB DDR4", "\uEEA0", ("Uso", new[] { ("Memória", "47%", "35%", "71%") }));
        var ssd = Hw("SSD NVMe 1 TB", "\uEDA2", ("Temperaturas", new[] { ("Temperatura", "36 °C", "31 °C", "48 °C") }), ("Nível", new[] { ("Vida útil restante", "96%", "96%", "96%") }));
        foreach (var h in new[] { cpu, mb, gpu, ram, ssd }) Hardware.Add(h);
        CpuName = "AMD Ryzen 5 5600"; SsdLife = 96;
        _timer.Tick += (_, _) => TickDemo(); _timer.Start(); TickDemo();
    }

    void TickDemo()
    {
        _dT = Math.Clamp(_dT + (_rnd.NextDouble() - 0.5) * 1.6, 41, 49);
        _dF = Math.Clamp(_dF + (_rnd.NextDouble() - 0.5) * 60, 1780, 1960);
        _dL = Math.Clamp(_dL + (_rnd.NextDouble() - 0.5) * 8, 6, 34);
        Ready = true; DriverMissing = false;
        CpuTempValue = (float)_dT; FanValue = (float)_dF;
        CpuTempText = $"{_dT:0} °C"; CpuLoad = _dL; CpuBrush = B("Fg");
        CpuLine = $"Uso {_dL:0}%   •   4,21 GHz   •   {12 + _dL * 0.6:0.0} W";
        _hist.Add((float)_dT); if (_hist.Count > 60) _hist.RemoveAt(0);
        var pts = new PointCollection();
        for (int i = 0; i < _hist.Count; i++) pts.Add(new Point(i * 200.0 / 59, 40 - Math.Clamp((_hist[i] - 20) / 80.0, 0, 1) * 40));
        pts.Freeze(); CpuHistory = pts;
        FanText = $"{_dF:0} RPM"; FanLine = "Girando normalmente"; FanBrush = B("Fg");
        RamPct = 47; RamText = "47%"; RamLine = "7,5 GB usados de 16,0 GB";
        GpuLine = "Vídeo: 39 °C, 6% uso";
        DiskPct = 38; DiskFreeText = "573,2 GB livres"; DiskLine = "de 931,5 GB no C:   •   SSD com 96% de vida   •   36 °C";
        Issues.Clear();
        HealthBrush = B("Good"); HealthGlyph = "\uE73E"; HealthTitle = "Tudo certo com seu PC"; HealthSubtitle = "Temperaturas, cooler, memória e disco estão normais.";
        SideStatus = $"CPU {CpuTempText}   •   Cooler {FanText}";
    }

    public void Stop() { _timer.Stop(); try { _pc?.Close(); } catch { } }

    public void ResetMinMax()
    {
        if (_pc == null) return;
        foreach (var h in All(_pc.Hardware)) foreach (var s in h.Sensors) { s.ResetMin(); s.ResetMax(); }
    }

    static IEnumerable<IHardware> All(IEnumerable<IHardware> hw)
    {
        foreach (var h in hw) { yield return h; foreach (var s in All(h.SubHardware)) yield return s; }
    }

    void Tick()
    {
        if (_busy) return;
        _busy = true;
        Task.Run(() => { foreach (var h in All(_pc.Hardware)) { try { h.Update(); } catch { } } })
            .ContinueWith(_ => Application.Current.Dispatcher.Invoke(() => { try { Apply(); } finally { _busy = false; } }));
    }

    static string Glyph(HardwareType t) => t switch
    {
        HardwareType.Cpu => "", HardwareType.Motherboard => "", HardwareType.Memory => "",
        HardwareType.Storage => "", HardwareType.GpuAmd or HardwareType.GpuNvidia or HardwareType.GpuIntel => "",
        _ => ""
    };

    void Apply()
    {
        float? cpuTemp = null, cpuLoad = null, cpuClock = null, cpuPower = null, fan = null, ramLoad = null, ramUsed = null, ramFree = null,
               gpuTemp = null, gpuLoad = null, ssdTemp = null, ssdLife = null;
        bool fanSeen = false, motherboardChip = false;

        foreach (var top in _pc.Hardware)
        {
            var key = top.Identifier.ToString();
            if (!_hw.TryGetValue(key, out var hv))
            {
                hv = new HardwareVM { Name = top.Name, Glyph = Glyph(top.HardwareType) };
                _hw[key] = hv; Hardware.Add(hv);
            }
            float? hTemp = null, hLoad = null;

            foreach (var h in All(new[] { top }))
            {
                if (h != top && top.HardwareType == HardwareType.Motherboard) motherboardChip = true;
                foreach (var s in h.Sensors.OrderBy(x => x.SensorType).ThenBy(x => x.Index))
                {
                    if (s.Value is not float v || float.IsNaN(v)) continue;
                    if (s.SensorType == SensorType.Factor && v < 0) continue;
                    var id = s.Identifier.ToString();
                    if (!_sensors.TryGetValue(id, out var sv))
                    {
                        if (!hv.ByType.TryGetValue(s.SensorType, out var g))
                        {
                            g = new SensorGroupVM { Title = TypeName(s.SensorType) };
                            hv.ByType[s.SensorType] = g; hv.Groups.Add(g);
                        }
                        sv = new SensorVM { Name = s.Name };
                        _sensors[id] = sv; g.Sensors.Add(sv);
                    }
                    sv.Value = Fmt(s.SensorType, v); sv.Min = Fmt(s.SensorType, s.Min); sv.Max = Fmt(s.SensorType, s.Max);
                    if (s.SensorType == SensorType.Temperature)
                        sv.Color = v >= TempLimit ? B("Bad") : v >= TempLimit - 10 ? B("Warn") : B("Fg");

                    if (s.SensorType == SensorType.Temperature && v > 0 && hTemp == null) hTemp = v;
                    if (s.SensorType == SensorType.Load && hLoad == null) hLoad = v;

                    switch (top.HardwareType)
                    {
                        case HardwareType.Cpu:
                            if (s.SensorType == SensorType.Temperature && v > 0 &&
                                (s.Name.Contains("Tctl") || s.Name.Contains("Package") || s.Name.Contains("Tdie")))
                                cpuTemp = Math.Max(cpuTemp ?? 0, v);
                            if (s.SensorType == SensorType.Load && s.Name == "CPU Total") cpuLoad = v;
                            if (s.SensorType == SensorType.Clock && s.Name.StartsWith("Core") && v > 0) cpuClock = Math.Max(cpuClock ?? 0, v);
                            if (s.SensorType == SensorType.Power && s.Name.Contains("Package") && v > 0) cpuPower = v;
                            break;
                        case HardwareType.Motherboard:
                            if (s.SensorType == SensorType.Fan)
                            {
                                fanSeen = true;
                                if (s.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) || (fan == null && s.Name == "Fan #1")) fan = v;
                            }
                            break;
                        case HardwareType.Memory when !top.Name.Contains("Virtual"):
                            if (s.SensorType == SensorType.Load) ramLoad = v;
                            if (s.SensorType == SensorType.Data && s.Name.Contains("Used")) ramUsed = v;
                            if (s.SensorType == SensorType.Data && s.Name.Contains("Available")) ramFree = v;
                            break;
                        case HardwareType.GpuAmd or HardwareType.GpuNvidia or HardwareType.GpuIntel:
                            if (s.SensorType == SensorType.Temperature && v > 0 && gpuTemp == null) gpuTemp = v;
                            if (s.SensorType == SensorType.Load && s.Name == "GPU Core") gpuLoad = v;
                            break;
                        case HardwareType.Storage:
                            if (s.SensorType == SensorType.Temperature && v > 0 && ssdTemp == null) ssdTemp = v;
                            if (s.SensorType == SensorType.Level && s.Name.Contains("Life") && ssdLife == null) ssdLife = v;
                            break;
                    }
                }
            }
            hv.Summary = string.Join("   •   ", new[] { hTemp is float t ? $"{t:0} °C" : null, hLoad is float l ? $"{l:0}% uso" : null }.Where(x => x != null));
        }

        // ---- Resumo ----
        Ready = true;
        SsdLife = ssdLife;
        DriverMissing = cpuTemp == null && !Driver.Installed();
        CpuName = _pc.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu)?.Name ?? "Processador";
        CpuTempValue = cpuTemp; FanValue = fan;
        CpuTempText = cpuTemp is float ct ? $"{ct:0} °C" : "—";
        CpuLoad = cpuLoad ?? 0;
        CpuLine = $"Uso {cpuLoad ?? 0:0}%" + (cpuClock is float ck ? $"   •   {ck / 1000:0.00} GHz" : "") + (cpuPower is float pw ? $"   •   {pw:0.0} W" : "");
        CpuBrush = cpuTemp >= TempLimit ? B("Bad") : cpuTemp >= TempLimit - 10 ? B("Warn") : B("Fg");

        // um ponto por segundo, também na leitura lenta, para o gráfico continuar sendo "o último minuto"
        if (cpuTemp is float tt) for (int n = (int)_timer.Interval.TotalSeconds; n > 0; n--) { _hist.Add(tt); if (_hist.Count > 60) _hist.RemoveAt(0); }
        var pts = new PointCollection();
        for (int i = 0; i < _hist.Count; i++) pts.Add(new Point(i * 200.0 / 59, 40 - Math.Clamp((_hist[i] - 20) / 80.0, 0, 1) * 40));
        pts.Freeze(); CpuHistory = pts;

        if (fan is float f)
        {
            FanText = $"{f:0} RPM";
            FanLine = f < 1 ? "PARADO! Verifique o cooler" : f < 500 ? "Girando devagar" : "Girando normalmente";
            FanBrush = f < 1 ? B("Bad") : B("Fg");
        }
        else
        {
            FanText = "—"; FanBrush = B("SubFg");
            FanLine = DriverMissing || !motherboardChip ? "Sem leitura: falta o driver de sensores" : fanSeen ? "Ventoinha da CPU não identificada" : "Placa não informa ventoinhas";
        }

        RamPct = ramLoad ?? 0;
        RamText = ramLoad is float rl ? $"{rl:0}%" : "—";
        RamLine = ramUsed is float ru && ramFree is float rf ? $"{ru:0.0} GB usados de {ru + rf:0.0} GB" : "";
        GpuLine = gpuTemp is float gt ? $"Vídeo: {gt:0} °C, {gpuLoad ?? 0:0}% uso" : "";

        try
        {
            var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
            double usedPct = 100.0 * (d.TotalSize - d.TotalFreeSpace) / d.TotalSize;
            DiskPct = usedPct;
            DiskFreeText = $"{Util.Size(d.TotalFreeSpace)} livres";
            DiskLine = $"de {Util.Size(d.TotalSize)} no {d.Name.TrimEnd('\\')}" +
                       (ssdLife is float sl ? $"   •   SSD com {sl:0}% de vida" : "") + (ssdTemp is float st ? $"   •   {st:0} °C" : "");

            // ---- Saúde ----
            var list = new List<Issue>();
            if (cpuTemp is float c)
            {
                if (c >= TempLimit) list.Add(new($"Processador quente: {c:0} °C. Verifique o cooler e a pasta térmica.", 2));
                else if (c >= TempLimit - 10) list.Add(new($"Processador morno: {c:0} °C.", 1));
            }
            if (fan is float ff && ff < 1) list.Add(new("O cooler do processador está PARADO.", 2));
            if (DriverMissing) list.Add(new("Temperatura da CPU e ventoinhas sem leitura: instale o driver de sensores (botão acima).", 1));
            if (usedPct > 90) list.Add(new($"Disco quase cheio ({usedPct:0}% usado). Use a Limpeza ou o Disco.", 2));
            else if (usedPct > 80) list.Add(new($"Disco com {usedPct:0}% usado.", 1));
            if (ssdLife is float life && life < 30) list.Add(new($"SSD com só {life:0}% de vida útil. Faça backup.", life < 10 ? 2 : 1));
            if (ramLoad > 90) list.Add(new($"Memória quase toda em uso ({ramLoad:0}%). Feche programas.", 1));

            list.AddRange(_security);
            Issues.Clear(); foreach (var i in list) Issues.Add(i);
            int level = list.Count == 0 ? 0 : list.Max(x => x.Level);
            HealthBrush = B(level == 0 ? "Good" : level == 1 ? "Warn" : "Bad");
            HealthGlyph = level == 0 ? "" : level == 1 ? "" : "";
            HealthTitle = level == 0 ? "Tudo certo com seu PC" : level == 1 ? "Alguns pontos de atenção" : "Seu PC precisa de atenção";
            HealthSubtitle = level == 0 ? "Temperaturas, cooler, memória e disco estão normais." : $"{list.Count} item(ns) para olhar:";

            if (AlertsEnabled && list.Any(x => x.Level >= 2) && (DateTime.Now - _lastAlert).TotalSeconds > 60)
            {
                _lastAlert = DateTime.Now;
                Alert?.Invoke(list.First(x => x.Level >= 2).Text);
            }
        }
        catch { }

        SideStatus = $"CPU {CpuTempText}   •   Cooler {FanText}";
    }

    static string TypeName(SensorType t) => t switch
    {
        SensorType.Voltage => "Tensões", SensorType.Temperature => "Temperaturas", SensorType.Fan => "Ventoinhas",
        SensorType.Clock => "Frequências", SensorType.Load => "Uso", SensorType.Power => "Consumo de energia",
        SensorType.Data or SensorType.SmallData => "Dados", SensorType.Throughput => "Velocidade",
        SensorType.Control => "Controle das ventoinhas", SensorType.Level => "Nível", SensorType.Factor => "Contadores",
        _ => t.ToString()
    };

    static string Fmt(SensorType t, float? v)
    {
        if (v is not float x) return "";
        return t switch
        {
            SensorType.Voltage => $"{x:0.000} V", SensorType.Temperature => $"{x:0.0} °C", SensorType.Fan => $"{x:0} RPM",
            SensorType.Clock => $"{x:0} MHz", SensorType.Load or SensorType.Control or SensorType.Level => $"{x:0.0} %",
            SensorType.Power => $"{x:0.0} W", SensorType.Data => $"{x:0.0} GB", SensorType.SmallData => $"{x:0} MB",
            SensorType.Throughput => Util.Size((long)x) + "/s", _ => $"{x:0.##}"
        };
    }
}
