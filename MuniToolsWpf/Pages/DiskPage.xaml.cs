using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MuniTools.Pages;

public record DriveVM(string Title, string Path, double Pct, string Line);
public record RowVM(DNode Node, string Name, string Path, string Glyph, Brush Brush, double Pct, string SizeText, string PctText);
public record ExtVM(string Ext, double Pct, string SizeText, string CountText);
public record FileVM(DNode Node, string Path, string SizeText);

public partial class DiskPage : UserControl
{
    DNode _cur;
    bool _scanning;
    // A análise de um disco inteiro ocupa muita memória: solta 5 minutos depois de sair da tela.
    readonly DispatcherTimer _release = new() { Interval = TimeSpan.FromMinutes(5) };

    public DiskPage()
    {
        InitializeComponent();
        Drives.ItemsSource = DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable).Select(d =>
        {
            double pct = 100.0 * (d.TotalSize - d.TotalFreeSpace) / d.TotalSize;
            var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Disco local" : d.VolumeLabel;
            return new DriveVM($"{label} ({d.Name.TrimEnd('\\')})", d.Name, pct, $"{Util.Size(d.TotalFreeSpace)} livres de {Util.Size(d.TotalSize)}");
        }).ToList();
        Map.Navigate += Show;
        _release.Tick += (_, _) => Release();
        IsVisibleChanged += (_, _) => { _release.Stop(); if (!IsVisible && !_scanning) _release.Start(); };
    }

    void Release()
    {
        _release.Stop();
        if (!_scanning && !IsVisible) Clear();
    }

    /// Tira a análise da tela e da memória.
    void Clear()
    {
        if (_cur == null) return;
        var root = _cur; while (root.Parent != null) root = root.Parent;
        _cur = null;
        Rows.ItemsSource = null; BigFiles.ItemsSource = null; Exts.ItemsSource = null; Tips.ItemsSource = null;
        Map.Clear();
        Result.Visibility = Visibility.Collapsed;
        // O WPF guarda as últimas listas exibidas, e elas apontam para a árvore inteira: é preciso desmontá-la.
        // O GC.Collect é porque, com o programa parado, a limpeza automática demoraria a acontecer.
        Task.Run(() => { Unlink(root); root = null; GC.Collect(); });
    }

    static void Unlink(DNode n)
    {
        foreach (var c in n.Children) Unlink(c);
        n.Children = new();
        n.Parent = null;
    }

    void ScanDrive(object s, RoutedEventArgs e) => _ = Scan((string)((Button)s).Tag);

    void ScanFolder(object s, RoutedEventArgs e)
    {
        var p = Ui.PickFolder("Analisar uma pasta específica...");
        if (p != null) _ = Scan(p);
    }

    async Task Scan(string path)
    {
        Clear();
        Progress.Visibility = Visibility.Visible; Result.Visibility = Visibility.Collapsed;
        IsEnabled = false; _scanning = true;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        var start = DateTime.Now;
        t.Tick += (_, _) => ProgressText.Text = $"Analisando {path} ...  {Interlocked.Read(ref DiskScanner.Counter):N0} itens lidos  ({(DateTime.Now - start).TotalSeconds:0} s)";
        t.Start();
        ScanResult r;
        try { r = await Task.Run(() => DiskScanner.Scan(path)); }
        finally { t.Stop(); _scanning = false; }
        if (!IsVisible) _release.Start();
        IsEnabled = true;
        Progress.Visibility = Visibility.Collapsed; Result.Visibility = Visibility.Visible;

        var tips = DiskScanner.Tips(r);
        Tips.ItemsSource = tips;
        TipsCard.Visibility = tips.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BigFiles.ItemsSource = r.BigFiles.Select(b => new FileVM(b, b.Path, Util.Size(b.Size))).ToList();
        long total = Math.Max(1, r.Root.Size);
        Exts.ItemsSource = r.Extensions.Take(60).Select(x => new ExtVM(x.Ext, 100.0 * x.Size / total, Util.Size(x.Size), L.N(x.Count, "{0} arquivo", "{0} arquivos"))).ToList();
        Show(r.Root);
        CurInfo.Text += $"   •   analisado em {r.Elapsed.TotalSeconds:0.0} s ({(r.FastMode ? "modo rápido, leitura direta do NTFS" : "modo normal")})";
    }

    void Show(DNode n)
    {
        if (n == null) return;
        _cur = n;
        CurTitle.Text = n.Path;
        CurInfo.Text = (n.Files == 1 ? $"{Util.Size(n.Size)} em 1 arquivo" : $"{Util.Size(n.Size)} em {n.Files:N0} arquivos");
        BackBtn.IsEnabled = n.Parent != null;
        long max = Math.Max(1, n.Children.FirstOrDefault()?.Size ?? 1);
        long tot = Math.Max(1, n.Size);
        var folder = (Brush)FindResource("Accent"); var file = (Brush)FindResource("Warn"); var grp = (Brush)FindResource("SubFg");
        Rows.ItemsSource = n.Children.Take(200).Select(c => new RowVM(c, c.Name, c.Path,
            c.IsGroup ? "" : c.IsDir ? "" : "", c.IsGroup ? grp : c.IsDir ? folder : file,
            100.0 * c.Size / max, Util.Size(c.Size), $"{100.0 * c.Size / tot:0.0}%")).ToList();
        Map.Show(n);
    }

    void RowClick(object s, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)s).Tag is RowVM r && r.Node.IsDir && r.Node.Children.Count > 0) Show(r.Node);
    }
    void Back(object s, RoutedEventArgs e) { if (_cur?.Parent != null) Show(_cur.Parent); }
    void OpenCurrent(object s, RoutedEventArgs e) { if (_cur != null) Util.OpenInExplorer(_cur.Path); }
    void OpenRow(object s, RoutedEventArgs e)
    {
        e.Handled = true;
        var tag = ((FrameworkElement)s).Tag;
        var n = tag is RowVM r ? r.Node : tag is FileVM f ? f.Node : null;
        if (n != null) Util.OpenInExplorer(n.IsGroup ? n.Parent?.Path ?? n.Path : n.Path);
    }
}
