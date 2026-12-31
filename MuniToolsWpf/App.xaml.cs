using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace MuniTools;

public interface IReloadable { Task Reload(); }

public partial class App : Application
{
    public static bool SelfTest, Demo;
    /// O programa vai fechar de qualquer jeito (Windows desligando ou reinício pedido): não perguntar nem ir para a bandeja.
    public static bool Ending;
    public static void Quit() { Ending = true; Current.Shutdown(); }
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e) { Ending = true; base.OnSessionEnding(e); }
    protected override void OnExit(ExitEventArgs e) { if (!Demo && !SelfTest && Scans.IsAdmin) WuPolicy.RestorePending(); base.OnExit(e); }
    public static string SelfTestLog => System.IO.Path.Combine(System.AppContext.BaseDirectory, "selftest.log");
    protected override void OnStartup(StartupEventArgs e)
    {
        SelfTest = System.Array.IndexOf(e.Args, "--selftest") >= 0;
        Demo = System.Array.IndexOf(e.Args, "--demo") >= 0; // dados de exemplo, para capturas de tela
        int li = System.Array.IndexOf(e.Args, "--lang");
        L.Init(li >= 0 && li + 1 < e.Args.Length ? e.Args[li + 1] : null);
        L.HookUi();
        DispatcherUnhandledException += (_, a) =>
        {
            if (SelfTest) { System.IO.File.AppendAllText(SelfTestLog, "ERRO: " + a.Exception + "\n"); a.Handled = true; return; }
            Dialog.Show("Algo deu errado", a.Exception.Message, DlgKind.Error); a.Handled = true;
        };
        base.OnStartup(e);
        if (System.Array.IndexOf(e.Args, "--autoclean") >= 0)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            System.Threading.Tasks.Task.Run(Auto.RunAutoClean).ContinueWith(_ => Dispatcher.Invoke(Shutdown));
            return;
        }
        if (System.Array.IndexOf(e.Args, "--uninstall") >= 0)
        {
            if (System.Array.IndexOf(e.Args, "--quiet") >= 0) { SetupWindow.Quiet(); Shutdown(); return; }
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow = new SetupWindow(true); MainWindow.Show(); return;
        }
        if (System.Array.IndexOf(e.Args, "--update") >= 0)
        {
            try { Installer.QuietUpdate(); }
            catch (System.Exception ex) { Dialog.Show("Não foi possível atualizar", ex.Message, DlgKind.Error); }
            Shutdown(); return;
        }
        if (!SelfTest && Installer.IsSetupMode(e.Args))
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow = new SetupWindow(false); MainWindow.Show(); return;
        }
        int ti = System.Array.IndexOf(e.Args, "--tema");
        Theme.Init(ti >= 0 && ti + 1 < e.Args.Length ? e.Args[ti + 1] : null);
        var w = new MainWindow();
        if (System.Array.IndexOf(e.Args, "--tray") >= 0) { w.ShowInTaskbar = false; w.WindowState = WindowState.Minimized; w.Show(); w.Hide(); }
        else w.Show();
    }

    // Botão de ação dos cartões de verificação (template CheckTemplate)
    async void CheckAction(object s, RoutedEventArgs e)
    {
        if (((FrameworkElement)s).Tag is not CheckItem c || c.Action == null) return;
        c.Busy = true; c.Detail = "Executando... isso pode levar alguns minutos.";
        try { await c.Action(); }
        catch (System.Exception ex) { Dialog.Show("Não foi possível", ex.Message, DlgKind.Error); }
        c.Busy = false;
        DependencyObject d = (DependencyObject)s;
        while (d != null && d is not IReloadable) d = VisualTreeHelper.GetParent(d);
        if (d is IReloadable r) await r.Reload();
    }
}
