using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using static MuniTools.Ui;

namespace MuniTools.Pages;

// ===================== Arquivos: grandes, organizar, destruir =====================
public class FilesPage : UserControl
{
    readonly StackPanel[] _tabs = { new(), new(), new() };

    public FilesPage()
    {
        Content = Page("Arquivos", "Encontre o que está ocupando espaço sem você saber, arrume a pasta Downloads e apague arquivos sigilosos de vez.", out var root);
        root.Children.Add(Tabs(new[] { "Grandes e antigos", "Organizar Downloads", "Apagar com segurança" }, i =>
        { Motion.Enter(_tabs[i], 6, 150);
            for (int k = 0; k < _tabs.Length; k++) _tabs[k].Visibility = k == i ? Visibility.Visible : Visibility.Collapsed;
            if (i == 1) _ = LoadOrganize();
        }));
        foreach (var t in _tabs) root.Children.Add(t);
        _tabs[1].Visibility = _tabs[2].Visibility = Visibility.Collapsed;
        BuildLarge(); BuildOrganize(); BuildShred();
        if (App.Demo) Loaded += (_, _) => { if (_large.Count == 0) ScanLarge(_largeGo, null); };
    }

    /// Linha com caixa de marcação ligada a FileEntry.Selected e à barra da lista.
    static Border FileRow(FileEntry fe, string detail, SelectionBar bar)
    {
        var cb = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        cb.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(FileEntry.Selected)) { Source = fe, Mode = BindingMode.TwoWay });
        cb.Click += (_, _) => bar.Clicked(fe);
        var size = T(Util.Size(fe.Size), "H2", wrap: false); size.Width = 90;
        var left = new DockPanel(); DockPanel.SetDock(cb, Dock.Left); left.Children.Add(cb); DockPanel.SetDock(size, Dock.Left); left.Children.Add(size);
        left.Children.Add(V(T(fe.Name, wrap: false), T(detail, "Sub", wrap: false)));
        return Row(left, Btn("Abrir pasta", (_, _) => Util.OpenInExplorer(fe.Path), false));
    }

    static void Setup(SelectionBar bar, Func<List<FileEntry>> list, Action changed) =>
        bar.Setup(() => list(), f => ((FileEntry)f).Selected, (f, v) => ((FileEntry)f).Selected = v, size: f => ((FileEntry)f).Size, changed: changed);

    /// Resultado de mandar arquivos para a Lixeira: só comemora se todos foram.
    static void Report(int ok, int total)
    {
        if (ok == total) Dialog.Show("Pronto", $"{ok} arquivo(s) foram para a Lixeira. Esvazie a Lixeira para liberar o espaço.", DlgKind.Success);
        else Dialog.Show("Alguns arquivos ficaram", $"{ok} de {total} foram para a Lixeira. Os outros continuam no lugar: podem estar abertos em algum programa. Feche-o e tente de novo.", DlgKind.Warning);
    }

    static FileEntry DemoFile(string path, double mb, int days, bool sel = false) =>
        new() { Path = @"C:\Users\Usuario\" + path, Size = (long)(mb * 1048576), Modified = DateTime.Today.AddDays(-days), Selected = sel };

    static List<FileEntry> DemoLarge() => new()
    {
        DemoFile(@"Videos\aniversario-4k.mp4", 8420, 512), DemoFile(@"Downloads\sistema-antigo.iso", 5630, 803), DemoFile(@"Documents\Backup\backup-notebook.zip", 3275, 690),
        DemoFile(@"Videos\gravacao-de-tela.mkv", 1890, 64), DemoFile(@"Downloads\curso-completo.zip", 1240, 377), DemoFile(@"Desktop\projeto-video.mov", 760, 21),
    };

    static List<FileEntry> DemoInstallers() => new()
    { DemoFile(@"Downloads\editor-de-fotos-setup.exe", 412, 95, true), DemoFile(@"Downloads\player-de-musica.msi", 118, 210, true), DemoFile(@"Downloads\leitor-de-pdf.exe", 64, 48, true) };

    static Dictionary<string, List<string>> DemoPlan() => new[] { ("Imagens", 24), ("Documentos", 17), ("Instaladores", 9), ("Compactados", 6), ("Vídeos", 3) }
        .ToDictionary(x => x.Item1, x => Enumerable.Repeat("", x.Item2).ToList());

    // ---------- Grandes e antigos ----------
    string _root = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    readonly ComboBox _min = new() { Width = 110 };
    readonly CheckBox _old = new() { Content = "Só os que não mudam há mais de 1 ano", Margin = new Thickness(16, 0, 0, 0) };
    readonly CheckBox _appData = new() { Content = "Pular AppData (dados de programas)", IsChecked = true, Margin = new Thickness(16, 0, 0, 0) };
    readonly StackPanel _largeList = new();
    readonly TextBlock _largeSum = T("", "H2");
    readonly SelectionBar _largeBar = new() { Margin = new Thickness(-10, 6, 0, 0) }, _instBar = new() { Margin = new Thickness(-10, 8, 0, 0) };
    Button _largeDel;
    List<FileEntry> _large = new();
    Border _largeCard;
    Button _largeGo;
    CancellationTokenSource _largeCts;

    void BuildLarge()
    {
        foreach (var (t, v) in new[] { ("100 MB", 100L << 20), ("500 MB", 500L << 20), ("1 GB", 1L << 30), ("5 GB", 5L << 30) }) _min.Items.Add(new ComboBoxItem { Content = t, Tag = v });
        _min.SelectedIndex = 1;
        var folderText = T(Demo.MaskIf(_root), "Sub", wrap: false);
        var pick = Btn("Trocar pasta", (_, _) => { var f = PickFolder("Onde procurar arquivos grandes?"); if (f != null) { _root = f; folderText.Text = f; } });
        pick.Margin = new Thickness(12, 0, 0, 0); pick.Padding = new Thickness(12, 5, 12, 5); folderText.VerticalAlignment = VerticalAlignment.Center;
        var scan = Btn("Procurar", ScanLarge, true, "");
        var sec = Section("", "Arquivos grandes e esquecidos", "Vídeos, ISOs, backups antigos e instaladores que ficaram para trás.", out var body, "Accent", scan);
        _largeGo = scan;
        var lbl = T("Procurar em: ", "Sub"); lbl.VerticalAlignment = VerticalAlignment.Center;
        body.Children.Add(H(lbl, folderText, pick));
        ((FrameworkElement)body.Children[^1]).Margin = new Thickness(0, 10, 0, 0);
        var opts = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        opts.Children.Add(T("Maiores que ", "Sub", m: new Thickness(0, 7, 8, 0))); opts.Children.Add(_min); opts.Children.Add(_old); opts.Children.Add(_appData);
        _old.VerticalAlignment = _appData.VerticalAlignment = VerticalAlignment.Center;
        body.Children.Add(opts);
        _tabs[0].Children.Add(sec);

        _largeDel = Btn("Mover marcados para a Lixeira", DeleteLarge, true); _largeDel.IsEnabled = false;
        var bar = new DockPanel(); DockPanel.SetDock(_largeDel, Dock.Right); bar.Children.Add(_largeDel); bar.Children.Add(V(_largeSum, _largeBar));
        Setup(_largeBar, () => _large, UpdateLarge);
        _largeCard = new Border { Style = S("Card"), Child = V(bar, _largeList), Visibility = Visibility.Collapsed };
        _tabs[0].Children.Add(_largeCard);
    }

    async void ScanLarge(object s, RoutedEventArgs e)
    {
        if (_largeCts != null) { _largeCts.Cancel(); return; }
        _largeCts = new CancellationTokenSource();
        var b = (Button)s; b.Content = "Parar"; _largeCard.Visibility = Visibility.Visible; _largeSum.Text = "";
        _large = new(); _largeBar.Refresh(); UpdateLarge(); _largeSum.Text = "";
        _largeList.Children.Clear(); _largeList.Children.Add(Loader("Procurando arquivos grandes..."));
        long min = (long)((ComboBoxItem)_min.SelectedItem).Tag; bool old = _old.IsChecked == true, skip = _appData.IsChecked == true; var root = _root; var ct = _largeCts.Token;
        Exception error = null;
        try { _large = App.Demo ? DemoLarge() : await Task.Run(() => Files.Large(root, min, old, skip, ct)); } catch (OperationCanceledException) { _large = new(); }
        catch (Exception ex) { _large = new(); error = ex; }
        _largeCts = null; b.Content = "Procurar";
        _largeList.Children.Clear();
        foreach (var f in _large) _largeList.Children.Add(FileRow(f, $"{Path.GetDirectoryName(f.Path)}   •   modificado em {f.Modified:dd/MM/yyyy}", _largeBar));
        _largeBar.Refresh(); UpdateLarge();
        if (error != null) { _largeSum.Text = error is DirectoryNotFoundException ? "A pasta não existe mais ou o disco foi retirado. Escolha outra." : "Não foi possível terminar a busca. Tente de novo."; _largeSum.ToolTip = error.Message; }
        else _largeSum.ToolTip = null;
    }

    void UpdateLarge()
    {
        _largeSum.Text = _large.Count == 0 ? "Nada encontrado com esses filtros." : $"{_large.Count} arquivo(s), {Util.Size(_large.Sum(f => f.Size))} no total. Marque o que quer apagar.";
        _largeDel.IsEnabled = _large.Any(f => f.Selected);
    }

    async void DeleteLarge(object s, RoutedEventArgs e)
    {
        var sel = _large.Where(f => f.Selected).ToList();
        if (!Dialog.Ask("Mover para a Lixeira", $"Mover {sel.Count} arquivo(s) ({Util.Size(sel.Sum(f => f.Size))}) para a Lixeira? Você ainda pode recuperá-los de lá.", "Mover", "Cancelar", DlgKind.Question,
            sel.Take(8).Select(f => f.Path).ToList())) return;
        _largeDel.IsEnabled = false;
        int n = App.Demo ? sel.Count : await Task.Run(() => Files.ToRecycleBin(sel.Select(f => f.Path)));
        Report(n, sel.Count);
        if (_largeCts == null) ScanLarge(_largeGo, null);
    }

    // ---------- Organizar Downloads ----------
    readonly StackPanel _orgPreview = new(), _installers = new();
    Button _undo;

    void BuildOrganize()
    {
        var go = Btn("Organizar agora", Organize, true, "");
        var sec = Section("", "Separar Downloads em pastas", "Move cada arquivo para uma subpasta pelo tipo: Imagens, Vídeos, Documentos, Instaladores... Nada é apagado, e dá para desfazer.",
            out var body, "Accent", go);
        body.Children.Add(_orgPreview);
        _undo = Btn("Desfazer última organização", async (_, _) =>
        {
            int n = App.Demo ? 0 : await Task.Run(Files.Undo);
            Dialog.Show("Desfeito", $"{n} arquivo(s) voltaram para onde estavam.", DlgKind.Success);
            await LoadOrganize();
        });
        _undo.Margin = new Thickness(0, 10, 0, 0); _undo.HorizontalAlignment = HorizontalAlignment.Left;
        body.Children.Add(_undo);
        _tabs[1].Children.Add(sec);
        _tabs[1].Children.Add(Section("", "Instaladores antigos", "Arquivos .exe e .msi baixados há mais de 30 dias. O programa já está instalado; o instalador só ocupa espaço.", out var ib, "Warn"));
        ib.Children.Add(_installers);
    }

    async Task LoadOrganize()
    {
        _orgPreview.Children.Clear(); _orgPreview.Children.Add(Loader("Olhando a pasta Downloads..."));
        var (plan, inst) = App.Demo ? (DemoPlan(), DemoInstallers()) : await Task.Run(() => (Files.Plan(), Files.OldInstallers()));
        _orgPreview.Children.Clear();
        _undo.Visibility = !App.Demo && Files.CanUndo ? Visibility.Visible : Visibility.Collapsed;
        if (plan.Count == 0) _orgPreview.Children.Add(T("A pasta Downloads já está organizada (não há arquivos soltos).", "Sub", m: new Thickness(0, 8, 0, 0)));
        else
        {
            var wp = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var (cat, files) in plan.OrderByDescending(p => p.Value.Count))
                wp.Children.Add(new Border { Background = B("Bg"), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 8),
                    Child = V(T(cat, "Sub"), T($"{files.Count} arquivo(s)", "H2")) });
            _orgPreview.Children.Add(wp);
        }

        _installers.Children.Clear();
        if (inst.Count == 0) { _installers.Children.Add(T("Nenhum instalador antigo.", "Sub", m: new Thickness(0, 8, 0, 0))); return; }
        Button del = null;
        void Update() => del.IsEnabled = inst.Any(i => i.Selected);
        del = Btn("Mover marcados para a Lixeira", async (_, _) =>
        {
            var sel = inst.Where(i => i.Selected).ToList();
            if (!Dialog.Ask("Apagar instaladores", $"Mover {sel.Count} arquivo(s) ({Util.Size(sel.Sum(i => i.Size))}) para a Lixeira? Você ainda pode recuperá-los de lá.", "Mover", "Cancelar", DlgKind.Question,
                sel.Take(15).Select(i => i.Name))) return;
            del.IsEnabled = false;
            Report(App.Demo ? sel.Count : await Task.Run(() => Files.ToRecycleBin(sel.Select(i => i.Path))), sel.Count);
            await LoadOrganize();
        }, true);
        Setup(_instBar, () => inst, Update); Update();
        var top = new DockPanel(); DockPanel.SetDock(del, Dock.Right); top.Children.Add(del); top.Children.Add(_instBar);
        _installers.Children.Add(top);
        foreach (var f in inst) _installers.Children.Add(FileRow(f, $"baixado em {f.Modified:dd/MM/yyyy}", _instBar));
    }

    async void Organize(object s, RoutedEventArgs e)
    {
        var (moved, failed) = App.Demo ? (0, 0) : await Task.Run(Files.Organize);
        Dialog.Show("Downloads organizados", $"{moved} arquivo(s) foram para subpastas." + (failed > 0 ? $"\n{failed} não puderam ser movidos (provavelmente estão abertos)." : ""), DlgKind.Success);
        await LoadOrganize();
    }

    // ---------- Apagar com segurança ----------
    readonly List<string> _shred = new();
    readonly StackPanel _shredList = new();
    Button _shredBtn;

    void BuildShred()
    {
        _shredBtn = Btn("Apagar para sempre", Shred, true, ""); _shredBtn.IsEnabled = false;
        var sec = Section("", "Destruidor de arquivos", "Escreve dados aleatórios por cima do arquivo antes de apagar, para que programas de recuperação não consigam trazê-lo de volta. Não passa pela Lixeira.",
            out var body, "Bad", Btn("Escolher arquivos...", Pick, false, ""), _shredBtn);
        var warn = new DockPanel(); warn.Children.Add(Icon("", 14, "Warn")); // DockPanel: o texto quebra linha em vez de ser cortado
        warn.Children.Add(T("Em SSDs, o próprio disco pode guardar cópias internas. A garantia é total em HDs e pendrives; em SSD, é a melhor proteção possível sem criptografia.", "Sub", m: new Thickness(10, 0, 0, 0)));
        body.Children.Add(Row(warn));
        body.Children.Add(_shredList);
        _tabs[2].Children.Add(sec);
    }

    void Pick(object s, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = L.T("Arquivos para destruir") };
        if (d.ShowDialog() != true) return;
        foreach (var f in d.FileNames) if (!_shred.Contains(f)) _shred.Add(f);
        RefreshShred();
    }

    void RefreshShred()
    {
        _shredList.Children.Clear();
        foreach (var f in _shred.ToList())
        {
            var path = f;
            long len = 0; try { len = new FileInfo(path).Length; } catch { }
            _shredList.Children.Add(Row(V(T(Path.GetFileName(path), wrap: false), T($"{Util.Size(len)}   •   {Path.GetDirectoryName(path)}", "Sub", wrap: false)),
                Btn("Tirar da lista", (_, _) => { _shred.Remove(path); RefreshShred(); }, false)));
        }
        _shredBtn.IsEnabled = _shred.Count > 0;
    }

    async void Shred(object s, RoutedEventArgs e)
    {
        if (!Dialog.Ask("Apagar para sempre", $"Destruir {_shred.Count} arquivo(s)? Isso NÃO pode ser desfeito e eles não vão para a Lixeira.", "Destruir", "Cancelar", DlgKind.Danger,
            _shred.Take(8).ToList())) return;
        var list = _shred.ToList();
        int ok = App.Demo ? list.Count : await Task.Run(() => list.Count(Files.Shred));
        _shred.RemoveAll(f => App.Demo || !File.Exists(f));
        RefreshShred();
        Dialog.Show(ok == list.Count ? "Destruídos" : "Alguns falharam", ok == list.Count ? $"{ok} arquivo(s) apagados de forma definitiva." : $"{ok} de {list.Count} destruídos. Os outros estão abertos em algum programa.",
            ok == list.Count ? DlgKind.Success : DlgKind.Warning);
    }
}

