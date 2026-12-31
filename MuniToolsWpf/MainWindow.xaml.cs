using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace MuniTools;

public partial class MainWindow : Window
{
    readonly Dictionary<string, UserControl> _pages = new();
    readonly System.Windows.Forms.NotifyIcon _tray;
    public static MainWindow Instance { get; private set; }
    bool _exit, _hintShown, _asking, _sure;
    /// Atalhos da bandeja, com o ícone e o nome que a tela tem no menu lateral.
    internal TrayMenu BuildTrayMenu()
    {
        var links = new[] { "boost", "clean", "updates", "scan", "about" }.Select(k => Nav.Children.OfType<RadioButton>().First(r => r.Uid == k)).Select(r => (r.Uid, (string)r.Tag, L.T((string)r.Content))).ToArray();
        return new TrayMenu(ShowFromTray, links, k => { ShowFromTray(); Navigate(k); }, () => { _exit = true; Close(); }, () => SensorService.I.SideStatus ?? "MuniTools");
    }

    void AskExit()
    {
        try
        {
            ShowFromTray();
            if (!Dialog.Ask("Sair com algo em andamento?", "Uma operação ainda não terminou. Se você sair, ela pode ficar pela metade ou continuar sozinha, e o resultado não aparece.", "Sair mesmo assim", "Ficar", DlgKind.Warning)) return;
            _sure = _exit = true; Close();
        }
        finally { _asking = false; }
    }
    void ShowFromTray() { Show(); ShowInTaskbar = true; WindowState = WindowState.Normal; Activate(); }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

    public MainWindow()
    {
        Instance = this;
        InitializeComponent();
        DataContext = SensorService.I;
        SourceInitialized += (_, _) =>
        {
            void Bar() { int dark = Theme.Light ? 0 : 1; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, 4); } // barra de título no tema
            Bar(); Theme.Changed += Bar;
        };

