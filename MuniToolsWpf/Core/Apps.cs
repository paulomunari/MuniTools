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
    ImageSource _icon; bool _iconLoaded;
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

public static class Apps
{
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
        return found.Select(f => f.TrimEnd('\\')).Where(f => !protectedDirs.Contains(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static void ToRecycleBin(string dir) =>
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(dir, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
}