// ===================== Apps do Windows =====================
public class AppxPage : UserControl
{
    readonly StackPanel _list = new();
    readonly CheckBox _onlyBloat = new() { Content = "Mostrar só os recomendados para remover", IsChecked = true };
    readonly SelectionBar _bar = new();
    readonly TextBlock _hidden = T("", "Sub", fg: "Warn", m: new Thickness(10, 2, 0, 0));
    readonly HashSet<AppxItem> _sel = new();
    readonly Dictionary<AppxItem, CheckBox> _boxes = new();
    readonly Button _removeSel;
    List<AppxItem> _all, _show = new();
    bool _loaded, _running;

    public AppxPage()
    {
        Content = Page("Apps do Windows", "Aplicativos que já vêm com o Windows ou da Microsoft Store. Muitos ninguém usa e só ocupam espaço ou rodam em segundo plano.", out var root);
        _onlyBloat.Checked += (_, _) => Render(); _onlyBloat.Unchecked += (_, _) => Render();
        _removeSel = Btn("Remover marcados", RemoveMarked, true); _removeSel.IsEnabled = false;
        root.Children.Add(Section("", "Aplicativos instalados", "Remover é seguro: qualquer um pode ser instalado de novo pela Microsoft Store. Os essenciais (Store, winget, Edge) ficam protegidos.",
            out var body, "Accent", _removeSel));
        body.Children.Add(new Border { Margin = new Thickness(0, 10, 0, 0), Child = _onlyBloat });
        _hidden.Visibility = Visibility.Collapsed;
        body.Children.Add(V(_bar, _hidden)); ((FrameworkElement)body.Children[^1]).Margin = new Thickness(-10, 8, 0, 0);
        _bar.Setup(() => _show, a => _sel.Contains(a), (a, v) => Mark((AppxItem)a, v), a => ((AppxItem)a).Bloat, a => CanRemove((AppxItem)a), changed: Marks);
        root.Children.Add(_list);
        Loaded += async (_, _) =>
        {
            if (_loaded) return; _loaded = true;
            _list.Children.Add(Loader("Listando aplicativos do Windows..."));
            _all = App.Demo ? DemoApps() : await Task.Run(Appx.Load);
            Render();
        };
    }

