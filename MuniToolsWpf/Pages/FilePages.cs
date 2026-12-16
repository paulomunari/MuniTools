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
        {
            for (int k = 0; k < _tabs.Length; k++) _tabs[k].Visibility = k == i ? Visibility.Visible : Visibility.Collapsed;
            if (i == 1) _ = LoadOrganize();
        }));
        foreach (var t in _tabs) root.Children.Add(t);
        _tabs[1].Visibility = _tabs[2].Visibility = Visibility.Collapsed;
        BuildLarge(); BuildOrganize(); BuildShred();
    }

    // ---------- Grandes e antigos ----------
    string _root = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    readonly ComboBox _min = new() { Width = 110 };
    readonly CheckBox _old = new() { Content = "Só os que não mudam há mais de 1 ano", Margin = new Thickness(16, 0, 0, 0) };
    readonly CheckBox _appData = new() { Content = "Pular AppData (dados de programas)", IsChecked = true, Margin = new Thickness(16, 0, 0, 0) };
    readonly StackPanel _largeList = new();
    readonly TextBlock _largeSum = T("", "H2");
    Button _largeDel;
    List<FileEntry> _large = new();
    Border _largeCard;
    CancellationTokenSource _largeCts;

    void BuildLarge()
    {
        foreach (var (t, v) in new[] { ("100 MB", 100L << 20), ("500 MB", 500L << 20), ("1 GB", 1L << 30), ("5 GB", 5L << 30) }) _min.Items.Add(new ComboBoxItem { Content = t, Tag = v });
        _min.SelectedIndex = 1;
        var folderText = T(_root, "Sub", wrap: false);
        var pick = Btn("Trocar pasta", (_, _) => { var f = PickFolder("Onde procurar arquivos grandes?"); if (f != null) { _root = f; folderText.Text = f; } });
        pick.Margin = new Thickness(12, 0, 0, 0); pick.Padding = new Thickness(12, 5, 12, 5); folderText.VerticalAlignment = VerticalAlignment.Center;
        var scan = Btn("Procurar", ScanLarge, true, "");
        var sec = Section("", "Arquivos grandes e esquecidos", "Vídeos, ISOs, backups antigos e instaladores que ficaram para trás.", out var body, "Accent", scan);
        var lbl = T("Procurar em: ", "Sub"); lbl.VerticalAlignment = VerticalAlignment.Center;
        body.Children.Add(H(lbl, folderText, pick));
        ((FrameworkElement)body.Children[^1]).Margin = new Thickness(0, 10, 0, 0);
        var opts = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        opts.Children.Add(T("Maiores que ", "Sub", m: new Thickness(0, 7, 8, 0))); opts.Children.Add(_min); opts.Children.Add(_old); opts.Children.Add(_appData);
        _old.VerticalAlignment = _appData.VerticalAlignment = VerticalAlignment.Center;
        body.Children.Add(opts);
        _tabs[0].Children.Add(sec);

        _largeDel = Btn("Mover marcados para a Lixeira", DeleteLarge, true); _largeDel.IsEnabled = false;
        var bar = new DockPanel(); DockPanel.SetDock(_largeDel, Dock.Right); bar.Children.Add(_largeDel); bar.Children.Add(_largeSum);
        _largeCard = new Border { Style = S("Card"), Child = V(bar, _largeList), Visibility = Visibility.Collapsed };
        _tabs[0].Children.Add(_largeCard);
    }

    async void ScanLarge(object s, RoutedEventArgs e)
    {
        if (_largeCts != null) { _largeCts.Cancel(); return; }
        _largeCts = new CancellationTokenSource();
        var b = (Button)s; b.Content = "Parar"; _largeCard.Visibility = Visibility.Visible; _largeSum.Text = "";
        _largeList.Children.Clear(); _largeList.Children.Add(Loader("Procurando arquivos grandes..."));
        long min = (long)((ComboBoxItem)_min.SelectedItem).Tag; bool old = _old.IsChecked == true, skip = _appData.IsChecked == true; var root = _root; var ct = _largeCts.Token;
        try { _large = await Task.Run(() => Files.Large(root, min, old, skip, ct)); } catch (OperationCanceledException) { _large = new(); }
        _largeCts = null; b.Content = "Procurar";
        _largeList.Children.Clear();
        if (_large.Count == 0) { _largeSum.Text = "Nada encontrado com esses filtros."; return; }
        foreach (var f in _large)
        {
            var fe = f;
            var cb = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            cb.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(FileEntry.Selected)) { Source = fe, Mode = BindingMode.TwoWay });
            cb.Checked += (_, _) => UpdateLarge(); cb.Unchecked += (_, _) => UpdateLarge();
            var size = T(Util.Size(fe.Size), "H2", wrap: false); size.Width = 90;
            var left = new DockPanel(); DockPanel.SetDock(cb, Dock.Left); left.Children.Add(cb); DockPanel.SetDock(size, Dock.Left); left.Children.Add(size);
            left.Children.Add(V(T(fe.Name, wrap: false), T($"{Path.GetDirectoryName(fe.Path)}   •   modificado em {fe.Modified:dd/MM/yyyy}", "Sub", wrap: false)));
            _largeList.Children.Add(Row(left, Btn("Abrir pasta", (_, _) => Util.OpenInExplorer(fe.Path), false)));
        }
        UpdateLarge();
    }

    void UpdateLarge()
    {
        var sel = _large.Where(f => f.Selected).ToList();
        _largeSum.Text = sel.Count == 0 ? $"{_large.Count} arquivo(s), {Util.Size(_large.Sum(f => f.Size))} no total. Marque o que quer apagar." : $"{sel.Count} marcado(s)  •  libera {Util.Size(sel.Sum(f => f.Size))}";
        _largeDel.IsEnabled = sel.Count > 0;
    }

    async void DeleteLarge(object s, RoutedEventArgs e)
    {
        var sel = _large.Where(f => f.Selected).ToList();
        if (!Dialog.Ask("Mover para a Lixeira", $"Mover {sel.Count} arquivo(s) ({Util.Size(sel.Sum(f => f.Size))}) para a Lixeira? Você ainda pode recuperá-los de lá.", "Mover", "Cancelar", DlgKind.Question,
            sel.Take(8).Select(f => f.Path).ToList())) return;
        int n = await Task.Run(() => Files.ToRecycleBin(sel.Select(f => f.Path)));
        Dialog.Show("Pronto", $"{n} arquivo(s) foram para a Lixeira. Esvazie a Lixeira para liberar o espaço.", DlgKind.Success);
        ScanLarge(new Button(), null);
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
            int n = await Task.Run(Files.Undo);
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
        var (plan, inst) = await Task.Run(() => (Files.Plan(), Files.OldInstallers()));
        _orgPreview.Children.Clear();
        _undo.Visibility = Files.CanUndo ? Visibility.Visible : Visibility.Collapsed;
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
        foreach (var f in inst.Take(30))
        {
            var fe = f;
            _installers.Children.Add(Row(V(T(fe.Name, wrap: false), T($"{Util.Size(fe.Size)}   •   baixado em {fe.Modified:dd/MM/yyyy}", "Sub")), Btn("Abrir pasta", (_, _) => Util.OpenInExplorer(fe.Path))));
        }
        var del = Btn($"Mover os {inst.Count} para a Lixeira ({Util.Size(inst.Sum(i => i.Size))})", async (_, _) =>
        {
            if (!Dialog.Ask("Apagar instaladores", $"Mover {inst.Count} instalador(es) antigos para a Lixeira?", "Mover", "Cancelar", DlgKind.Question)) return;
            await Task.Run(() => Files.ToRecycleBin(inst.Select(i => i.Path)));
            await LoadOrganize();
        }, true);
        del.Margin = new Thickness(0, 10, 0, 0); del.HorizontalAlignment = HorizontalAlignment.Left;
        _installers.Children.Add(del);
    }

    async void Organize(object s, RoutedEventArgs e)
    {
        var (moved, failed) = await Task.Run(Files.Organize);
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
        body.Children.Add(Row(H(Icon("", 14, "Warn"), T("  Em SSDs (como o seu Kingston), o próprio disco pode guardar cópias internas. A garantia é total em HDs e pendrives; em SSD, é a melhor proteção possível sem criptografia.", "Sub"))));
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
        int ok = await Task.Run(() => list.Count(Files.Shred));
        _shred.RemoveAll(f => !File.Exists(f));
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
    List<AppxItem> _all;
    bool _loaded;

    public AppxPage()
    {
        Content = Page("Apps do Windows", "Aplicativos que já vêm com o Windows ou da Microsoft Store. Muitos ninguém usa e só ocupam espaço ou rodam em segundo plano.", out var root);
        _onlyBloat.Checked += (_, _) => Render(); _onlyBloat.Unchecked += (_, _) => Render();
        var removeAll = Btn("Remover todos os recomendados", RemoveAll, true);
        root.Children.Add(Section("", "Aplicativos instalados", "Remover é seguro: qualquer um pode ser instalado de novo pela Microsoft Store. Os essenciais (Store, winget, Edge) ficam protegidos.",
            out var body, "Accent", removeAll));
        body.Children.Add(new Border { Margin = new Thickness(0, 10, 0, 0), Child = _onlyBloat });
        root.Children.Add(_list);
        Loaded += async (_, _) =>
        {
            if (_loaded) return; _loaded = true;
            _list.Children.Add(Loader("Listando aplicativos do Windows..."));
            _all = await Task.Run(Appx.Load);
            Render();
        };
    }

    void Render()
    {
        if (_all == null) return;
        _list.Children.Clear();
        var show = _all.Where(a => _onlyBloat.IsChecked != true || a.Bloat).ToList();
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
                        app.Removed = await Task.Run(() => Appx.Remove(app));
                        if (!app.Removed) Dialog.Show("Não foi possível", $"O Windows não deixou remover \"{app.Friendly}\".", DlgKind.Warning);
                        SetStatus();
                    });
                    if (app.Essential) { b.IsEnabled = false; b.ToolTip = "Necessário para o Windows ou para instalar outros programas."; }
                    status.Content = b;
                }
            }
            SetStatus();
            var row = Row(V(name, T(app.Name, "Sub", wrap: false)), status);
            row.Background = B("CardBg"); row.Margin = new Thickness(0, 0, 12, 6);
            _list.Children.Add(row);
        }
    }

    async void RemoveAll(object s, RoutedEventArgs e)
    {
        if (_all == null) return;
        var bloat = _all.Where(a => a.Bloat && !a.Removed).ToList();
        if (bloat.Count == 0) { Dialog.Show("Nada a remover", "Não há apps recomendados para remover.", DlgKind.Info); return; }
        if (!Dialog.Ask("Remover apps", $"Remover {bloat.Count} aplicativo(s)? Dá para reinstalar qualquer um pela Microsoft Store.", "Remover", "Cancelar", DlgKind.Question,
            bloat.Select(b => b.Friendly).ToList())) return;
        int ok = await Dialog.Progress("Removendo apps", "Isso leva alguns segundos por aplicativo...",
            () => Task.Run(() => bloat.Count(a => a.Removed = Appx.Remove(a))),
            n => ("Pronto", $"{n} de {bloat.Count} aplicativo(s) removidos.", DlgKind.Success));
        Render();
    }
}
