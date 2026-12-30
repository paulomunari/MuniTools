using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MuniTools;

/// Driver de sensores PawnIO (instalador oficial assinado, embutido no MuniTools).
public static class Driver
{
    public static bool Installed()
    {
        using var s = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
        using var u = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
        return s != null || u != null;
    }

    public static Task<int> Install() => Task.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "MuniTools");
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "PawnIO_setup.exe");
        using (var res = Assembly.GetExecutingAssembly().GetManifestResourceStream("PawnIO_setup.exe"))
        using (var f = File.Create(exe)) res.CopyTo(f);
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, "-install -silent") { UseShellExecute = false, CreateNoWindow = true });
            p.WaitForExit();
            return p.ExitCode;
        }
        finally { try { File.Delete(exe); } catch { } }
    });

    public static void RestartApp()
    {
        if (Work.Blocked()) return;
        Process.Start(new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = true });
        App.Quit();
    }
}