    static bool CanRemove(AppxItem a) => !a.Essential && !a.Removed;
    void Mark(AppxItem a, bool on)
    {
        if (on && CanRemove(a)) _sel.Add(a); else _sel.Remove(a);
        if (_boxes.TryGetValue(a, out var b)) { b.IsChecked = _sel.Contains(a); b.IsEnabled = CanRemove(a); }
    }

    void Marks()
    {
        int hidden = _sel.Count(a => !_show.Contains(a));
        _removeSel.IsEnabled = _sel.Count > 0 && !_running;
        _hidden.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
        _hidden.Text = L.N(hidden, "Mais {0} marcado, escondido pelo filtro", "Mais {0} marcados, escondidos pelo filtro");
    }

    static List<AppxItem> DemoApps()
    {
        AppxItem A(string friendly, string name, bool bloat = false, bool essential = false) => new() { Friendly = friendly, Name = name, Full = name, Family = name, Bloat = bloat, Essential = essential };
        return new()
        {
            A("Clima", "Microsoft.BingWeather", true), A("Clipchamp (editor de vídeo)", "Clipchamp.Clipchamp", true), A("Dicas", "Microsoft.Getstarted", true), A("Hub de Comentários", "Microsoft.WindowsFeedbackHub", true),
            A("Mapas", "Microsoft.WindowsMaps", true), A("Notícias", "Microsoft.BingNews", true), A("Paciência (Solitaire)", "Microsoft.MicrosoftSolitaireCollection", true),
            A("Bloco de Notas", "Microsoft.WindowsNotepad", essential: true), A("Calculadora", "Microsoft.WindowsCalculator"), A("Fotos", "Microsoft.Windows.Photos"), A("Microsoft Store", "Microsoft.WindowsStore", essential: true),
        };
    }

