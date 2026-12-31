using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MuniTools;

public class UpdateItem : Obs
{
    bool _checked = true; string _status;
    public string Title { get; init; }
    public string Kind { get; init; }       // Segurança, Driver, Windows, Programa
    public string Glyph { get; init; }
    public string SizeText { get; init; }
    public string Detail { get; init; }
    public bool IsChecked { get => _checked; set => Set(ref _checked, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
    internal dynamic Com;                    // IUpdate do Windows Update
    internal string WingetId;
}

/// Windows Update (inclui drivers) pela API oficial do Windows (WUA).
/// Se o usuário desativou o Windows Update, liga só durante a operação e restaura depois.
public static class WindowsUpdate
{
    static dynamic _session;
    static dynamic Session => _session ??= Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session"));

    static readonly string[] Svcs = { "wuauserv", "BITS", "UsoSvc", "cryptsvc" };
    const string Pol = WuPolicy.Pol;

    /// Política que proíbe falar com os servidores da Microsoft. O Unblock a suspende durante a operação.
    public static bool Offline() { using var p = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(Pol); return p?.GetValue("DoNotConnectToWindowsUpdateInternetLocations") is int v && v == 1; }

    /// Explica o que está bloqueando o Windows Update (vazio = nada).
    public static List<string> Blockers()
    {
        var list = new List<string>();
        foreach (var s in Svcs)
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{s}");
            if (k?.GetValue("Start") is int v && v == 4) list.Add($"Serviço {s} está desativado");
        }
        using (var p = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(Pol))
        {
            if (p?.GetValue("DisableWindowsUpdateAccess") is int d && d == 1) list.Add("Política bloqueia o acesso ao Windows Update");
            if (p?.GetValue("WUServer") is string w && w.Length > 0) list.Add($"Aponta para servidor próprio (WSUS): {w}");
            if (Offline()) list.Add("Política impede a conexão com os servidores da Microsoft");
            using var au = p?.OpenSubKey("AU");
            if (au?.GetValue("NoAutoUpdate") is int n && n == 1) list.Add("Atualização automática desligada por política");
            if (au?.GetValue("UseWUServer") is int u && u == 1 && !list.Any(x => x.StartsWith("Aponta"))) list.Add("Usa servidor WSUS");
        }
        return list;
    }

    /// Guarda o estado atual, libera o Windows Update e devolve uma ação que restaura tudo como estava.
    public static Action Unblock()
    {
        var restore = new List<Action>();
        // o serviço lê as políticas ao iniciar: precisa parar depois de suspender e depois de religar
        try
        {
            if (!WuPolicy.Managed() && WuPolicy.Suspend(Microsoft.Win32.Registry.LocalMachine))
            {
                StopService("wuauserv");
                restore.Add(() => { WuPolicy.RestorePending(); StopService("wuauserv"); });
            }
        }
        catch { WuPolicy.RestorePending(); }
        foreach (var s in Svcs)
        {
            try
            {
                using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{s}", true);
                if (k?.GetValue("Start") is int v && v == 4)
                {
                    k.SetValue("Start", 3, Microsoft.Win32.RegistryValueKind.DWord);
                    var name = s;
                    restore.Add(() =>
                    {
                        try { using var sc = new System.ServiceProcess.ServiceController(name); if (sc.Status != System.ServiceProcess.ServiceControllerStatus.Stopped) sc.Stop(); } catch { }
                        using var r = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{name}", true);
                        r?.SetValue("Start", 4, Microsoft.Win32.RegistryValueKind.DWord);
                    });
                }
                using var sc2 = new System.ServiceProcess.ServiceController(s);
                if (sc2.Status == System.ServiceProcess.ServiceControllerStatus.Stopped) { sc2.Start(); sc2.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(20)); }
            }
            catch { }
        }
        return () => { foreach (var r in restore) { try { r(); } catch { } } };
    }

    /// A recusa por política pode vir de uma leitura antiga do serviço: suspende de novo, reinicia o serviço e abre outra sessão.
    public static void Retry()
    {
        WuPolicy.Suspend(Microsoft.Win32.Registry.LocalMachine);
        StopService("wuauserv"); _session = null; System.Threading.Thread.Sleep(2000);
    }

