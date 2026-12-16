using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceProcess;
using Microsoft.Win32;

namespace MuniTools;

public record RegVal(RegistryHive Hive, string Key, string Name, int On);

public class Tweak : Obs
{
    bool _on; string _error;
    public string Name { get; init; }
    public string Desc { get; init; }
    public string Category { get; init; }
    public bool Recommended { get; init; }
    public RegVal[] Regs { get; init; } = Array.Empty<RegVal>();
    public string[] Services { get; init; } = Array.Empty<string>();
    public Func<bool> Check { get; init; }
    public Action DoApply { get; init; }
    public Action DoRevert { get; init; }
    public string Tech { get; init; }
    public string Error { get => _error; set => Set(ref _error, value); }

    public string Details => Tech ?? string.Join("\n",
        Regs.Select(r => $"{(r.Hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM")}\\{r.Key}\\{r.Name} = {r.On}")
            .Concat(Services.Select(s => $"Serviço {s} → Desativado")));

    public bool IsOn
    {
        get => _on;
        set
        {
            if (value == _on) return;
            try { Tweaks.Set(this, value); _on = value; Error = null; }
            catch (Exception ex) { Error = "Não foi possível: " + ex.Message; }
            Raise();
        }
    }
    public void Refresh() { try { _on = Tweaks.IsApplied(this); } catch { } Raise(nameof(IsOn)); }
}

public static class Tweaks
{
    const string CDM = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    static readonly RegistryHive CU = RegistryHive.CurrentUser, LM = RegistryHive.LocalMachine;

