using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
namespace MuniTools.Pages;
public partial class NetPage : UserControl
{
    public NetPage() { InitializeComponent();
        ((StackPanel)((ScrollViewer)Content).Content).Children.Add(NetAdvanced.Build()); Loaded += (_, _) =>
        {
            Adapters.ItemsSource = Net.Adapters();
            if (App.Demo)
            {
                SpeedText.Text = "512 Mbps"; UpText.Text = "248 Mbps";
                SpeedSub.Text = "Excelente para tudo, inclusive vídeos 4K e jogos.";
                Ping(null, null);
            }
        }; }

    async void Speed(object s, RoutedEventArgs e)
    {
        SpeedBtn.IsEnabled = false; UpText.Text = "—";
        try
        {
            SpeedSub.Text = "Medindo download...";
            double down = await Net.DownloadMbps(v => Dispatcher.Invoke(() => SpeedText.Text = $"{v:0} Mbps"));
            SpeedText.Text = $"{down:0} Mbps";
            SpeedSub.Text = "Medindo upload...";
            double up = await Net.UploadMbps(v => Dispatcher.Invoke(() => UpText.Text = $"{v:0} Mbps"));
            UpText.Text = $"{up:0} Mbps";
            SpeedSub.Text = down >= 100 ? "Excelente para tudo, inclusive vídeos 4K e jogos." : down >= 25 ? "Bom para vídeos em HD e chamadas." : down >= 5 ? "Dá para navegar, mas vídeos podem travar." : "Muito lenta. Verifique o Wi-Fi ou fale com sua operadora.";
        }
        catch (Exception ex) { SpeedSub.Text = "Falhou: " + ex.Message; }
        SpeedBtn.IsEnabled = true;
    }

    async void Ping(object s, RoutedEventArgs e)
    {
        PingBtn.IsEnabled = false; PingBtn.Content = "Testando...";
        Pings.ItemsSource = await Net.PingAll();
        PingBtn.IsEnabled = true; PingBtn.Content = "Testar de novo";
    }

    async Task SetDns(object s, string[] servers, string label)
    {
        if (((FrameworkElement)s).Tag is not Adapter a) return;
        int r = await Task.Run(() => Net.SetDns(a.Name, servers));
        Adapters.ItemsSource = Net.Adapters();
        if (r == 0) Dialog.Show("DNS alterado", $"{a.Name} agora usa: {label}.", DlgKind.Success);
        else Dialog.Show("Não foi possível alterar", "O Windows recusou a mudança nesse adaptador.", DlgKind.Error);
    }
    async void DnsCloudflare(object s, RoutedEventArgs e) => await SetDns(s, new[] { "1.1.1.1", "1.0.0.1" }, "Cloudflare (1.1.1.1)");
    async void DnsGoogle(object s, RoutedEventArgs e) => await SetDns(s, new[] { "8.8.8.8", "8.8.4.4" }, "Google (8.8.8.8)");
    async void DnsSafe(object s, RoutedEventArgs e) => await SetDns(s, new[] { "1.1.1.2", "1.0.0.2" }, "Cloudflare com bloqueio de sites perigosos");
    async void DnsAuto(object s, RoutedEventArgs e) => await SetDns(s, null, "o DNS automático da sua operadora");

    async void QuickFix(object s, RoutedEventArgs e)
    {
        await Task.Run(Net.FlushDns);
        Dialog.Show("Reparo rápido feito", "O cache de DNS foi limpo. Tente abrir o site de novo.", DlgKind.Success);
    }
    async void FullFix(object s, RoutedEventArgs e)
    {
        if (!Dialog.Ask("Reparo completo da rede?", "Isso redefine as configurações de rede do Windows. Será preciso reiniciar o PC no final. Configurações de VPN ou proxy podem precisar ser refeitas.",
                "Reparar", "Cancelar", DlgKind.Warning)) return;
        await Task.Run(Net.FullReset);
        if (Dialog.Ask("Reparo concluído", "Reinicie o computador para terminar.", "Reiniciar agora", "Depois", DlgKind.Success)) Util.Run("shutdown", "/r /t 5");
    }
}