    static bool RemoveOne(AppxItem a)
    {
        if (a.Essential) return false;
        if (App.Demo) { Thread.Sleep(300); return true; }
        try { return Appx.Remove(a); } catch { return false; }
    }

    void Render()
    {
        if (_all == null) return;
        _list.Children.Clear(); _boxes.Clear();
        var show = _show = _all.Where(a => _onlyBloat.IsChecked != true || a.Bloat).ToList();
        _bar.Refresh(); Marks();
        if (show.Count == 0) { _list.Children.Add(new Border { Style = S("Card"), Child = T("Nenhum app desnecessário encontrado. O Windows já está enxuto.", fg: "Good") }); return; }
        foreach (var a in show)
        {
            var app = a;
            var name = H(T(app.Friendly, wrap: false), app.Bloat ? Badge("Pode remover", "Warn") : null, app.Essential ? Badge("Essencial") : null);
            var status = new ContentControl();
            void SetStatus()
            {
                if (app.Removed) status.Content = H(T("Removido  ", "Sub"), Btn("Reinstalar", (_, _) => Appx.OpenStore(app)));
                else
                {
                    var b = Btn("Remover", async (s, _) =>
                    {
                        ((Button)s).IsEnabled = false; ((Button)s).Content = "Removendo...";
                        app.Removed = await Task.Run(() => RemoveOne(app));
                        if (!app.Removed) Dialog.Show("Não foi possível", $"O Windows não deixou remover \"{app.Friendly}\".", DlgKind.Warning);
                        SetStatus(); Mark(app, _sel.Contains(app)); _bar.Refresh(); Marks();
                    });
                    if (app.Essential) { b.IsEnabled = false; b.ToolTip = "Necessário para o Windows ou para instalar outros programas."; }
                    status.Content = b;
                }
            }
            SetStatus();
            var box = new CheckBox { IsChecked = _sel.Contains(app), IsEnabled = CanRemove(app), Margin = new Thickness(0, 0, 14, 0) };
            box.Click += (_, _) => { Mark(app, box.IsChecked == true); _bar.Clicked(app); };
            _boxes[app] = box;
            var left = new DockPanel(); DockPanel.SetDock(box, Dock.Left); left.Children.Add(box); left.Children.Add(V(name, T(app.Name, "Sub", wrap: false)));
            var row = Row(left, status);
            row.Background = B("CardBg"); row.Margin = new Thickness(0, 0, 12, 6);
            _list.Children.Add(row);
        }
    }

