using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace MuniTools;

public class AppItem : Obs
{
    ImageSource _icon; bool _iconLoaded, _sel;
    public string Name { get; init; }
    public string Publisher { get; init; }
    public string Version { get; init; }
    public long Size { get; init; }
    public string SizeText => Size > 0 ? Util.Size(Size) : "";
    public DateTime? Installed { get; init; }
    public string InstalledText => Installed?.ToString("dd/MM/yyyy") ?? "";
    public string Uninstall { get; init; }
    public string QuietUninstall { get; init; }
    public string Location { get; init; }
    public string IconPath { get; init; }
    public string RegPath { get; init; }
    public RegistryHive Hive { get; init; }
    public RegistryView View { get; init; }
    public bool Selected { get => _sel; set => Set(ref _sel, value); }
    public string Key => $"{Hive}|{View}|{RegPath}|{Name}";
    public string SubLine => string.Join("   •   ", new[] { Publisher, Version, InstalledText }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public string Tech => $"Desinstalar: {Uninstall}\nPasta: {(string.IsNullOrEmpty(Location) ? "—" : Location)}\nRegistro: {(Hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM")}\\{RegPath}";

    public ImageSource Icon
    {
        get
        {
            if (_iconLoaded) return _icon;
            _iconLoaded = true;
            try
            {
                var p = IconPath?.Trim();
                if (string.IsNullOrEmpty(p)) return null;
                p = Regex.Replace(p, @",\s*-?\d+$", "").Trim('"');
                if (!File.Exists(p)) return null;
                using var ico = System.Drawing.Icon.ExtractAssociatedIcon(p);
                _icon = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                _icon.Freeze();
            }
            catch { }
            return _icon;
        }
    }

    public bool StillInstalled()
    {
        using var b = RegistryKey.OpenBaseKey(Hive, View);
        using var k = b.OpenSubKey(RegPath);
        return k != null;
    }
}

public enum UninstallState { Removed, StillInstalled, Failed, NotStarted }
public record UninstallResult(AppItem App, UninstallState State, string Error, List<string> Left);

