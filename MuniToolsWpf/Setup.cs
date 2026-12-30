using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static MuniTools.Ui;

namespace MuniTools;

/// Instalador e desinstalador do próprio MuniTools (o mesmo .exe faz tudo).
public static class Installer
{
    public const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MuniTools";
    public static string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
    public static string DefaultDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MuniTools");
    static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "MuniTools.lnk");
    static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "MuniTools.lnk");

    public static bool HasDesktopLink => File.Exists(DesktopLink);

    /// Atualização silenciosa (chamada pelo atualizador do app): instala por cima e reabre.
    public static void QuietUpdate()
    {
        var dir = InstalledDir() ?? DefaultDir;
        Install(dir, HasDesktopLink, (_, _) => { });
        Process.Start(new ProcessStartInfo(Path.Combine(dir, "MuniTools.exe")) { UseShellExecute = true, WorkingDirectory = dir });
    }

    public static bool IsSetupMode(string[] args) =>
        args.Contains("--install") || Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "").Contains("setup", StringComparison.OrdinalIgnoreCase);

    public static string InstalledDir()
    {
        using var k = Registry.LocalMachine.OpenSubKey(UninstallKey);
        return k?.GetValue("InstallLocation") as string;
    }

    static void Shortcut(string link, string target)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell");
        dynamic sh = Activator.CreateInstance(t);
        dynamic s = sh.CreateShortcut(link);
        s.TargetPath = target; s.WorkingDirectory = Path.GetDirectoryName(target); s.IconLocation = target + ",0"; s.Description = "Cuide do seu PC";
        s.Save();
    }

    static void StopRunning(string dir)
    {
        foreach (var p in Process.GetProcessesByName("MuniTools"))
        {
            try { if (p.Id != Environment.ProcessId && string.Equals(Path.GetDirectoryName(p.MainModule?.FileName), dir, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); } }
            catch { }
            finally { p.Dispose(); }
        }
    }

    public static void Install(string dir, bool desktop, Action<string, double> step)
    {
        step("Preparando...", 0.1);
        StopRunning(dir);
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "MuniTools.exe");
        step("Copiando arquivos...", 0.3);
        File.Copy(Environment.ProcessPath!, exe, true);
        step("Criando atalhos...", 0.6);
        Shortcut(StartMenuLink, exe);
        if (desktop) Shortcut(DesktopLink, exe); else if (File.Exists(DesktopLink)) File.Delete(DesktopLink);
        step("Registrando no Windows...", 0.85);
        using (var k = Registry.LocalMachine.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", "MuniTools");
            k.SetValue("DisplayVersion", Version);
            k.SetValue("Publisher", "MuniTools");
            k.SetValue("DisplayIcon", exe + ",0");
            k.SetValue("InstallLocation", dir);
            k.SetValue("UninstallString", $"\"{exe}\" --uninstall");
            k.SetValue("QuietUninstallString", $"\"{exe}\" --uninstall --quiet");
            k.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
            k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        Auto.RefreshPaths();
        step("Pronto!", 1);
    }

    public static void Uninstall(bool removeSettings, Action<string, double> step)
    {
        var dir = InstalledDir() ?? Path.GetDirectoryName(Environment.ProcessPath!)!;
        step("Fechando o MuniTools...", 0.1);
        StopRunning(dir);
        step("Removendo automações...", 0.3);
        Auto.Delete(Auto.CleanTask); Auto.Delete(Auto.StartTask);
        step("Removendo atalhos...", 0.5);
        foreach (var l in new[] { StartMenuLink, DesktopLink }) try { if (File.Exists(l)) File.Delete(l); } catch { }
        step("Removendo registro...", 0.7);
        try { Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false); } catch { }
        if (removeSettings)
            try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MuniTools"), true); } catch { }
        step("Apagando arquivos...", 0.9);
        // o .exe em uso não pode se apagar: um cmd escondido apaga a pasta depois que o programa fechar
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"{dir}\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        step("Desinstalado.", 1);
    }
}

/// Janela do instalador / desinstalador, no mesmo visual do programa.
public class SetupWindow : Window
{
    readonly bool _uninstall;
    readonly ContentControl _page = new();
    string _dir = Installer.InstalledDir() ?? Installer.DefaultDir;

    public SetupWindow(bool uninstall)
    {
        _uninstall = uninstall;
        Title = uninstall ? "Desinstalar MuniTools" : "Instalar MuniTools";
        Width = 620; Height = 440; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Foreground = B("Fg");
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 13.5;
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico")); } catch { }

        var close = new Button { Content = "", FontFamily = (FontFamily)Application.Current.Resources["Icons"], FontSize = 10, Style = S("Ghost"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 10, 0), Padding = new Thickness(10, 8, 10, 8) };
        close.Click += (_, _) => Close();

        var logo = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/logo256.png")), Width = 56, Height = 56 };
        var brand = new TextBlock { FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = B("Fg"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        brand.Inlines.Add(new System.Windows.Documents.Run("Muni")); brand.Inlines.Add(new System.Windows.Documents.Run("Tools") { Foreground = B("Accent") });
        var ver = T("versão " + Installer.Version, "Sub", m: new Thickness(14, 0, 0, 0));
        var head = H(logo, V(brand, ver));

        var body = new Grid { Margin = new Thickness(40, 36, 40, 32) };
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition());
        body.Children.Add(head);
        Grid.SetRow(_page, 1); _page.Margin = new Thickness(0, 28, 0, 0); body.Children.Add(_page);

        var root = new Grid(); root.Children.Add(body); root.Children.Add(close);
        Content = new Border
        {
            Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#20232B"), (Color)ColorConverter.ConvertFromString("#16171C"), 90),
            CornerRadius = new CornerRadius(12), BorderBrush = B("Line"), BorderThickness = new Thickness(1), Child = root
        };
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

        if (uninstall) ConfirmUninstall(); else Welcome();
    }

    static Grid Buttons(params Button[] bs)
    {
        var g = new Grid { VerticalAlignment = VerticalAlignment.Bottom };
        var sp = H(bs); sp.HorizontalAlignment = HorizontalAlignment.Right; g.Children.Add(sp);
        return g;
    }

    DockPanel Layout(UIElement content, Grid buttons)
    {
        var d = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom); d.Children.Add(buttons); d.Children.Add(content);
        return d;
    }