        _tray = new System.Windows.Forms.NotifyIcon { Icon = AppIcon(), Visible = true, Text = "MuniTools" };
        _tray.MouseClick += (_, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) ShowFromTray(); };
        _tray.ContextMenuStrip = BuildTrayMenu();
        Closing += (_, e) =>
        {
            if (App.Ending) return; // o Windows está desligando ou o próprio programa vai reiniciar
            // sair no meio cortaria uma cópia ou deixaria o SFC ou um instalador rodando sozinho.
            // O WPF não deixa mostrar a janela enquanto ela fecha: cancela e pergunta em seguida
            if ((_exit || !AppSettings.I.CloseToTray) && !App.SelfTest && !_sure && Work.Busy)
            {
                e.Cancel = true; _exit = false;
                if (!_asking) { _asking = true; Dispatcher.BeginInvoke(AskExit); }
                return;
            }
            if (!_exit && !App.SelfTest && AppSettings.I.CloseToTray)
            {
                e.Cancel = true; Hide();
                if (!_hintShown) { _hintShown = true; _tray.ShowBalloonTip(4000, L.T("MuniTools continua rodando"), L.T("Ele está aqui perto do relógio. Clique com o botão direito para sair."), System.Windows.Forms.ToolTipIcon.Info); }
            }
        };
        SensorService.I.TempLimit = AppSettings.I.TempLimit;
        SensorService.I.AlertsEnabled = AppSettings.I.Alerts;
        if (!App.SelfTest && !App.Demo) _ = System.Threading.Tasks.Task.Run(() => { Auto.RefreshPaths(); if (Scans.IsAdmin) WuPolicy.RestorePending(); }); // se fechou no meio de uma atualização
        SensorService.I.Alert += msg => _tray.ShowBalloonTip(8000, L.T("MuniTools — atenção"), L.T(msg), System.Windows.Forms.ToolTipIcon.Warning);
        Closed += (_, _) => { _tray.Visible = false; _tray.Dispose(); SensorService.I.Stop(); };

        void Pace() => SensorService.I.Background = !IsVisible || WindowState == WindowState.Minimized;
        IsVisibleChanged += (_, _) => Pace(); StateChanged += (_, _) => Pace();

        SensorService.I.Start();
        if (!App.SelfTest && !App.Demo && AppSettings.I.AutoUpdate && (DateTime.Now - AppSettings.I.LastUpdateCheck).TotalHours >= 20)
            ContentRendered += async (_, _) =>
            {
                await System.Threading.Tasks.Task.Delay(8000);
                try { var u = await Updater.Check(); while (NewsWindow.IsOpen) await System.Threading.Tasks.Task.Delay(1000); if (u != null && IsVisible) await Updater.Offer(u); } catch { }
            };
        if (!App.Demo) _ = System.Threading.Tasks.Task.Delay(4000).ContinueWith(_ => SensorService.I.SetSecurity(Security.Run()));
        SetupNavGroups();
        Navigate("home");
        if (News.Pending()) Activated += QueueNews;
        if (App.SelfTest) Loaded += async (_, _) =>
        {
            var keys = App.Demo ? new[] { "home", "boost", "sensors", "stress", "security", "scan", "updates", "uninstall", "clean", "repair", "privacy", "tweaks", "net", "about", "sysinfo", "search", "home" } : null;
            var only = Environment.GetEnvironmentVariable("MT_TELAS"); // só algumas telas, ex.: MT_TELAS=clean,files
            if (!string.IsNullOrEmpty(only)) keys = only.Split(',');
            foreach (var k in keys ?? new[] { "security", "updates", "sensors", "disk", "clean", "uninstall", "tweaks", "startup", "net", "sysinfo", "dups", "services", "repair", "procs", "stress", "power", "files", "appx", "privacy", "auto", "boost", "scan", "about", "home" })
            {
                try { if (k == "tema") Theme.Set(Theme.Light ? Theme.Dark : Theme.LightMode); else if (k == "search") { Navigate("home"); Find.Text = L.Lang == "en" ? "check SSD health" : L.Lang == "es" ? "salud del disco" : "saúde do SSD"; } else { Find.Text = ""; Navigate(k); } } catch (Exception ex) { System.IO.File.AppendAllText(App.SelfTestLog, $"ERRO {k}: {ex}\n"); }
                await System.Threading.Tasks.Task.Delay(k is "security" or "sysinfo" or "services" or "repair" or "appx" or "net" or "privacy" ? 7000 : 2500);
                System.IO.File.AppendAllText(App.SelfTestLog, $"ok {k}\n");
                Shot(this, k);
            }
            if (!News.HasCurrent) System.IO.File.AppendAllText(App.SelfTestLog, $"ERRO novidades: falta a versão {Updater.CurrentText} em Core/News.cs\n");
            foreach (var (name, part) in new[] { ("help_howto", Pages.AboutPage.HowTo), ("help_news", Pages.AboutPage.WhatsNew), ("help_data", Pages.AboutPage.Data), ("help_report", Pages.AboutPage.Report), ("news", -1) })
            {
                try
                {
                    var h = part < 0 ? new NewsWindow(this) : null;
                    if (h != null) h.Show(); else OpenHelp(part);
                    await System.Threading.Tasks.Task.Delay(800);
                    if (h != null) { Shot(h, name, this); h.Close(); } else Shot(this, name);
                    System.IO.File.AppendAllText(App.SelfTestLog, $"ok {name}\n");
                }
                catch (Exception ex) { System.IO.File.AppendAllText(App.SelfTestLog, $"ERRO {name}: {ex}\n"); }
            }
            if (App.Demo) { L.DumpMissing(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(App.SelfTestLog)!, "missing-" + L.Lang + ".txt")); Close(); return; }
            await System.Threading.Tasks.Task.Run(() => {
            try
            {
                var log = new System.Text.StringBuilder();
                foreach (var c in Security.Run()) log.AppendLine($"SEG [{c.Level}] {c.Title}: {c.Detail}");
                var apps = Apps.Load(); log.AppendLine($"APPS {apps.Count}: " + string.Join(" | ", apps.OrderByDescending(a => a.Size).Take(5).Select(a => $"{a.Name} {a.SizeText}")));
                foreach (var sec in SysInfo.Collect()) log.AppendLine($"PC {sec.Title}: {sec.Summary}");
                var sv = Services.Load(); log.AppendLine($"SERVICOS {sv.Count} ({sv.Count(x => !x.IsMicrosoft)} de terceiros): " + string.Join(" | ", sv.Where(x => !x.IsMicrosoft).Take(8).Select(x => $"{x.Display} [{x.StatusText}]")));
                var tk = ScheduledTasks.Load(); log.AppendLine($"TAREFAS {tk.Count} ({tk.Count(x => !x.IsMicrosoft)} de terceiros): " + string.Join(" | ", tk.Where(x => !x.IsMicrosoft).Take(8).Select(x => x.Name)));
                var dl = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                var dg = Environment.GetEnvironmentVariable("MT_DUPS") == "1" ? Duplicates.Find(new[] { dl }, 1 << 20, default, _ => { }) : new List<DupGroup>();
                log.AppendLine($"DUPLICADOS em Downloads: {dg.Count} grupos, {Util.Size(dg.Sum(g => g.Wasted))} desperdiçados: " + string.Join(" | ", dg.Take(5).Select(g => g.Name + " x" + g.Files.Count)));
                log.AppendLine("WINGET " + (Winget.Available ? "sim" : "não"));
                foreach (var a in Net.Adapters()) log.AppendLine($"REDE {a.Name}: {a.Dns}");
                System.IO.File.AppendAllText(App.SelfTestLog, log.ToString()); log.Clear();
                void T(string n, Func<string> f) { var sw = System.Diagnostics.Stopwatch.StartNew(); try { log.AppendLine(n + " " + f() + $" ({sw.ElapsedMilliseconds} ms)"); } catch (Exception ex) { log.AppendLine(n + " FALHOU " + ex.Message); } System.IO.File.AppendAllText(App.SelfTestLog, log.ToString()); log.Clear(); }
                T("ATUALIZACAO", () => { var u = Updater.Check().GetAwaiter().GetResult(); return u == null ? $"em dia ({Updater.CurrentText})" : $"nova {u.Version} {u.DownloadUrl} {u.Size}"; });
                T("PLANOS", () => string.Join(" | ", Power.Plans().Select(p => p.Name + (p.Active ? "*" : ""))));
                T("BATERIA", () => Power.Battery() == null ? "não tem" : "tem");
                T("DISPOSITIVOS", () => Devices.Problems().Count + " com problema");
                T("PONTOS", () => Backup.Points().Count + " pontos, proteção " + (Backup.ProtectionOn() ? "ligada" : "desligada"));
                T("CONEXOES", () => string.Join(" | ", Conns.Load().Take(5).Select(c => $"{c.Name}:{c.Established}")));
                T("BLOQUEADOS", () => Conns.Blocked().Count.ToString());
                T("APPX", () => { var x = Appx.Load(); return $"{x.Count} apps, {x.Count(a => a.Bloat)} recomendados: " + string.Join(", ", x.Where(a => a.Bloat).Select(a => a.Friendly)); });
                T("PRIVACIDADE", () => string.Join(" | ", Privacy.Caps.Select(c => $"{c.name} {(Privacy.Get(c.key) ? "on" : "off")} {Privacy.Apps(c.key).Count} apps")));
                T("HOSTS", () => Privacy.HostsBlockOn ? "bloqueio ativo" : "sem bloqueio");
                T("DOWNLOADS", () => string.Join(" | ", Files.Plan().Select(p => $"{p.Key}:{p.Value.Count}")) + $"; instaladores antigos {Files.OldInstallers().Count}");
                T("PROCESSOS", () => { Procs.Sample(); System.Threading.Thread.Sleep(1000); var p = Procs.Sample(); return $"{p.Count} programas, topo CPU {p.OrderByDescending(x => x.Cpu).First().Friendly}"; });
                T("SENHA", () => "password vazou " + Privacy.PwnedCount("password").Result + " vezes");
                T("TAREFAS", () => $"limpeza {Auto.Exists(Auto.CleanTask)}, inicio {Auto.Exists(Auto.StartTask)}");
                T("GRANDES", () => { var l = Files.Large(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), 500L << 20, false, true, default); return $"{l.Count}: " + string.Join(", ", l.Take(3).Select(f => f.Name + " " + Util.Size(f.Size))); });
                System.IO.File.AppendAllText(App.SelfTestLog, log.ToString());
            }
            catch (Exception ex) { System.IO.File.AppendAllText(App.SelfTestLog, "ERRO dados: " + ex + "\n"); }
            });
            L.DumpMissing(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(App.SelfTestLog)!, "missing-" + L.Lang + ".txt"));
            Close();
        };
    }

    /// Para o modo de teste: salva a imagem da janela (com a de trás, se houver) ao lado do programa.
    static void Shot(Window w, string name, Window behind = null)
    {
        try
        {
            var size = new Rect(0, 0, w.ActualWidth, w.ActualHeight);
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            var dv = new System.Windows.Media.DrawingVisual(); using (var dc = dv.RenderOpen()) dc.DrawRectangle((behind ?? w).Background, null, size); bmp.Render(dv);
            if (behind != null) bmp.Render((System.Windows.Media.Visual)behind.Content);
            bmp.Render((System.Windows.Media.Visual)w.Content);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var fs = System.IO.File.Create(System.IO.Path.Combine(System.AppContext.BaseDirectory, $"shot_{name}.png")); enc.Save(fs);
        }
        catch { }
    }

    // ================= ajuda e novidades =================
    /// Abre a tela Sobre e ajuda numa das abas.
    public void OpenHelp(int part = Pages.AboutPage.HowTo) => Page<Pages.AboutPage>("about").ShowTab(part);

    void QueueNews(object sender, EventArgs e) => Dispatcher.BeginInvoke(ShowNews, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

    /// Mostra as novidades uma vez, só com a janela aberta e em uso. Se ela estiver na bandeja,
    /// minimizada, atrás de outro programa ou com outro aviso na frente, espera a próxima vez que for ativada.
    void ShowNews()
    {
        if (!IsActive || !IsVisible || WindowState == WindowState.Minimized || !News.Pending()) return;
        if (Application.Current.Windows.OfType<Window>().Any(w => w != this && w.IsVisible)) return;
        Activated -= QueueNews;
        News.MarkSeen();
        NewsWindow.Open();
    }

    static System.Drawing.Icon AppIcon()
    {
        try
        {
            var s = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico")).Stream;
            return new System.Drawing.Icon(s);
        }
        catch { return System.Drawing.SystemIcons.Application; }
    }

    readonly Dictionary<TextBlock, List<RadioButton>> _groups = new();
    readonly Dictionary<TextBlock, Action<bool>> _apply = new();

    /// Ao navegar (pelos atalhos ou pelo código), abre a seção do menu onde a página está.
    void RevealInNav(string key)
    {
        foreach (var (hdr, items) in _groups)
        {
            var target = items.FirstOrDefault(r => r.Uid == key);
            if (target == null) continue;
            if (AppSettings.I.CollapsedNav.Remove(hdr.Text) && !App.Demo) AppSettings.I.Save();
            if (_apply.TryGetValue(hdr, out var ap)) ap(false);
            target.BringIntoView();
        }
    }

    /// Títulos de seção do menu viram botões de recolher/expandir (o estado fica salvo).
    void SetupNavGroups()
    {
        TextBlock cur = null;
        foreach (UIElement el in Nav.Children)
        {
            if (el is TextBlock tb) { cur = tb; _groups[tb] = new(); }
            else if (el is RadioButton rb && cur != null) _groups[cur].Add(rb);
        }
        foreach (var (hdr, items) in _groups)
        {
            var name = hdr.Text;
            // troca o título simples por uma linha clicável: nome à esquerda, seta à direita
            var label = new TextBlock { Text = name, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = (System.Windows.Media.Brush)FindResource("SubFg"), VerticalAlignment = VerticalAlignment.Center };
            var chev = new TextBlock { FontFamily = (System.Windows.Media.FontFamily)FindResource("Icons"), FontSize = 11, Foreground = (System.Windows.Media.Brush)FindResource("SubFg"), VerticalAlignment = VerticalAlignment.Center };
            var dock = new DockPanel(); DockPanel.SetDock(chev, Dock.Right); dock.Children.Add(chev); dock.Children.Add(label);
            var row = new Border { Child = dock, Padding = new Thickness(14, 9, 14, 9), Margin = new Thickness(10, 10, 10, 2), CornerRadius = new CornerRadius(6),
                                   Background = System.Windows.Media.Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "Recolher ou expandir" };
            row.MouseEnter += (_, _) => { row.Background = (System.Windows.Media.Brush)FindResource("CardBg"); label.Foreground = chev.Foreground = (System.Windows.Media.Brush)FindResource("Fg"); };
            row.MouseLeave += (_, _) => { row.Background = System.Windows.Media.Brushes.Transparent; label.Foreground = chev.Foreground = (System.Windows.Media.Brush)FindResource("SubFg"); };
            int idx = Nav.Children.IndexOf(hdr);
            hdr.Visibility = Visibility.Collapsed;
            Nav.Children.Insert(idx, row);
            void Apply(bool collapsed)
            {
                bool opening = !collapsed && items.Any(r => r.Visibility == Visibility.Collapsed);
                chev.Text = collapsed ? "\uE70D" : "\uE70E";
                foreach (var r in items) r.Visibility = collapsed && r.IsChecked != true ? Visibility.Collapsed : Visibility.Visible;
                if (opening && IsLoaded) foreach (var r in items) Motion.Enter(r, -6, 150);
            }
            _apply[hdr] = Apply;
            Apply(!App.Demo && AppSettings.I.CollapsedNav.Contains(name));
            row.MouseLeftButtonUp += (_, _) =>
            {
                var list = AppSettings.I.CollapsedNav;
                bool now = !list.Contains(name);
                if (now) list.Add(name); else list.Remove(name);
                if (!App.Demo) AppSettings.I.Save();
                Apply(now);
            };
            foreach (var r in items) r.Unchecked += (_, _) => { if (!App.Demo && AppSettings.I.CollapsedNav.Contains(name)) r.Visibility = Visibility.Collapsed; };
        }
    }

    // ================= busca de recursos =================
    List<FeatureSearch.Item> _found = new();
    int _sel;

    void FindChanged(object sender, TextChangedEventArgs e)
    {
        var q = Find.Text;
        FindHint.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        bool on = q.Trim().Length > 0;
        Nav.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        Results.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) { Results.Children.Clear(); _found.Clear(); return; }
        _found = FeatureSearch.Find(q);
        _sel = 0;
        DrawResults();
    }

    void DrawResults()
    {
        Results.Children.Clear();
        var sub = (System.Windows.Media.Brush)FindResource("SubFg");
        if (_found.Count == 0)
        {
            Results.Children.Add(new TextBlock { Text = L.T("Nada encontrado. Tente outras palavras, como \"temperatura\" ou \"limpar\"."), Foreground = sub, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24, 10, 18, 0) });
            return;
        }
        for (int i = 0; i < _found.Count; i++)
        {
            var it = _found[i]; int idx = i;
            var icon = new TextBlock { Text = it.Glyph, FontFamily = (System.Windows.Media.FontFamily)FindResource("Icons"), FontSize = 15, Foreground = (System.Windows.Media.Brush)FindResource("Accent"), Margin = new Thickness(0, 2, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            var title = new TextBlock { Text = it.TitleText, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = (System.Windows.Media.Brush)FindResource("Fg") };
            var hint = new TextBlock { Text = it.HintText, FontSize = 12, Foreground = sub, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            var text = new StackPanel(); text.Children.Add(title); text.Children.Add(hint);
            var dock = new DockPanel(); DockPanel.SetDock(icon, Dock.Left); dock.Children.Add(icon); dock.Children.Add(text);
            var row = new Border { Child = dock, Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(10, 2, 10, 2), CornerRadius = new CornerRadius(6), Cursor = System.Windows.Input.Cursors.Hand,
                                   Background = i == _sel ? (System.Windows.Media.Brush)FindResource("CardBg") : System.Windows.Media.Brushes.Transparent };
            System.Windows.Automation.AutomationProperties.SetName(row, it.TitleText);
            row.MouseEnter += (_, _) => { _sel = idx; Highlight(); };
            row.MouseLeftButtonUp += (_, _) => OpenFound(idx);
            Results.Children.Add(row);
        }
    }

    void Highlight()
    {
        var on = (System.Windows.Media.Brush)FindResource("CardBg");
        for (int i = 0; i < Results.Children.Count; i++)
            if (Results.Children[i] is Border b) b.Background = i == _sel ? on : System.Windows.Media.Brushes.Transparent;
        if (Results.Children.Count > _sel && Results.Children[_sel] is FrameworkElement fe) fe.BringIntoView();
    }

    void OpenFound(int i)
    {
        if (i < 0 || i >= _found.Count) return;
        var it = _found[i];
        Find.Text = "";
        if (it.Key == "help") { OpenHelp(); return; }
        Navigate(it.Key);
        Host.Focus();
        if (it.Anchor != null) ScrollTo(L.T(it.Anchor));
    }

    /// Rola a tela até a seção do recurso. Algumas telas carregam os dados depois de abrir,
    /// então tenta por alguns segundos.
    void ScrollTo(string text)
    {
        var page = Host.Content; int tries = 0;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        t.Tick += (_, _) =>
        {
            if (Host.Content != page || ++tries > 40) { t.Stop(); return; }
            var tb = FindText((DependencyObject)page, text);
            if (tb == null) return;
            t.Stop();
            tb.BringIntoView(new Rect(0, -24, tb.ActualWidth, 320));
        };
        t.Start();
    }

    static TextBlock FindText(DependencyObject d, string text)
    {
        if (d is TextBlock tb && tb.IsVisible && tb.Text == text) return tb;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindText(System.Windows.Media.VisualTreeHelper.GetChild(d, i), text) is { } r) return r;
        return null;
    }

    void FindKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        switch (e.Key)
        {
            case System.Windows.Input.Key.Down when _found.Count > 0: _sel = (_sel + 1) % _found.Count; Highlight(); e.Handled = true; break;
            case System.Windows.Input.Key.Up when _found.Count > 0: _sel = (_sel - 1 + _found.Count) % _found.Count; Highlight(); e.Handled = true; break;
            case System.Windows.Input.Key.Enter: OpenFound(_sel); e.Handled = true; break;
            case System.Windows.Input.Key.Escape: Find.Text = ""; e.Handled = true; break;
        }
    }

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.F && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        { Find.Focus(); Find.SelectAll(); e.Handled = true; return; }
        if (e.Key == System.Windows.Input.Key.F1) { OpenHelp(); e.Handled = true; return; }
        base.OnPreviewKeyDown(e);
    }

    void Go(object sender, RoutedEventArgs e) { if (IsLoaded || Host != null) Navigate(((RadioButton)sender).Uid); }

    public void Navigate(string key)
    {
        if (Host == null) return;
        if (!_pages.TryGetValue(key, out var p))
        {
            p = key switch
            {
                "home" => new Pages.HomePage(), "sensors" => new Pages.SensorsPage(), "disk" => new Pages.DiskPage(),
                "clean" => new Pages.CleanPage(), "tweaks" => new Pages.TweaksPage(), "security" => new Pages.SecurityPage(),
                "updates" => new Pages.UpdatesPage(), "uninstall" => new Pages.UninstallPage(), "net" => new Pages.NetPage(),
                "sysinfo" => new Pages.SysInfoPage(), "dups" => new Pages.DupPage(), "services" => new Pages.ServicesPage(),
                "repair" => new Pages.RepairPage(), "procs" => new Pages.ProcPage(), "stress" => new Pages.StressPage(), "power" => new Pages.PowerPage(),
                "files" => new Pages.FilesPage(), "appx" => new Pages.AppxPage(), "privacy" => new Pages.PrivacyPage(), "auto" => new Pages.AutoPage(), "boost" => new Pages.BoostPage(), "scan" => new Pages.ScanPage(), "about" => new Pages.AboutPage(), _ => new Pages.StartupPage()
            };
            _pages[key] = p;
        }
        bool other = Host.Content != p;
        Host.Content = p;
        if (other) Motion.Enter(Host);
        var rb = Nav.Children.OfType<RadioButton>().FirstOrDefault(r => r.Uid == key);
        if (rb != null && rb.IsChecked != true) rb.IsChecked = true;
        if (_groups.Count > 0) RevealInNav(key);
        rb?.BringIntoView();
    }

    public T Page<T>(string key) where T : UserControl { Navigate(key); return (T)_pages[key]; }
}