    async void RemoveMarked(object s, RoutedEventArgs e)
    {
        if (_all == null || _running) return;
        var sel = _all.Where(a => _sel.Contains(a) && CanRemove(a)).ToList();
        if (sel.Count == 0) return;
        if (!Dialog.Ask("Remover apps", $"Remover {sel.Count} aplicativo(s)? Dá para reinstalar qualquer um pela Microsoft Store.", "Remover", "Cancelar", DlgKind.Question,
            sel.Select(a => _show.Contains(a) ? L.T(a.Friendly) : $"{L.T(a.Friendly)}  (escondido pelo filtro)").ToList())) return;
        using var work = Work.Begin();
        _running = true; IsHitTestVisible = false; Marks();
        try
        {
            await Dialog.Progress("Removendo apps", "Isso leva alguns segundos por aplicativo...",
                () => Task.Run(() => sel.Where(a => !RemoveOne(a)).ToList()),
                failed =>
                {
                    foreach (var a in sel.Except(failed)) { a.Removed = true; _sel.Remove(a); }
                    Render();
                    int ok = sel.Count - failed.Count;
                    var msg = L.T($"{ok} de {sel.Count} aplicativo(s) removidos.");
                    if (failed.Count > 0) msg += "\n" + L.T("O Windows não deixou remover:") + "\n" + string.Join("\n", failed.Select(a => "•  " + L.T(a.Friendly)));
                    return (failed.Count == 0 ? "Pronto" : "Alguns apps ficaram", msg, failed.Count == 0 ? DlgKind.Success : DlgKind.Warning);
                });
        }
        finally { _running = false; IsHitTestVisible = true; Marks(); }
    }
}
