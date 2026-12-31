using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace MuniTools.Pages;

public partial class UpdatesPage : UserControl
{
    List<UpdateItem> _wu = new(), _wg = new();

    public UpdatesPage()
    {
        InitializeComponent();
        WuInstallBtn.Visibility = Visibility.Collapsed; WgInstallBtn.Visibility = Visibility.Collapsed;
        if (!Winget.Available)
        {
            WgStatus.Text = "Para atualizar programas é preciso o winget, o instalador oficial e gratuito da Microsoft. Ele não está neste PC, mas dá para instalar com um clique.";
            WgSearchBtn.Visibility = WgInstallBtn.Visibility = Visibility.Collapsed;
            WgGetBtn.Visibility = Visibility.Visible;
        }
        Loaded += async (_, _) =>
        {
            var b = await Task.Run(WindowsUpdate.Blockers);
            Blockers.ItemsSource = b;
            if (b.Count > 0 && await Task.Run(WuPolicy.Managed)) BlockText.Text = "Este PC é gerenciado por uma empresa ou escola, e o MuniTools não muda as políticas dela. Se a procura falhar, fale com quem cuida do PC.";
            BlockCard.Visibility = b.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        };
    }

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

    async void WuSearch(object s, RoutedEventArgs e)
    {
        WuSearchBtn.IsEnabled = WuInstallBtn.IsEnabled = false;
        WuStatus.Text = "Procurando atualizações...";
        WuList.ItemsSource = null; WuLoader.Visibility = Visibility.Visible;
        try { _wu = await Task.Run(() => WithWu(WindowsUpdate.Search)); }
        catch (Exception ex) { _wu = new(); WuStatus.Text = "Não foi possível consultar: " + WindowsUpdate.ErrorText(ex); }
        WuLoader.Visibility = Visibility.Collapsed;
        WuList.ItemsSource = _wu;
        int drv = _wu.Count(u => u.Kind == "Driver"), sec = _wu.Count(u => u.Kind == "Segurança");
        if (_wu.Count == 0 && !WuStatus.Text.StartsWith("Não")) WuStatus.Text = "Tudo atualizado! Nenhuma atualização pendente.";
        else if (_wu.Count > 0) WuStatus.Text = $"{_wu.Count} disponível(is): {sec} de segurança, {drv} driver(s), {_wu.Count - sec - drv} outras.";
        WuSearchBtn.IsEnabled = true; WuInstallBtn.IsEnabled = _wu.Count > 0;
        WuInstallBtn.Visibility = _wu.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        WuSearchBtn.Content = "Procurar de novo";
    }

    async void WuInstall(object s, RoutedEventArgs e)
    {
        var sel = _wu.Where(u => u.IsChecked).ToList();
        if (sel.Count == 0) return;
        if (!Dialog.Ask($"Instalar {sel.Count} atualização(ões)?", "Pode demorar e talvez seja preciso reiniciar no final. Você pode continuar usando o PC enquanto isso. Os termos de licença da Microsoft são aceitos automaticamente.",
                "Instalar", "Cancelar", DlgKind.Question, sel.Select(u => u.Title))) return;
        WuSearchBtn.IsEnabled = WuInstallBtn.IsEnabled = false; WuBusy.Visibility = Visibility.Visible;
        var (ok, fail, reboot) = await Task.Run(() => WithWu(() => WindowsUpdate.Install(sel, m => Dispatcher.Invoke(() => WuStatus.Text = m))));
        WuBusy.Visibility = Visibility.Collapsed; WuSearchBtn.IsEnabled = true;
        WuStatus.Text = $"{ok} instalada(s), {fail} com falha." + (reboot ? " Reinicie o PC para concluir." : "");
        if (reboot && Dialog.Ask("Reiniciar agora?", "Algumas atualizações só terminam depois de reiniciar o computador. Salve seus trabalhos antes.", "Reiniciar", "Depois", DlgKind.Warning))
            Util.Run("shutdown", "/r /t 5");
        else Dialog.Show("Atualizações concluídas", WuStatus.Text, fail == 0 ? DlgKind.Success : DlgKind.Warning);
    }

    async void WgSearch(object s, RoutedEventArgs e)
    {
        WgSearchBtn.IsEnabled = WgInstallBtn.IsEnabled = false;
        WgStatus.Text = "Procurando programas desatualizados...";
        WgList.ItemsSource = null; WgLoader.Visibility = Visibility.Visible;
        try { _wg = await Task.Run(Winget.Outdated); }
        catch (Exception ex) { WgStatus.Text = "Erro ao consultar o winget: " + ex.Message; }
        WgLoader.Visibility = Visibility.Collapsed;
        WgList.ItemsSource = _wg;
        if (_wg.Count == 0 && !WgStatus.Text.StartsWith("Erro")) WgStatus.Text = "Todos os programas estão atualizados!";
        else if (_wg.Count > 0) WgStatus.Text = $"{_wg.Count} programa(s) com versão nova.";
        WgSearchBtn.IsEnabled = true; WgInstallBtn.IsEnabled = _wg.Count > 0;
        WgInstallBtn.Visibility = _wg.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        WgSearchBtn.Content = "Procurar de novo";
    }

    async void WgInstall(object s, RoutedEventArgs e)
    {
        var sel = _wg.Where(u => u.IsChecked).ToList();
        if (sel.Count == 0) return;
        if (!Dialog.Ask($"Atualizar {sel.Count} programa(s)?", "Feche esses programas antes. A atualização é silenciosa e aceita os termos de cada programa.",
                "Atualizar", "Cancelar", DlgKind.Question, sel.Select(u => $"{u.Title}   ({u.Detail})"))) return;
        WgSearchBtn.IsEnabled = WgInstallBtn.IsEnabled = false; WgBusy.Visibility = Visibility.Visible;
        int ok = 0;
        foreach (var it in sel)
        {
            WgStatus.Text = "Atualizando " + it.Title + "...";
            it.Status = "Atualizando...";
            bool r = await Task.Run(() => Winget.Upgrade(it));
            it.Status = r ? "Atualizado" : "Falhou"; if (r) ok++;
        }
        WgStatus.Text = $"{ok} de {sel.Count} atualizado(s).";
        WgBusy.Visibility = Visibility.Collapsed; WgSearchBtn.IsEnabled = true;
        Dialog.Show("Programas atualizados", WgStatus.Text, ok == sel.Count ? DlgKind.Success : DlgKind.Warning);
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