public static class Apps
{
    /// Desinstala um por vez. stop só é consultado entre um programa e outro, e as sobras só são procuradas se o programa saiu mesmo.
    public static List<UninstallResult> RunMany(IReadOnlyList<AppItem> apps, Action<AppItem> run, Func<AppItem, bool> still,
        Func<AppItem, List<string>> leftovers, Func<bool> stop, Action<int> progress)
    {
        var done = new List<UninstallResult>(); var none = new List<string>();
        for (int i = 0; i < apps.Count; i++)
        {
            var a = apps[i];
            if (stop()) { done.Add(new(a, UninstallState.NotStarted, null, none)); continue; }
            progress(i);
            try
            {
                if (still(a)) run(a); // pode já ter saído junto com o anterior
                if (still(a)) { done.Add(new(a, UninstallState.StillInstalled, null, none)); continue; }
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { done.Add(new(a, UninstallState.StillInstalled, null, none)); continue; } // cancelado pelo usuário
            catch (Exception ex) { done.Add(new(a, UninstallState.Failed, ex.Message, none)); continue; }
            List<string> left; try { left = leftovers(a); } catch { left = none; }
            done.Add(new(a, UninstallState.Removed, null, left));
        }
        return done;
    }

    public static List<AppItem> Load()
    {
        var list = new List<AppItem>();
        var src = new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Registry64)
        };
        const string root = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (var (hive, view) in src)
        {
            using var b = RegistryKey.OpenBaseKey(hive, view);
            using var r = b.OpenSubKey(root);
            if (r == null) continue;
            foreach (var sub in r.GetSubKeyNames())
            {
                try
                {
                    using var k = r.OpenSubKey(sub);
                    var name = k?.GetValue("DisplayName") as string;
                    var un = k?.GetValue("UninstallString") as string;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(un)) continue;
                    if (k.GetValue("SystemComponent") is int sc && sc == 1) continue;
                    if (k.GetValue("ParentKeyName") != null) continue; // atualizações/componentes filhos
                    DateTime? dt = null;
                    if (k.GetValue("InstallDate") is string d && DateTime.TryParseExact(d, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var dd)) dt = dd;
                    long size = k.GetValue("EstimatedSize") is int es ? es * 1024L : 0;
                    list.Add(new AppItem
                    {
                        Name = name.Trim(), Publisher = (k.GetValue("Publisher") as string)?.Trim(), Version = k.GetValue("DisplayVersion") as string,
                        Size = size, Installed = dt, Uninstall = un, QuietUninstall = k.GetValue("QuietUninstallString") as string,
                        Location = k.GetValue("InstallLocation") as string, IconPath = k.GetValue("DisplayIcon") as string,
                        RegPath = root + "\\" + sub, Hive = hive, View = view
                    });
                }
                catch { }
            }
        }
        return list.GroupBy(a => (a.Name, a.Version)).Select(g => g.First()).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// Executa o desinstalador do próprio programa e espera terminar.
    public static void RunUninstaller(AppItem a)
    {
        string cmd = a.Uninstall.Trim(), exe, args;
        var msi = Regex.Match(cmd, @"msiexec(\.exe)?\s.*?(\{[0-9A-Fa-f\-]+\})", RegexOptions.IgnoreCase);
        if (msi.Success) { exe = "msiexec.exe"; args = "/x " + msi.Groups[2].Value; }
        else if (cmd.StartsWith('"')) { int e = cmd.IndexOf('"', 1); exe = cmd[1..e]; args = cmd[(e + 1)..].Trim(); }
        else
        {
            int e = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (e > 0) { exe = cmd[..(e + 4)]; args = cmd[(e + 4)..].Trim(); } else { exe = "cmd.exe"; args = "/c " + cmd; }
        }
        var started = DateTime.Now.AddSeconds(-2);
        using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });
        p?.WaitForExit();
        // Muitos desinstaladores (Inno, NSIS, InstallShield) se copiam para a pasta temporária e fecham na hora;
        // espera essas cópias terminarem (até 30 min) antes de continuar.
        var tmp = Path.GetTempPath();
        var deadline = DateTime.Now.AddMinutes(30);
        while (DateTime.Now < deadline)
        {
            bool any = false;
            foreach (var pr in Process.GetProcesses())
            {
                try
                {
                    if (pr.StartTime < started) continue;
                    var n = pr.ProcessName.ToLowerInvariant();
                    string path = null; try { path = pr.MainModule?.FileName; } catch { }
                    if (n.StartsWith("unins") || n.Contains("uninst") || n.StartsWith("au_") || n.StartsWith("_iu")
                        || (path != null && path.StartsWith(tmp, StringComparison.OrdinalIgnoreCase) && n != "conhost"))
                    { any = true; break; }
                }
                catch { }
                finally { pr.Dispose(); }
            }
            if (!any) break;
            System.Threading.Thread.Sleep(1000);
        }
        System.Threading.Thread.Sleep(1500);
        // Alguns desinstaladores abrem um processo filho e fecham; espera um pouco por ele
        for (int i = 0; i < 60 && a.StillInstalled() && Process.GetProcesses().Any(x => SafeName(x).StartsWith("Un", StringComparison.OrdinalIgnoreCase) || SafeName(x).StartsWith("Au_")); i++)
            System.Threading.Thread.Sleep(1000);
    }

    static string SafeName(Process p) { try { return p.ProcessName; } catch { return ""; } }

    /// Pastas que provavelmente sobraram do programa.
    public static List<string> Leftovers(AppItem a)
    {
        var found = new List<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { a.Name };
        var noVer = Regex.Replace(a.Name, @"[\s\-_]*v?\d+(\.\d+)+.*$", "").Trim();
        if (noVer.Length >= 3) names.Add(noVer);
        var bases = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        };
        if (!string.IsNullOrWhiteSpace(a.Location) && Directory.Exists(a.Location.Trim('"')) && a.Location.Trim('"').Length > 10)
            found.Add(a.Location.Trim('"').TrimEnd('\\'));
        foreach (var b in bases.Distinct())
            foreach (var n in names)
            {
                var p = Path.Combine(b, n);
                if (Directory.Exists(p)) found.Add(p);
                if (!string.IsNullOrWhiteSpace(a.Publisher))
                {
                    var pp = Path.Combine(b, a.Publisher, n);
                    if (Directory.Exists(pp)) found.Add(pp);
                }
            }
        // Nunca sugerir pastas raiz do sistema
        var protectedDirs = bases.Select(x => x.TrimEnd('\\')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // nem pastas onde outro programa continua instalado
        var inUse = Load().Where(x => x.Key != a.Key && !string.IsNullOrWhiteSpace(x.Location)).Select(x => x.Location.Trim().Trim('"')).ToList();
        return found.Select(Full).Where(f => f != null && !protectedDirs.Contains(f) && !IsShared(f) && !HoldsAny(f, inUse)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    static string Full(string d) { try { return Path.GetFullPath(d).TrimEnd('\\'); } catch { return null; } }

    /// Pastas do Windows e da pessoa, que nunca são sobra de um programa: alguns instaladores anotam Documentos ou System32 como a pasta deles.
    public static bool IsShared(string dir)
    {
        static string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var profile = F(Environment.SpecialFolder.UserProfile);
        var known = Enum.GetValues<Environment.SpecialFolder>().Distinct().Select(F)
            .Concat(new[] { "Downloads", "Saved Games", "Contacts", "Links", "Searches", "3D Objects", "OneDrive", @"AppData\LocalLow", @"AppData\Local\Temp", @"AppData\Local\Packages", @"AppData\Local\Programs", @"AppData\Local\Microsoft", @"AppData\Roaming\Microsoft" }.Select(x => Path.Combine(profile, x)))
            .Concat(new[] { Path.Combine(F(Environment.SpecialFolder.CommonApplicationData), "Microsoft"), Path.Combine(F(Environment.SpecialFolder.ProgramFiles), "WindowsApps"), Path.GetTempPath() })
            .Where(x => !string.IsNullOrEmpty(x));
        // nada de dentro do Windows ou dos arquivos comuns; das outras, só a própria pasta ou uma que a contenha
        var whole = new[] { F(Environment.SpecialFolder.Windows), F(Environment.SpecialFolder.CommonProgramFiles), F(Environment.SpecialFolder.CommonProgramFilesX86) }.Where(x => x.Length > 0);
        return dir.Length <= 3 || HoldsAny(dir, known) || whole.Any(w => HoldsAny(w, new[] { dir }));
    }

    /// A pasta é, ou contém, alguma das outras?
    public static bool HoldsAny(string dir, IEnumerable<string> others) =>
        others.Any(o => (o.Replace('/', '\\').TrimEnd('\\') + "\\").StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

    public static void ToRecycleBin(string dir) =>
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(dir, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
}
