using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MuniTools.Pages;

/// Proteção dos duplicados: em cada grupo sempre sobra uma cópia desmarcada, e nada é apagado
/// sem conferir, na hora, que essa cópia continua lá e igual.
public class DupGuard
{
    readonly List<DupGroup> _groups;
    readonly Dictionary<DupGroup, DupFile> _keep = new();
    public DupGuard(List<DupGroup> groups) { _groups = groups; Enforce(); }

    /// Desmarca a cópia que estava guardada nos grupos em que tudo ficou marcado.
    public void Enforce()
    {
        foreach (var g in _groups)
        {
            if (g.Files.All(f => f.IsChecked)) (_keep.TryGetValue(g, out var k) && g.Files.Contains(k) ? k : g.Files[0]).IsChecked = false;
            _keep[g] = g.Files.First(f => !f.IsChecked);
        }
    }

    /// O mesmo arquivo aparece duas vezes quando uma pasta escolhida fica dentro de outra: isso não é uma cópia.
    public static List<DupGroup> Distinct(IEnumerable<DupGroup> groups) => groups
        .Select(g => new DupGroup { Name = g.Name, Size = g.Size, Files = g.Files.DistinctBy(f => System.IO.Path.GetFullPath(f.Path), StringComparer.OrdinalIgnoreCase).ToList() })
        .Where(g => g.Files.Count > 1).ToList();

    static bool Unchanged(DupFile f, long size)
    {
        try { var i = new System.IO.FileInfo(f.Path); return i.Exists && i.Length == size && i.LastWriteTime == f.Modified; } catch { return false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileInfoNative { public uint Attr; public long Created, Accessed, Written; public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow; }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, out FileInfoNative i);

    /// Identidade do arquivo no disco: dois caminhos (atalho de pasta, unidade virtual) podem levar ao mesmo arquivo.
    static (uint, uint, uint)? Id(string path)
    {
        try
        {
            using var h = System.IO.File.OpenHandle(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete);
            return GetFileInformationByHandle(h, out var i) ? (i.Volume, i.IndexHigh, i.IndexLow) : null;
        }
        catch { return null; }
    }

    /// Apaga os marcados e devolve só os que saíram mesmo. bin manda um arquivo para a Lixeira.
    public static HashSet<DupFile> Delete(IEnumerable<DupGroup> groups, Action<string> bin)
    {
        var gone = new HashSet<DupFile>();
        foreach (var g in groups)
        {
            var sel = g.Files.Where(f => f.IsChecked).ToList();
            if (sel.Count == 0) continue;
            var keep = g.Files.FirstOrDefault(f => !f.IsChecked && Unchanged(f, g.Size));
            if (keep == null || Id(keep.Path) is not { } keepId) continue;
            foreach (var f in sel)
            {
                if (!Unchanged(f, g.Size) || Id(f.Path) is not { } id || id == keepId) continue;
                try { bin(f.Path); if (!System.IO.File.Exists(f.Path)) gone.Add(f); } catch { }
            }
        }
        return gone;
    }
}

public partial class DupPage : UserControl
{
    readonly ObservableCollection<string> _folders = new();
    List<DupGroup> _groups = new();
    DupGuard _guard = new(new());
    CancellationTokenSource _cts;
    bool _running;

    public DupPage()
    {
        InitializeComponent();
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var f in new[] { "Downloads", "Documents", "Pictures", "Videos", "Music", "Desktop" })
        {
            var p = System.IO.Path.Combine(user, f);
            if (App.Demo) _folders.Add(@"C:\Users\Usuario\" + f);
            else if (System.IO.Directory.Exists(p)) _folders.Add(p);
        }
        Folders.ItemsSource = _folders;
        SelBar.Setup(() => _groups.SelectMany(g => g.Files), f => ((DupFile)f).IsChecked, (f, v) => ((DupFile)f).IsChecked = v,
            f => !_first.Contains(f), size: f => _size.TryGetValue((DupFile)f, out var s) ? s : 0, changed: Changed);
        if (App.Demo) Loaded += (_, _) => { if (_groups.Count == 0) Find(null, null); };
    }

    // a cópia mais antiga de cada grupo (a que fica em Recomendados) e o tamanho de cada arquivo
    HashSet<object> _first = new();
    Dictionary<DupFile, long> _size = new();

    void ShowGroups(List<DupGroup> groups)
    {
        _groups = groups; _guard = new(groups);
        _first = groups.Select(g => (object)g.Files[0]).ToHashSet();
        _size = groups.SelectMany(g => g.Files.Select(f => (f, g.Size))).ToDictionary(x => x.f, x => x.Size);
        Groups.ItemsSource = groups;
        ResultBar.Visibility = groups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Changed();
    }

    void Pick(object s, RoutedEventArgs e)
    {
        var f = (DupFile)((FrameworkElement)s).Tag; bool want = f.IsChecked;
        SelBar.Clicked(f);
        if (want && !f.IsChecked) KeepNote.Visibility = Visibility.Visible; // era a última cópia: explica por que não marcou
    }

    void Changed()
    {
        _guard.Enforce(); SelBar.Refresh();
        KeepNote.Visibility = Visibility.Collapsed;
        DeleteBtn.IsEnabled = _groups.Any(g => g.Files.Any(f => f.IsChecked));
    }

