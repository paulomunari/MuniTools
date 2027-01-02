using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace MuniTools.Pages;

public partial class UpdatesPage : UserControl
{
    List<UpdateItem> _wu = new(), _all = new(), _wg = new(); // _all inclui os ignorados
    bool _busy;

    public UpdatesPage()
    {
        InitializeComponent();
        WuInstallBtn.Visibility = Visibility.Collapsed; WgInstallBtn.Visibility = Visibility.Collapsed;
        static bool Get(object i) => ((UpdateItem)i).IsChecked;
        static void Set(object i, bool v) => ((UpdateItem)i).IsChecked = v;
        static bool Rec(object i) => ((UpdateItem)i).Recommended;
        static bool Can(object i) => ((UpdateItem)i).Selectable;
        WuSel.Setup(() => _wu, Get, Set, Rec, Can, i => ((UpdateItem)i).Size, Buttons);
        WgSel.Setup(() => _wg, Get, Set, Rec, Can, null, Buttons);
        if (App.Demo)
        {
            _wu = WindowsUpdate.DemoItems(); _all = PackageSources.DemoPrograms();
            ShowWu(); ShowPrograms();
        }
        else if (!Winget.Available)
        {
            bool others = PackageSources.Any;
            WgStatus.Text = others ? "O winget, o instalador oficial e gratuito da Microsoft, não está neste PC. Com ele, muito mais programas podem ser atualizados aqui."
                : "Para atualizar programas é preciso o winget, o instalador oficial e gratuito da Microsoft. Ele não está neste PC, mas dá para instalar com um clique.";
            WgSearchBtn.Visibility = others ? Visibility.Visible : Visibility.Collapsed;
            WgGetBtn.Visibility = Visibility.Visible;
        }
        ShowIgnored();
        Loaded += async (_, _) =>
        {
            if (DrvList.Children.Count == 0) ShowDrivers(await Task.Run(DriverPages.Detect));
            if (App.Demo) return;
            var b = await Task.Run(WindowsUpdate.Blockers);
            Blockers.ItemsSource = b;
            if (b.Count > 0 && await Task.Run(WuPolicy.Managed)) BlockText.Text = "Este PC é gerenciado por uma empresa ou escola, e o MuniTools não muda as políticas dela. Se a procura falhar, fale com quem cuida do PC.";
            BlockCard.Visibility = b.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        };
    }

    static UpdateItem Item(object s) => (UpdateItem)((FrameworkElement)s).DataContext;

    void ItemClick(object s, RoutedEventArgs e) { var it = Item(s); (it.PackageId == null ? WuSel : WgSel).Clicked(it); }

    void Buttons()
    {
        WuInstallBtn.IsEnabled = !_busy && _wu.Any(u => u.IsChecked);
        WgInstallBtn.IsEnabled = !_busy && _wg.Any(u => u.IsChecked);
        WuSearchBtn.IsEnabled = WgSearchBtn.IsEnabled = !_busy;
    }

    /// Uma operação por vez: dois instaladores ao mesmo tempo falham por conflito.
    void Busy(bool on)
    {
        _busy = on;
        foreach (var c in new FrameworkElement[] { WuTools, WuList, WgSel, WgList, IgnBox, WgGetBtn }) c.IsHitTestVisible = !on;
        WuSel.Refresh(); WgSel.Refresh(); Buttons();
    }

    // ================= Windows Update =================
    /// Executa com o Windows Update liberado e depois restaura o estado original.
    static T WithWu<T>(Func<T> work)
    {
        var restore = WindowsUpdate.Unblock();
        try
        {
            try { return work(); }
            catch (Exception ex) when ((uint)ex.HResult == 0x8024500C && !WuPolicy.Managed()) { WindowsUpdate.Retry(); return work(); }
        }
        finally { restore(); }
    }

    void ShowWu()
    {
        WuList.ItemsSource = _wu;
        bool any = _wu.Count > 0;
        WuTools.Visibility = WuInstallBtn.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        WuPoint.Visibility = _wu.Any(u => u.Kind == "Driver") ? Visibility.Visible : Visibility.Collapsed;
        if (any)
        {
            int drv = _wu.Count(u => u.Kind == "Driver"), sec = _wu.Count(u => u.Kind == "Segurança");
            WuStatus.Text = $"{L.N(_wu.Count, "{0} atualização encontrada", "{0} atualizações encontradas")}  •  Segurança: {sec}  •  Drivers: {drv}  •  Outras: {_wu.Count - sec - drv}";
        }
        WuSearchBtn.Content = "Procurar de novo";
        WuSel.Refresh(); Buttons();
    }