    void Welcome()
    {
        bool update = Installer.InstalledDir() != null;
        var dirText = T(_dir, wrap: false); dirText.VerticalAlignment = VerticalAlignment.Center;
        var change = Btn("Alterar...", (_, _) => { var f = PickFolder("Onde instalar o MuniTools?"); if (f != null) { _dir = Path.Combine(f, "MuniTools"); dirText.Text = _dir; } });
        change.Padding = new Thickness(12, 5, 12, 5);
        var dirRow = new DockPanel { Margin = new Thickness(0, 18, 0, 0) };
        DockPanel.SetDock(change, Dock.Right); dirRow.Children.Add(change);
        dirRow.Children.Add(new Border { Background = B("Bg"), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 8, 0), Child = dirText });
        var desk = new CheckBox { Content = "Criar atalho na Área de Trabalho", IsChecked = true, Margin = new Thickness(0, 16, 0, 0) };
        var run = new CheckBox { Content = "Abrir o MuniTools ao terminar", IsChecked = true, Margin = new Thickness(0, 10, 0, 0) };
        var content = V(
            T(update ? "Atualizar o MuniTools" : "Bem-vindo!", "H1"),
            T(update ? "Uma versão já está instalada. Ela será substituída por esta; suas configurações são mantidas."
                     : "Monitore temperaturas, libere espaço, remova o que pesa e mantenha o PC protegido, tudo num lugar só.", "Sub", 13.5),
            dirRow, desk, run);
        var go = Btn(update ? "Atualizar" : "Instalar", async (_, _) => await DoInstall(desk.IsChecked == true, run.IsChecked == true), true);
        go.Padding = new Thickness(28, 9, 28, 9);
        _page.Content = Layout(content, Buttons(Btn("Cancelar", (_, _) => Close()), go));
    }

    (TextBlock text, ProgressBar bar) ProgressPage(string title)
    {
        var text = T("", "Sub", 13.5, m: new Thickness(0, 14, 0, 0));
        var bar = new ProgressBar { Height = 6, Maximum = 1, Margin = new Thickness(0, 22, 0, 0), Foreground = B("Accent"), Background = B("Line"), BorderThickness = new Thickness(0) };
        _page.Content = V(T(title, "H1"), bar, text);
        return (text, bar);
    }

    async Task<bool> Run(Action<Action<string, double>> work, TextBlock text, ProgressBar bar)
    {
        try
        {
            await Task.Run(() => work((msg, p) => Dispatcher.Invoke(() => { text.Text = msg; bar.Value = p; })));
            await Task.Delay(400);
            return true;
        }
        catch (Exception ex) { Dispatcher.Invoke(() => Done("Algo deu errado", ex.Message, false, null)); return false; }
    }

    async Task DoInstall(bool desktop, bool run)
    {
        var (text, bar) = ProgressPage("Instalando...");
        var dir = _dir;
        if (!await Run(step => Installer.Install(dir, desktop, step), text, bar)) return;
        var exe = Path.Combine(dir, "MuniTools.exe");
        Done("Tudo pronto!", "O MuniTools foi instalado. Ele está no menu Iniciar" + (desktop ? " e na Área de Trabalho." : "."), true,
            run ? () => Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }) : null);
    }

    void ConfirmUninstall()
    {
        var keep = new CheckBox { Content = "Apagar também minhas configurações", IsChecked = false, Margin = new Thickness(0, 18, 0, 0) };
        var content = V(T("Desinstalar o MuniTools?", "H1"),
            T("O programa, os atalhos e as automações (limpeza semanal e início com o Windows) serão removidos. Ajustes que você aplicou no Windows continuam como estão; para desfazê-los, use a tela Otimizar antes de desinstalar.", "Sub", 13.5),
            keep);
        var go = Btn("Desinstalar", async (_, _) =>
        {
            var (text, bar) = ProgressPage("Desinstalando...");
            bool rm = keep.IsChecked == true;
            if (!await Run(step => Installer.Uninstall(rm, step), text, bar)) return;
            Done("Desinstalado", "O MuniTools foi removido do seu PC. Obrigado por usar!", true, null);
        }, true);
        go.Padding = new Thickness(24, 9, 24, 9); go.Background = B("Bad");
        _page.Content = Layout(content, Buttons(Btn("Cancelar", (_, _) => Close()), go));
    }

    void Done(string title, string msg, bool ok, Action after)
    {
        var icon = Icon(ok ? "" : "", 30, ok ? "Good" : "Bad");
        var circle = new Grid { Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14) };
        circle.Children.Add(new System.Windows.Shapes.Ellipse { Fill = B(ok ? "Good" : "Bad"), Opacity = 0.16 });
        icon.HorizontalAlignment = HorizontalAlignment.Center; circle.Children.Add(icon);
        var fin = Btn("Concluir", (_, _) => { after?.Invoke(); Close(); }, true); fin.Padding = new Thickness(28, 9, 28, 9);
        _page.Content = Layout(V(circle, T(title, "H1"), T(msg, "Sub", 13.5)), Buttons(fin));
    }

    /// Desinstalação silenciosa (para ferramentas de gerenciamento).
    public static void Quiet() => Installer.Uninstall(false, (_, _) => { });
}
