using System.Windows;
using System.Windows.Controls;

namespace MuniTools.Pages;

public partial class HomePage : UserControl
{
    public HomePage() { InitializeComponent();
        if (AppSettings.I.BoostDone) BoostBanner.Visibility = Visibility.Collapsed; DataContext = SensorService.I; }

    async void InstallDriver(object s, RoutedEventArgs e)
    {
        if (!Dialog.Ask("Ativar sensores",
                "Vou instalar o driver PawnIO, que vem junto com o MuniTools. Ele permite ler a temperatura do processador e a velocidade das ventoinhas.",
                "Instalar", "Agora não", DlgKind.Question,
                new[] { "Gratuito e de código aberto", "Assinado digitalmente pelo autor (namazso)", "Pode ser removido em Configurações > Aplicativos" })) return;

        int code = await Dialog.Progress("Instalando driver...", "Aguarde alguns segundos.", Driver.Install,
            c => c == 0 || Driver.Installed()
                ? ("Driver instalado!", "O MuniTools vai reiniciar para começar a ler os sensores.", DlgKind.Success)
                : ("Não foi possível instalar", $"O instalador retornou o código {c}. Tente reiniciar o PC e clicar de novo.", DlgKind.Error));
        if (code == 0 || Driver.Installed()) Driver.RestartApp();
    }
    void DriverSite(object s, RoutedEventArgs e) => Util.OpenUrl("https://pawnio.eu");
    void QuickClean(object s, RoutedEventArgs e) => MainWindow.Instance.Page<CleanPage>("clean").AnalyzeNow();
    void QuickDisk(object s, RoutedEventArgs e) => MainWindow.Instance.Navigate("disk");
    void QuickTweaks(object s, RoutedEventArgs e) => MainWindow.Instance.Navigate("tweaks");
    void QuickSecurity(object s, RoutedEventArgs e) => MainWindow.Instance.Navigate("security");
    void QuickUpdates(object s, RoutedEventArgs e) => MainWindow.Instance.Navigate("updates");
    void QuickStartup(object s, RoutedEventArgs e) => MainWindow.Instance.Navigate("startup");
    void OpenData(object s, RoutedEventArgs e) => MainWindow.Instance.OpenHelp(AboutPage.Data);
    void OpenBoost(object s, RoutedEventArgs e) => MainWindow.Instance.Navigate("boost");
}