    static void StopService(string name)
    {
        try
        {
            using var sc = new System.ServiceProcess.ServiceController(name);
            if (sc.Status == System.ServiceProcess.ServiceControllerStatus.Stopped) return;
            sc.Stop(); sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
        }
        catch { }
    }

    public static List<UpdateItem> Search()
    {
        Session.ClientApplicationID = "MuniTools";
        dynamic searcher = Session.CreateUpdateSearcher();
        // 2 = buscar direto nos servidores da Microsoft (ignora WSUS falso/bloqueadores)
        try { searcher.ServerSelection = 2; } catch { }
        searcher.Online = true;
        dynamic result = searcher.Search("IsInstalled=0 and IsHidden=0");
        var list = new List<UpdateItem>();
        foreach (dynamic u in result.Updates)
        {
            bool driver = (int)u.Type == 2;
            string sev = u.MsrcSeverity as string;
            string title = u.Title;
            bool sec = !string.IsNullOrEmpty(sev) || title.Contains("Segurança", StringComparison.OrdinalIgnoreCase) || title.Contains("Security", StringComparison.OrdinalIgnoreCase) || title.Contains("Seguridad", StringComparison.OrdinalIgnoreCase)
                       || title.Contains("Defender", StringComparison.OrdinalIgnoreCase) || title.Contains("KB2267602");
            decimal size = 0; try { size = (decimal)u.MaxDownloadSize; } catch { }
            list.Add(new UpdateItem
            {
                Title = title, Com = u,
                Kind = driver ? "Driver" : sec ? "Segurança" : "Windows",
                Glyph = driver ? "\uE964" : sec ? "\uE83D" : "\uE895",
                SizeText = size > 0 ? Util.Size((long)size) : "",
                Detail = driver ? "Driver fornecido pelo fabricante via Windows Update" : (string)u.Description
            });
        }
        return list.OrderBy(i => i.Kind == "Segurança" ? 0 : i.Kind == "Windows" ? 1 : 2).ToList();
    }

    public static string ErrorText(Exception ex)
    {
        var hr = (uint)ex.HResult;
        return hr switch
        {
            0x80072EE6 or 0x80072EE7 or 0x80072EFD or 0x80072EFE or 0x80072F8F => "Sem conexão com os servidores da Microsoft (internet, proxy, data/hora errada ou bloqueio de DNS/hosts).",
            0x8024402C => "Não conseguiu encontrar o servidor de atualizações (verifique proxy/DNS).",
            0x80070422 => "O serviço Windows Update está desativado.",
            0x8024500C => "Uma política deste PC impede a conexão com os servidores do Windows Update.",
            0x8024001E => "O Windows Update foi interrompido. Tente de novo.",
            _ => ex.Message
        } + $"  (código 0x{hr:X8})";
    }

    /// Baixa e instala; retorna (sucesso, falhas, precisa reiniciar).
    public static (int ok, int fail, bool reboot) Install(IList<UpdateItem> items, Action<string> progress)
    {
        int ok = 0, fail = 0; bool reboot = false;
        foreach (var it in items)
        {
            progress($"Baixando: {it.Title}");
            it.Status = "Baixando...";
            try
            {
                dynamic coll = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl"));
                if (!(bool)it.Com.EulaAccepted) it.Com.AcceptEula();
                coll.Add(it.Com);
                dynamic dl = Session.CreateUpdateDownloader(); dl.Updates = coll; dl.Download();
                progress($"Instalando: {it.Title}");
                it.Status = "Instalando...";
                dynamic inst = Session.CreateUpdateInstaller(); inst.Updates = coll;
                dynamic r = inst.Install();
                int code = (int)r.ResultCode;
                if (code == 2 || code == 3) { ok++; it.Status = "Instalado"; } else { fail++; it.Status = "Falhou"; }
                reboot |= (bool)r.RebootRequired;
            }
            catch (Exception ex) { fail++; it.Status = "Falhou: " + ErrorText(ex); }
        }
        return (ok, fail, reboot);
    }
}