    async void WuSearch(object s, RoutedEventArgs e)
    {
        if (App.Demo) return;
        Busy(true);
        WuStatus.Text = "Procurando atualizações...";
        _wu = new(); WuList.ItemsSource = null; WuTools.Visibility = Visibility.Collapsed; WuLoader.Visibility = Visibility.Visible;
        string error = null;
        try { _wu = await Task.Run(() => WithWu(WindowsUpdate.Search)); }
        catch (Exception ex) { error = "Não foi possível consultar: " + WindowsUpdate.ErrorText(ex); }
        WuLoader.Visibility = Visibility.Collapsed;
        Busy(false); ShowWu();
        if (error != null) WuStatus.Text = error;
        else if (_wu.Count == 0) WuStatus.Text = "Tudo atualizado! Nenhuma atualização pendente.";
    }

    async void WuInstall(object s, RoutedEventArgs e)
    {
        var sel = _wu.Where(u => u.IsChecked).ToList();
        if (sel.Count == 0 || App.Demo) return;
        if (!Dialog.Ask(L.N(sel.Count, "Instalar {0} atualização?", "Instalar {0} atualizações?"), "Pode demorar e talvez seja preciso reiniciar no final. Você pode continuar usando o PC enquanto isso. Os termos de licença da Microsoft são aceitos automaticamente.",
                "Instalar", "Cancelar", DlgKind.Question, sel.Select(u => u.Title))) return;
        using var work = Work.Begin();
        Busy(true); WuBusy.Visibility = Visibility.Visible;
        try
        {
            if (WuPoint.IsChecked == true && sel.Any(u => u.Kind == "Driver"))
            {
                WuStatus.Text = "Criando ponto de restauração...";
                bool made = false; try { made = await Task.Run(Tweaks.CreateRestorePoint) == 0; } catch { }
                if (!made && !Dialog.Ask("O ponto de restauração não foi criado", "O Windows não conseguiu criar o ponto. Se um driver der problema, será mais difícil voltar atrás. Quer instalar assim mesmo?", "Instalar", "Cancelar", DlgKind.Warning))
                { WuStatus.Text = "Nada foi instalado."; return; }
            }
            var (ok, fail, reboot) = await Task.Run(() => WithWu(() => WindowsUpdate.Install(sel, m => Dispatcher.Invoke(() => WuStatus.Text = m))));
            WuStatus.Text = Summary("Instaladas", ok, fail) + (reboot ? "  •  Reinicie o PC para concluir." : "");
            WuBusy.Visibility = Visibility.Collapsed;
            if (!reboot) Dialog.Show("Atualizações concluídas", WuStatus.Text, fail == 0 ? DlgKind.Success : DlgKind.Warning);
            else if (Dialog.Ask("Reiniciar agora?", "Algumas atualizações só terminam depois de reiniciar o computador. Salve seus trabalhos antes.", "Reiniciar", "Depois", DlgKind.Warning))
                Util.Run("shutdown", "/r /t 5");
        }
        catch (Exception ex) { WuStatus.Text = "Não foi possível instalar: " + WindowsUpdate.ErrorText(ex); }
        finally { WuBusy.Visibility = Visibility.Collapsed; Busy(false); }
    }

    static string Summary(string label, int ok, int fail) => $"{label}: {ok}" + (fail > 0 ? $"  •  Com falha: {fail}" : "");