    static List<DupGroup> DemoGroups()
    {
        DupGroup G(string name, long size, params string[] folders) => new()
        {
            Name = name, Size = size,
            Files = folders.Select((d, i) => new DupFile { Path = $@"C:\Users\Usuario\{d}\{name}", Modified = DateTime.Today.AddDays(-300 + i * 47).AddHours(10), IsChecked = i > 0 }).ToList()
        };
        return new()
        {
            G("viagem-praia.mp4", 734L << 20, "Videos", @"Downloads\Celular", "Desktop"),
            G("apresentacao-final.pptx", 48L << 20, "Documents", "Downloads"),
            G("IMG_2041.jpg", 6L << 20, "Pictures", @"Pictures\Backup", "Downloads", "Desktop", @"Documents\Fotos", @"Pictures\2025"),
            G("musica-favorita.flac", 31L << 20, "Music", "Downloads"),
        };
    }

    void AddFolder(object s, RoutedEventArgs e)
    {
        var p = Ui.PickFolder("Onde procurar");
        if (p != null && !_folders.Contains(p)) _folders.Add(p);
    }
    void RemoveFolder(object s, RoutedEventArgs e) => _folders.Remove((string)((Button)s).Tag);

    async void Find(object s, RoutedEventArgs e)
    {
        if (_folders.Count == 0) { Status.Text = "Adicione pelo menos uma pasta."; return; }
        long min = long.Parse((string)((ComboBoxItem)MinSize.SelectedItem).Tag);
        bool skipDev = SkipDev.IsChecked == true;
        _cts = new CancellationTokenSource();
        FindBtn.Visibility = Visibility.Collapsed; CancelBtn.Visibility = Visibility.Visible; Busy.Visibility = Visibility.Visible;
        ResultBar.Visibility = Visibility.Collapsed; Groups.ItemsSource = null;
        string stage = "";
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        t.Tick += (_, _) => Status.Text = $"{stage}  {Interlocked.Read(ref Duplicates.Scanned):N0} arquivos vistos";
        t.Start();
        try
        {
            var roots = _folders.Where(f => App.Demo || System.IO.Directory.Exists(f)).ToList(); // pendrive retirado ou pasta apagada
            if (roots.Count == 0) throw new System.IO.DirectoryNotFoundException();
            ShowGroups(App.Demo ? DemoGroups() : await Task.Run(() => DupGuard.Distinct(Duplicates.Find(roots, min, _cts.Token, st => stage = st, skipDev))));
            Status.Text = _groups.Count == 0 ? "Nenhum arquivo duplicado encontrado. 🎉" : $"{_groups.Count} grupo(s) de arquivos iguais.  •  {Util.Size(_groups.Sum(g => g.Wasted))} em cópias repetidas";
        }
        catch (OperationCanceledException) { Status.Text = "Busca interrompida."; }
        catch (System.IO.DirectoryNotFoundException) { Status.Text = "Uma das pastas não existe mais ou o disco foi retirado. Confira a lista e procure de novo."; }
        catch (Exception ex) { Status.Text = "Não foi possível terminar a busca. Tente de novo."; Status.ToolTip = ex.Message; }
        finally { t.Stop(); }
        FindBtn.Visibility = Visibility.Visible; CancelBtn.Visibility = Visibility.Collapsed; Busy.Visibility = Visibility.Collapsed;
    }

    void Cancel(object s, RoutedEventArgs e) => _cts?.Cancel();

    void Open(object s, RoutedEventArgs e) => Util.OpenInExplorer((string)((Button)s).Tag);

    async void Delete(object s, RoutedEventArgs e)
    {
        _guard.Enforce(); // nunca apagar todas as cópias de um grupo
        var files = _groups.SelectMany(g => g.Files.Where(f => f.IsChecked).Select(f => (g, f))).ToList();
        if (_running || files.Count == 0) return;
        long size = files.Sum(x => x.g.Size);
        if (!Dialog.Ask($"Mover {files.Count} arquivo(s) para a Lixeira?", $"Libera {Util.Size(size)}. Uma cópia de cada arquivo continua guardada. Dá para recuperar pela Lixeira.",
                "Mover para a Lixeira", "Cancelar", DlgKind.Danger, files.Take(15).Select(x => x.f.Path))) return;
        // sem IsEnabled=false: a lista desativada do Windows fica branca
        using var work = Work.Begin();
        var host = (UIElement)Content; _running = true; host.IsHitTestVisible = false; host.Opacity = 0.55;
        var groups = _groups;
        var gone = App.Demo ? files.Select(x => x.f).ToHashSet() : await Task.Run(() => DupGuard.Delete(groups, Duplicates.ToRecycleBin));
        _running = false; host.IsHitTestVisible = true; host.Opacity = 1;
        ShowGroups(_groups.Select(g => new DupGroup { Name = g.Name, Size = g.Size, Files = g.Files.Where(f => !gone.Contains(f)).ToList() }).Where(g => g.Files.Count > 1).ToList());
        if (gone.Count == files.Count) Dialog.Show("Pronto!", $"{gone.Count} arquivo(s) movido(s) para a Lixeira.", DlgKind.Success);
        else Dialog.Show("Alguns arquivos ficaram", $"{gone.Count} de {files.Count} foram para a Lixeira. Os outros estão em uso ou mudaram depois da busca, então foram mantidos. Procure de novo para atualizar a lista.", DlgKind.Warning,
            files.Where(x => !gone.Contains(x.f)).Take(15).Select(x => x.f.Path));
    }
}
