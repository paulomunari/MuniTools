using System;
using System.Collections.Generic;
using System.Linq;

namespace MuniTools;

public class UpdateItem : Obs
{
    bool _checked = true, _selectable = true, _asking, _rec; string _status, _statusDetail, _tech, _brush = "Accent";
    public string Title { get; init; }
    public string Kind { get; init; }       // Segurança, Driver, Windows, Opcional, Programa
    public string Glyph { get; init; }
    public string SizeText { get; init; }
    public long Size { get; init; }
    string _detail;
    public string Detail { get => _detail ?? VersionText; init => _detail = value; }
    /// Indicado para a maioria: segurança e Windows não opcional; nos programas, os de versão atual conhecida.
    public bool Recommended { get => PackageId == null ? _rec : Current != null && _selectable; init => _rec = value; }
    public bool IsChecked { get => _checked; set => Set(ref _checked, value && _selectable); }
    /// false = só informativo (Scoop) ou já instalado: a caixa some e o item não entra na seleção.
    public bool Selectable { get => _selectable; set { Set(ref _selectable, value); if (!value) IsChecked = false; } }
    public string Status { get => _status; set => Set(ref _status, value); }
    public string StatusDetail { get => _statusDetail; set => Set(ref _statusDetail, value); }
    public string StatusTech { get => _tech; set => Set(ref _tech, value); }
    public System.Windows.Media.Brush StatusBrush => Ui.B(_brush);
    /// good, bad e warn escolhem a cor da situação; as demais ficam na cor de destaque.
    public void SetStatus(string text, string color = "Accent", string detail = null, string tech = null)
    { _brush = color; Raise(nameof(StatusBrush)); StatusTech = tech; StatusDetail = detail; Status = text; }
    internal dynamic Com;                    // IUpdate do Windows Update

    // Programas
    public string PackageId { get; init; }
    public string Source { get; init; }      // winget, msstore, choco, scoop
    public string SourceText { get; init; }
    public string Current { get; init; }     // null = versão atual desconhecida
    public string Available { get; init; }
    public string Command { get; init; }     // para copiar, quando o MuniTools não atualiza sozinho
    public string Extra { get; set; }
    public List<string> Keys { get; } = new();  // identificação em cada fonte, usada nos ignorados
    public List<string> Also { get; } = new();  // pacotes que vão no mesmo comando
    /// Etiqueta ao lado do nome: a fonte, nos programas; o tipo, no Windows Update.
    public string Tag => SourceText ?? Kind;
    public bool CanIgnore => PackageId != null;
    public string OnlyVersionText => $"Só a versão {Available}";
    public bool Asking { get => _asking; set => Set(ref _asking, value); }
    string VersionText => (Current == null ? $"Versão atual desconhecida, nova: {Available}" : $"{Current}  →  {Available}") + (Extra == null ? "" : "  •  " + Extra);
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
            // BrowseOnly = opcional; AutoSelectOnWebSites = o próprio Windows Update marcaria. Nem toda versão responde.
            bool optional = false, auto = true;
            try { optional = (bool)u.BrowseOnly; } catch { }
            try { auto = (bool)u.AutoSelectOnWebSites; } catch { }
            bool rec = !driver && !optional && (sec || auto);
            list.Add(new UpdateItem
            {
                Title = title, Com = u, Recommended = rec, IsChecked = rec,
                Kind = driver ? "Driver" : optional || !rec ? "Opcional" : sec ? "Segurança" : "Windows",
                Glyph = driver ? "\uE964" : sec ? "\uE83D" : "\uE895",
                Size = (long)size, SizeText = size > 0 ? Util.Size((long)size) : "",
                Detail = driver ? "Driver fornecido pelo fabricante via Windows Update" : (string)u.Description
            });
        }
        return list.OrderBy(i => i.Kind == "Segurança" ? 0 : i.Kind == "Windows" ? 1 : i.Kind == "Driver" ? 2 : 3).ToList();
    }

    /// Dados fictícios do modo demonstração.
    public static List<UpdateItem> DemoItems() => new()
    {
        new() { Title = "2026-12 Atualização Cumulativa do Windows 11 (KB5099999)", Kind = "Segurança", Glyph = "\uE83D", Size = 734003200, SizeText = Util.Size(734003200), Recommended = true, Detail = "Corrige problemas de segurança do Windows." },
        new() { Title = "Atualização de Inteligência de Segurança do Microsoft Defender", Kind = "Segurança", Glyph = "\uE83D", Size = 12582912, SizeText = Util.Size(12582912), Recommended = true, Detail = "Definições novas do antivírus do Windows." },
        new() { Title = "Realtek Audio 6.0.9700.1", Kind = "Driver", Glyph = "\uE964", Size = 47185920, SizeText = Util.Size(47185920), IsChecked = false, Detail = "Driver fornecido pelo fabricante via Windows Update" },
        new() { Title = "2026-12 Prévia do .NET Framework (KB5088888)", Kind = "Opcional", Glyph = "\uE895", Size = 73400320, SizeText = Util.Size(73400320), IsChecked = false, Detail = "Prévia das correções do próximo mês." },
    };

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
            it.SetStatus("Baixando...");
            try
            {
                dynamic coll = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl"));
                if (!(bool)it.Com.EulaAccepted) it.Com.AcceptEula();
                coll.Add(it.Com);
                dynamic dl = Session.CreateUpdateDownloader(); dl.Updates = coll; dl.Download();
                progress($"Instalando: {it.Title}");
                it.SetStatus("Instalando...");
                dynamic inst = Session.CreateUpdateInstaller(); inst.Updates = coll;
                dynamic r = inst.Install();
                int code = (int)r.ResultCode;
                bool again = (bool)r.RebootRequired;
                if (code == 2 || code == 3)
                {
                    ok++; it.Selectable = false;
                    if (again) it.SetStatus("Precisa reiniciar", "Warn", "Reinicie o PC para concluir."); else it.SetStatus("Instalado", "Good");
                }
                else
                {
                    fail++; int hr = 0; try { hr = (int)r.GetUpdateResult(0).HResult; } catch { }
                    it.SetStatus("Falhou", "Bad", "O Windows Update não conseguiu instalar. Reinicie o PC e tente de novo.", $"0x{hr:X8}");
                }
                reboot |= again;
            }
            catch (Exception ex) { fail++; it.SetStatus("Falhou", "Bad", ErrorText(ex)); }
        }
        return (ok, fail, reboot);
    }
}