/// Atualização de programas pelo winget (gerenciador oficial da Microsoft).
public static class Winget
{
    public static string Path
    {
        get
        {
            var p = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe");
            if (File.Exists(p)) return p;
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try { var c = System.IO.Path.Combine(dir, "winget.exe"); if (File.Exists(c)) return c; } catch { }
            }
            return null;
        }
    }
    public static bool Available => Path != null;

    static string Run(string args, int timeoutMs = 180000)
    {
        var psi = new ProcessStartInfo(Path, args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        using var p = Process.Start(psi);
        var outTask = p.StandardOutput.ReadToEndAsync();
        p.WaitForExit(timeoutMs);
        return outTask.Result;
    }

    public static List<UpdateItem> Outdated()
    {
        var text = Run("upgrade --include-unknown --accept-source-agreements --disable-interactivity");
        var lines = text.Replace("\r\n", "\n").Split('\n').Select(l => l.Contains('\r') ? l[(l.LastIndexOf('\r') + 1)..] : l).ToList();
        int sep = lines.FindIndex(l => l.StartsWith("---"));
        var list = new List<UpdateItem>();
        if (sep < 1) return list;
        var header = lines[sep - 1];
        var starts = Regex.Matches(header, @"\S+").Select(m => m.Index).ToList();
        if (starts.Count < 4) return list;
        for (int i = sep + 1; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.Length < starts[3] || !char.IsWhiteSpace(l[starts[1] - 1])) break;
            string Col(int c) => c + 1 < starts.Count ? Sub(l, starts[c], starts[c + 1]) : Sub(l, starts[c], l.Length);
            var name = Col(0); var id = Col(1); var ver = Col(2); var avail = Col(3);
            if (string.IsNullOrWhiteSpace(id) || id.Contains(' ')) continue;
            list.Add(new UpdateItem { Title = name, WingetId = id, Kind = "Programa", Glyph = "", Detail = $"{ver}  →  {avail}", SizeText = "" });
        }
        return list;
    }

    static string Sub(string s, int a, int b) => a >= s.Length ? "" : s.Substring(a, Math.Min(b, s.Length) - a).Trim();

    public static bool Upgrade(UpdateItem it)
    {
        var o = Run($"upgrade --id \"{it.WingetId}\" -e --silent --accept-source-agreements --accept-package-agreements --disable-interactivity", 900000);
        return o.Contains("êxito") || o.Contains("Successfully") || o.Contains("sucesso", StringComparison.OrdinalIgnoreCase);
    }

    public static void OpenStoreForWinget() => Util.OpenUrl("ms-windows-store://pdp/?productid=9NBLGGH4NNS1");

    public static bool StoreAvailable()
    {
        try { return Util.RunOut("powershell", "-NoProfile -Command \"(Get-AppxPackage Microsoft.WindowsStore).Name\"").Contains("WindowsStore"); }
        catch { return false; }
    }

    /// Instala o winget direto dos pacotes oficiais da Microsoft no GitHub (funciona sem Store, ex.: LTSC).
    public static (bool ok, string log) InstallWithoutStore()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MuniTools-winget");
        var ps = $@"
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
New-Item -ItemType Directory -Force -Path '{dir}' | Out-Null
Set-Location '{dir}'
Invoke-WebRequest 'https://aka.ms/Microsoft.VCLibs.x64.14.00.Desktop.appx' -OutFile vclibs.appx
Invoke-WebRequest 'https://github.com/microsoft/microsoft-ui-xaml/releases/download/v2.8.6/Microsoft.UI.Xaml.2.8.x64.appx' -OutFile xaml.appx
Invoke-WebRequest 'https://aka.ms/getwinget' -OutFile winget.msixbundle
try {{ Add-AppxPackage vclibs.appx }} catch {{ Write-Output ('VCLibs: ' + $_.Exception.Message) }}
try {{ Add-AppxPackage xaml.appx }} catch {{ Write-Output ('UI.Xaml: ' + $_.Exception.Message) }}
Add-AppxPackage winget.msixbundle
Write-Output 'WINGET_OK'
";
        var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MuniTools-winget.ps1");
        File.WriteAllText(file, ps, Encoding.UTF8);
        var outp = Util.RunOut("powershell", $"-NoProfile -ExecutionPolicy Bypass -File \"{file}\"");
        try { File.Delete(file); Directory.Delete(dir, true); } catch { }
        return (outp.Contains("WINGET_OK") || Available, outp);
    }
}
