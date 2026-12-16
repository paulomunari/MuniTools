using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MuniTools.Pages;

public partial class DupPage : UserControl
{
    readonly ObservableCollection<string> _folders = new();
    List<DupGroup> _groups = new();
    CancellationTokenSource _cts;

    public DupPage()
    {
        InitializeComponent();
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var f in new[] { "Downloads", "Documents", "Pictures", "Videos", "Music", "Desktop" })
        {
            var p = System.IO.Path.Combine(user, f);
            if (System.IO.Directory.Exists(p)) _folders.Add(p);
        }
        Folders.ItemsSource = _folders;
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
            var roots = _folders.ToList();
            _groups = await Task.Run(() => Duplicates.Find(roots, min, _cts.Token, st => stage = st, skipDev));
            Groups.ItemsSource = _groups;
            Status.Text = _groups.Count == 0 ? "Nenhum arquivo duplicado encontrado. 🎉" : $"{_groups.Count} grupo(s) de arquivos iguais.";
            ResultBar.Visibility = _groups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Recalc(null, null);
        }
        catch (OperationCanceledException) { Status.Text = "Busca interrompida."; }
        t.Stop();
        FindBtn.Visibility = Visibility.Visible; CancelBtn.Visibility = Visibility.Collapsed; Busy.Visibility = Visibility.Collapsed;
    }

    void Cancel(object s, RoutedEventArgs e) => _cts?.Cancel();

    void Recalc(object s, RoutedEventArgs e)
    {
        var sel = _groups.SelectMany(g => g.Files.Where(f => f.IsChecked).Select(_ => g.Size)).ToList();
        Total.Text = $"{sel.Count} marcado(s)  •  libera {Util.Size(sel.Sum())}";
        DeleteBtn.IsEnabled = sel.Count > 0;
    }

    void SelectCopies(object s, RoutedEventArgs e)
    { foreach (var g in _groups) for (int i = 0; i < g.Files.Count; i++) g.Files[i].IsChecked = i > 0; Recalc(null, null); }
    void SelectNone(object s, RoutedEventArgs e)
    { foreach (var f in _groups.SelectMany(g => g.Files)) f.IsChecked = false; Recalc(null, null); }

    void Open(object s, RoutedEventArgs e) => Util.OpenInExplorer((string)((Button)s).Tag);

    async void Delete(object s, RoutedEventArgs e)
    {
        // Nunca apagar todas as cópias de um grupo
        var allChecked = _groups.Where(g => g.Files.All(f => f.IsChecked)).ToList();
        if (allChecked.Count > 0)
        {
            Dialog.Show("Uma cópia precisa ficar", $"Em {allChecked.Count} grupo(s) você marcou todas as cópias. Deixe pelo menos uma desmarcada em cada grupo.", DlgKind.Warning,
                allChecked.Take(8).Select(g => g.Name));
            return;
        }
        var files = _groups.SelectMany(g => g.Files.Where(f => f.IsChecked).Select(f => (g, f))).ToList();
        long size = files.Sum(x => x.g.Size);
        if (!Dialog.Ask($"Mover {files.Count} arquivo(s) para a Lixeira?", $"Libera {Util.Size(size)}. Uma cópia de cada arquivo continua guardada. Dá para recuperar pela Lixeira.",
                "Mover para a Lixeira", "Cancelar", DlgKind.Danger, files.Take(15).Select(x => x.f.Path))) return;
        IsEnabled = false;
        int ok = await Task.Run(() => { int n = 0; foreach (var x in files) { try { Duplicates.ToRecycleBin(x.f.Path); n++; } catch { } } return n; });
        IsEnabled = true;
        foreach (var (g, f) in files) g.Files.Remove(f);
        _groups = _groups.Where(g => g.Files.Count > 1).Select(g => new DupGroup { Name = g.Name, Size = g.Size, Files = g.Files }).ToList();
        Groups.ItemsSource = null; Groups.ItemsSource = _groups;
        Recalc(null, null);
        Dialog.Show("Pronto!", $"{ok} arquivo(s) movido(s) para a Lixeira.", DlgKind.Success);
    }
}