    public static List<Tweak> All() => new()
    {
        new() { Category = "Privacidade", Recommended = true, Name = "Desligar telemetria", Desc = "O Windows para de enviar dados de uso para a Microsoft.",
            Regs = new[] { new RegVal(LM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0) }, Services = new[] { "DiagTrack", "dmwappushservice" } },
        new() { Category = "Privacidade", Recommended = true, Name = "Desligar ID de publicidade", Desc = "Apps não usam seu perfil para mostrar anúncios.",
            Regs = new[] { new RegVal(CU, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0) } },
        new() { Category = "Privacidade", Recommended = true, Name = "Tirar anúncios e sugestões do Windows", Desc = "Some a propaganda do menu Iniciar, as dicas e os apps instalados sozinhos.",
            Regs = new[] { new RegVal(CU, CDM, "SystemPaneSuggestionsEnabled", 0), new RegVal(CU, CDM, "SilentInstalledAppsEnabled", 0),
                           new RegVal(CU, CDM, "SubscribedContent-338388Enabled", 0), new RegVal(CU, CDM, "SubscribedContent-338389Enabled", 0),
                           new RegVal(CU, CDM, "SubscribedContent-353694Enabled", 0), new RegVal(CU, CDM, "SoftLandingEnabled", 0) } },
        new() { Category = "Privacidade", Name = "Desligar Copilot", Desc = "Remove o assistente Copilot do Windows.",
            Regs = new[] { new RegVal(CU, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1) } },

        new() { Category = "Desempenho", Recommended = true, Name = "Pesquisa do Iniciar só no PC", Desc = "Tira o Bing da pesquisa. Fica mais rápida.",
            Regs = new[] { new RegVal(CU, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1) } },
        new() { Category = "Desempenho", Recommended = true, Name = "Desligar gravação de jogos em segundo plano", Desc = "O Game DVR grava o tempo todo e rouba FPS.",
            Regs = new[] { new RegVal(CU, @"System\GameConfigStore", "GameDVR_Enabled", 0), new RegVal(LM, @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", 0) } },
        new() { Category = "Desempenho", Name = "Impedir apps da Loja em segundo plano", Desc = "Apps da Microsoft Store não ficam rodando escondidos.",
            Regs = new[] { new RegVal(CU, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1) } },
        new() { Category = "Desempenho", Name = "Desligar indexação da pesquisa", Desc = "Menos uso de disco. A pesquisa de arquivos fica mais lenta.", Services = new[] { "WSearch" } },
        new() { Category = "Desempenho", Name = "Desligar hibernação", Desc = "Libera alguns GB (hiberfil.sys). Desativa a inicialização rápida.",
            Tech = "powercfg /hibernate off  (desfazer: on)",
            Check = () => (int?)Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power")?.GetValue("HibernateEnabled") == 0,
            DoApply = () => Util.Run("powercfg", "/hibernate off"), DoRevert = () => Util.Run("powercfg", "/hibernate on") },
        new() { Category = "Desempenho", Name = "Modo de energia: Alto desempenho", Desc = "Processador mais rápido, porém esquenta e gasta mais energia.",
            Tech = "powercfg /setactive SCHEME_MIN  (desfazer: SCHEME_BALANCED)",
            Check = () => Util.RunOut("powercfg", "/getactivescheme").Contains("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"),
            DoApply = () => Util.Run("powercfg", "/setactive SCHEME_MIN"), DoRevert = () => Util.Run("powercfg", "/setactive SCHEME_BALANCED") },

        new() { Category = "Aparência e uso", Recommended = true, Name = "Mostrar extensão dos arquivos", Desc = "Você vê se é .pdf, .exe etc. Ajuda a evitar vírus disfarçado.",
            Regs = new[] { new RegVal(CU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 0) } },
        new() { Category = "Aparência e uso", Name = "Mostrar arquivos ocultos", Desc = "Mostra pastas escondidas como AppData.",
            Regs = new[] { new RegVal(CU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Hidden", 1) } },
        new() { Category = "Aparência e uso", Name = "Menu de contexto clássico (Win 11)", Desc = "Botão direito mostra todas as opções direto, sem o \"Mostrar mais opções\".",
            Tech = @"HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32 = """"",
            Check = () => Registry.CurrentUser.OpenSubKey(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32") != null,
            DoApply = () => { using var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32"); k.SetValue("", ""); },
            DoRevert = () => Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}", false) },
    };

    static RegistryKey Base(RegistryHive h) => RegistryKey.OpenBaseKey(h, RegistryView.Registry64);

    public static bool IsApplied(Tweak t)
    {
        if (App.Demo) return Demo.TweakOn(t);
        if (t.Check != null) return t.Check();
        bool ok = true;
        foreach (var r in t.Regs)
        {
            using var k = Base(r.Hive).OpenSubKey(r.Key);
            ok &= k?.GetValue(r.Name) is int v && v == r.On;
        }
        foreach (var s in t.Services)
        {
            using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{s}");
            if (k != null) ok &= (int?)k.GetValue("Start") == 4;
        }
        return ok;
    }

    public static void Set(Tweak t, bool on)
    {
        if (t.DoApply != null) { (on ? t.DoApply : t.DoRevert)(); return; }
        foreach (var r in t.Regs)
        {
            using var k = Base(r.Hive).CreateSubKey(r.Key);
            if (on) k.SetValue(r.Name, r.On, RegistryValueKind.DWord);
            else k.DeleteValue(r.Name, false); // volta ao padrão do Windows
        }
        foreach (var s in t.Services)
        {
            using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{s}", true);
            if (k == null) continue;
            if (on)
            {
                if (k.GetValue("MuniToolsOldStart") == null) k.SetValue("MuniToolsOldStart", k.GetValue("Start") ?? 3, RegistryValueKind.DWord);
                k.SetValue("Start", 4, RegistryValueKind.DWord);
                try { using var sc = new ServiceController(s); if (sc.Status == ServiceControllerStatus.Running) sc.Stop(); } catch { }
            }
            else
            {
                k.SetValue("Start", k.GetValue("MuniToolsOldStart") ?? 2, RegistryValueKind.DWord);
                k.DeleteValue("MuniToolsOldStart", false);
                try { using var sc = new ServiceController(s); sc.Start(); } catch { }
            }
        }
    }

    public static int CreateRestorePoint() => Util.Run("powershell", "-NoProfile -Command \"Enable-ComputerRestore -Drive $env:SystemDrive; " +
        "New-ItemProperty -Path 'HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\SystemRestore' -Name SystemRestorePointCreationFrequency -Value 0 -PropertyType DWord -Force | Out-Null; " +
        "Checkpoint-Computer -Description 'MuniTools' -RestorePointType MODIFY_SETTINGS\"");
}

// ---- Programas que iniciam com o Windows (mesmo mecanismo do Gerenciador de Tarefas) ----
public class StartupItem : Obs
{
    bool _enabled;
    public string Name { get; init; }
    public string Command { get; init; }
    public string Location { get; init; }
    public RegistryHive Hive { get; init; }
    public string ApprovedKey { get; init; }
    public string Error { get; set; }

    public bool IsEnabled
    {
        get => _enabled;
        set
        {
            if (value == _enabled) return;
            try
            {
                using var k = RegistryKey.OpenBaseKey(Hive, RegistryView.Registry64).CreateSubKey(ApprovedKey);
                var data = new byte[12];
                data[0] = (byte)(value ? 0x02 : 0x03);
                if (!value) BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(data, 4);
                k.SetValue(Name, data, RegistryValueKind.Binary);
                _enabled = value;
            }
            catch { }
            Raise();
        }
    }

    public void Init(bool enabled) => _enabled = enabled;

    public static List<StartupItem> Load()
    {
        var list = new List<StartupItem>();
        var sources = new[]
        {
            (RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run", "Só para você"),
            (RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Run", "Todos os usuários"),
            (RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32", "Todos os usuários (32 bits)"),
        };
        foreach (var (hive, key, approved, label) in sources)
        {
            using var b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var k = b.OpenSubKey(key);
            if (k == null) continue;
            var ak = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\" + approved;
            using var a = b.OpenSubKey(ak);
            foreach (var name in k.GetValueNames())
            {
                var it = new StartupItem { Name = name, Command = k.GetValue(name)?.ToString(), Location = label, Hive = hive, ApprovedKey = ak };
                it.Init(!(a?.GetValue(name) is byte[] d && d.Length > 0 && (d[0] & 1) == 1));
                list.Add(it);
            }
        }
        return list.OrderBy(x => x.Name).ToList();
    }
}