    // ================= Drivers do fabricante =================
    void ShowDrivers(List<DriverPage> pages)
    {
        DrvList.Children.Clear();
        foreach (var p in pages)
            DrvList.Children.Add(Ui.Row(Ui.V(Ui.T(p.Part + ": " + p.Brand, size: 13.5), Ui.T(p.Tool, "Sub")), Ui.Btn("Abrir site oficial", (_, _) => Util.OpenUrl(p.Url))));
        DrvCard.Visibility = pages.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ================= Programas =================
    void ShowPrograms()
    {
        _wg = _all.Where(i => !IgnoredPackages.Has(i)).ToList();
        WgList.ItemsSource = _wg;
        WgInstallBtn.Visibility = _wg.Any(i => i.Selectable) ? Visibility.Visible : Visibility.Collapsed;
        if (_wg.Count > 0) WgStatus.Text = L.N(_wg.Count, "{0} programa com versão nova.", "{0} programas com versão nova.");
        else if (_all.Count > 0) WgStatus.Text = "Só há versões novas dos programas que você ignorou.";
        WgSearchBtn.Content = "Procurar de novo";
        WgSel.Refresh(); Buttons();
    }

    void ShowIgnored()
    {
        var l = IgnoredPackages.List;
        IgnBox.Header = L.N(l.Count, "{0} programa ignorado", "{0} programas ignorados");
        IgnList.ItemsSource = l.ToList();
        IgnBox.Visibility = l.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Warn(string text)
    {
        var t = Ui.T(text, "Sub", fg: "Warn", m: new Thickness(4, 0, 0, 4));
        WgWarn.Children.Add(t);
    }

    async void WgSearch(object s, RoutedEventArgs e)
    {
        if (App.Demo) return;
        Busy(true);
        WgStatus.Text = "Procurando programas desatualizados...";
        _all = new(); _wg = new(); WgList.ItemsSource = null; WgWarn.Children.Clear(); WgSel.Refresh(); WgLoader.Visibility = Visibility.Visible;
        List<SourceResult> src = new(); string error = null;
        try { (_all, src) = await PackageSources.Load(); }
        catch (Exception ex) { error = ex.Message; }
        foreach (var i in _all) i.IsChecked = i.Recommended;
        WgLoader.Visibility = Visibility.Collapsed;
        Busy(false); ShowPrograms();
        foreach (var r in src.Where(r => r.Error != null)) Warn($"{r.Name}: {r.Error}.");
        if (_all.Any(i => i.Source == "scoop"))
            Warn("Os programas do Scoop são só avisados: ele deve rodar sem permissão de administrador, e o MuniTools usa essa permissão. Copie o comando e cole em um terminal comum. Rode \"scoop update\" antes para atualizar o catálogo.");
        if (error != null) WgStatus.Text = "Não foi possível consultar: " + error;
        else if (_all.Count == 0)
            WgStatus.Text = src.All(r => r.Error != null) ? "Não foi possível verificar os programas. Tente de novo." : src.Any(r => r.Error != null) ? "Nenhuma versão nova nas fontes que responderam." : "Todos os programas estão atualizados!";
    }

    async void WgInstall(object s, RoutedEventArgs e)
    {
        var sel = _wg.Where(u => u.IsChecked).ToList();
        if (sel.Count == 0 || App.Demo) return;
        if (!Dialog.Ask(L.N(sel.Count, "Atualizar {0} programa?", "Atualizar {0} programas?"), "Feche esses programas antes. A atualização é silenciosa e aceita os termos de cada programa.",
                "Atualizar", "Cancelar", DlgKind.Question, sel.Select(u => $"{u.Title}   ({u.Available}, {u.SourceText})"))) return;
        using var work = Work.Begin();
        Busy(true); WgBusy.Visibility = Visibility.Visible;
        int ok = 0, fail = 0, same = 0; bool reboot = false, stop = false;
        foreach (var it in sel)
        {
            if (stop) { it.SetStatus("Não iniciado", "Warn"); continue; }
            WgStatus.Text = "Atualizando " + it.Title + "...";
            it.SetStatus("Atualizando...");
            var r = await Task.Run(() => PackageSources.Upgrade(it));
            switch (r.Outcome)
            {
                case Outcome.Updated: ok++; it.Selectable = false; it.SetStatus("Atualizado", "Good"); break;
                case Outcome.Reboot: ok++; reboot = true; it.Selectable = false; it.SetStatus("Precisa reiniciar", "Warn", r.Reason, r.Tech); break;
                case Outcome.Nothing: same++; it.Selectable = false; it.SetStatus("Sem mudança", "SubFg", r.Reason, r.Tech); break;
                // o instalador pode continuar rodando: começar outro agora daria conflito
                case Outcome.TimedOut: fail++; stop = true; it.SetStatus("Demorou demais", "Bad", r.Reason, r.Tech); break;
                default: fail++; it.SetStatus("Falhou", "Bad", r.Reason, r.Tech); break;
            }
        }
        int left = sel.Count - ok - fail - same;
        WgStatus.Text = Summary("Atualizados", ok, fail) + (same > 0 ? $"  •  Sem mudança: {same}" : "") + (left > 0 ? $"  •  Não iniciados: {left}" : "")
            + (reboot ? "  •  Reinicie o PC para concluir." : "");
        WgBusy.Visibility = Visibility.Collapsed; Busy(false);
        Dialog.Show(fail == 0 ? "Programas atualizados" : "Alguns programas não foram atualizados", WgStatus.Text + (fail > 0 ? "\nO motivo aparece embaixo de cada programa." : ""), fail == 0 && !reboot ? DlgKind.Success : DlgKind.Warning);
    }

    void CopyCommand(object s, RoutedEventArgs e)
    {
        var it = Item(s);
        try { System.Windows.Clipboard.SetText(it.Command); it.SetStatus("Copiado", "Good"); }
        catch { Dialog.Show("Não foi possível copiar", it.Command, DlgKind.Warning); }
    }

    // ================= Ignorados =================
    void AskIgnore(object s, RoutedEventArgs e) { var it = Item(s); it.Asking = !it.Asking; }
    void CancelIgnore(object s, RoutedEventArgs e) => Item(s).Asking = false;
    void IgnoreVersion(object s, RoutedEventArgs e) => Ignore(Item(s), true);
    void IgnoreAll(object s, RoutedEventArgs e) => Ignore(Item(s), false);

    void Ignore(UpdateItem it, bool onlyThis) { it.Asking = false; it.IsChecked = false; SaveIgnored(() => IgnoredPackages.Add(it, onlyThis)); }
    void Unignore(object s, RoutedEventArgs e) { var g = (IgnoredPackage)((FrameworkElement)s).DataContext; SaveIgnored(() => IgnoredPackages.Remove(g)); }

    void SaveIgnored(Action change)
    {
        try { change(); }
        catch (Exception ex) { Dialog.Show("Não foi possível salvar", "A lista de ignorados vale só até fechar o MuniTools. Detalhe: " + ex.Message, DlgKind.Warning); }
        if (_all.Count > 0) ShowPrograms();
        ShowIgnored();
    }

    async void WgGet(object s, RoutedEventArgs e)
    {
        bool store = await Task.Run(Winget.StoreAvailable);
        if (store && Dialog.Ask("Instalar o winget", "Sua Microsoft Store está ativa. O jeito mais simples é instalar pela Store (página \"Instalador de Aplicativo\"). Prefere a Store ou instalar direto?",
                "Abrir a Store", "Instalar direto", DlgKind.Question))
        { Winget.OpenStoreForWinget(); return; }
        if (!store && !Dialog.Ask("Instalar o winget sem a Store", "Não encontrei a Microsoft Store (normal em Windows LTSC, Server ou versões modificadas). Vou baixar os pacotes oficiais da Microsoft no GitHub e instalar direto.",
                "Instalar", "Cancelar", DlgKind.Question, new[] { "Microsoft.VCLibs (dependência)", "Microsoft.UI.Xaml 2.8 (dependência)", "App Installer / winget (aka.ms/getwinget)" })) return;

        var (ok, log) = await Dialog.Progress("Instalando o winget...", "Baixando os pacotes oficiais da Microsoft (cerca de 250 MB). Pode levar alguns minutos.",
            () => Task.Run(Winget.InstallWithoutStore),
            r => r.ok ? ("winget instalado!", "Agora já dá para atualizar seus programas.", DlgKind.Success)
                      : ("Não foi possível instalar", "Esta versão do Windows pode não aceitar pacotes de app (Add-AppxPackage). Detalhe: " + (r.log.Length > 300 ? r.log[^300..] : r.log), DlgKind.Error));
        if (ok)
        {
            WgGetBtn.Visibility = Visibility.Collapsed; WgSearchBtn.Visibility = Visibility.Visible;
            WgStatus.Text = "winget pronto. Clique em Procurar.";
        }
    }
}
