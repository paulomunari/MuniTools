using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MuniTools;

public static class Security
{
    static object Reg(string key, string name) { try { return Registry.LocalMachine.OpenSubKey(key)?.GetValue(name); } catch { return null; } }
    /// Roda o Defender e avisa se ele não terminou bem (código diferente de 0).
    static Task Defender(string args, string error) => Task.Run(() => { using var work = Work.Begin(); if (Util.Run(Scans.MpCmd() ?? throw new Exception(error), args) != 0) throw new Exception(error); });

    public static List<CheckItem> Run()
    {
        if (App.Demo) return Demo.Security();
        var list = new List<CheckItem>();

        // ---- Antivírus ----
        string otherAv = null; bool otherOn = false;
        try
        {
            using var s = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct");
            foreach (ManagementObject o in s.Get())
            {
                var n = o["displayName"]?.ToString();
                if (n == null || n.Contains("Defender", StringComparison.OrdinalIgnoreCase)) continue;
                int st = Convert.ToInt32(o["productState"]);
                otherAv = n; otherOn |= ((st >> 12) & 0xF) == 1;
            }
        }
        catch { }

        bool? rt = null, avOn = null; uint sigAge = 0, scanAge = uint.MaxValue;
        try
        {
            using var s = new ManagementObjectSearcher(@"root\Microsoft\Windows\Defender", "SELECT * FROM MSFT_MpComputerStatus");
            foreach (ManagementObject o in s.Get())
            {
                avOn = (bool?)o["AntivirusEnabled"]; rt = (bool?)o["RealTimeProtectionEnabled"];
                sigAge = Convert.ToUInt32(o["AntivirusSignatureAge"] ?? 0u);
                scanAge = Convert.ToUInt32(o["QuickScanAge"] ?? uint.MaxValue);
            }
        }
        catch { }

        if (otherOn)
            list.Add(new CheckItem { Title = "Antivírus", Glyph = "", Level = 0, Detail = $"{otherAv} está ativo e protegendo o PC." });
        else
            list.Add(new CheckItem
            {
                Title = "Antivírus (Microsoft Defender)", Glyph = "",
                Level = rt == true ? 0 : 2,
                Detail = rt == true ? "Proteção em tempo real ligada." : avOn == null ? "Não foi possível ler o estado do antivírus." : "A proteção em tempo real está DESLIGADA. Seu PC está vulnerável.",
                Tech = "Get-MpComputerStatus → RealTimeProtectionEnabled",
                ActionText = rt == true ? null : "Abrir Segurança do Windows",
                Action = rt == true ? null : () => { Util.OpenUrl("windowsdefender://threat"); return Task.CompletedTask; }
            });

        if (!otherOn && avOn != null)
        {
            list.Add(new CheckItem
            {
                Title = "Vacinas do antivírus", Glyph = "",
                Level = sigAge <= 3 ? 0 : sigAge <= 7 ? 1 : 2,
                Detail = sigAge == 0 ? "Atualizadas hoje." : $"Última atualização há {sigAge} dia(s).",
                Tech = "MpCmdRun -SignatureUpdate",
                ActionText = "Atualizar agora",
                Action = () => Defender("-SignatureUpdate", "O Defender não conseguiu atualizar as vacinas. Confira a internet e tente de novo.")
            });
            list.Add(new CheckItem
            {
                Title = "Verificação de vírus", Glyph = "",
                Level = scanAge <= 7 ? 0 : scanAge <= 30 ? 1 : 2,
                Detail = scanAge == uint.MaxValue || scanAge > 3650 ? "Nenhuma verificação registrada." : scanAge == 0 ? "Última verificação hoje." : $"Última verificação há {scanAge} dia(s).",
                Tech = "MpCmdRun -Scan -ScanType 1",
                ActionText = "Verificação rápida",
                Action = () => Defender("-Scan -ScanType 1", "O Defender achou algo não resolvido ou não terminou a verificação. Abra a Segurança do Windows para ver o que houve.")
            });
        }

        // ---- Firewall ----
        const string fw = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\";
        var off = new[] { ("DomainProfile", "Domínio"), ("StandardProfile", "Privada"), ("PublicProfile", "Pública") }
            .Where(p => Reg(fw + p.Item1, "EnableFirewall") is int v && v == 0).Select(p => p.Item2).ToList();
        list.Add(new CheckItem
        {
            Title = "Firewall", Glyph = "",
            Level = off.Count == 0 ? 0 : 2,
            Detail = off.Count == 0 ? "Ligado em todas as redes." : $"Desligado na rede: {string.Join(", ", off)}.",
            Tech = "netsh advfirewall set allprofiles state on",
            ActionText = off.Count == 0 ? null : "Ligar firewall",
            Action = off.Count == 0 ? null : () => Task.Run(() => Util.Run("netsh", "advfirewall set allprofiles state on"))
        });

        // ---- UAC ----
        bool uac = Reg(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA") is int lua && lua == 1;
        bool silent = Reg(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "ConsentPromptBehaviorAdmin") is int c && c == 0;
        list.Add(new CheckItem
        {
            Title = "Controle de Conta de Usuário (UAC)", Glyph = "",
            Level = !uac ? 2 : silent ? 1 : 0,
            Detail = !uac ? "Desligado: programas podem mudar o sistema sem pedir permissão." : silent ? "Ligado, mas não pede confirmação." : "Ligado. O Windows pede permissão antes de mudanças importantes.",
            Tech = @"HKLM\...\Policies\System\EnableLUA = 1",
            ActionText = uac && !silent ? null : "Abrir configurações do UAC",
            Action = uac && !silent ? null : () => { Util.Run("UserAccountControlSettings.exe", ""); return Task.CompletedTask; }
        });

        // ---- Área de trabalho remota ----
        bool rdp = Reg(@"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections") is int d && d == 0;
        list.Add(new CheckItem
        {
            Title = "Acesso remoto (RDP)", Glyph = "",
            Level = rdp ? 1 : 0,
            Detail = rdp ? "Ligado: outras pessoas podem tentar acessar seu PC pela rede. Desligue se não usa." : "Desligado.",
            Tech = @"HKLM\SYSTEM\CurrentControlSet\Control\Terminal Server\fDenyTSConnections = 1",
            ActionText = rdp ? "Desligar acesso remoto" : null,
            Action = rdp ? () => Task.Run(() => Registry.LocalMachine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\Terminal Server").SetValue("fDenyTSConnections", 1)) : null
        });

        // ---- SMBv1 ----
        bool smb1 = Reg(@"SYSTEM\CurrentControlSet\Services\mrxsmb10", "Start") is int sm && sm != 4;
        list.Add(new CheckItem
        {
            Title = "Protocolo antigo de compartilhamento (SMBv1)", Glyph = "",
            Level = smb1 ? 2 : 0,
            Detail = smb1 ? "Ligado. Foi usado pelo vírus WannaCry. Recomendado desligar." : "Desligado.",
            Tech = "Disable-WindowsOptionalFeature -Online -FeatureName SMB1Protocol",
            ActionText = smb1 ? "Desligar SMBv1" : null,
            Action = smb1 ? () => Task.Run(() => Util.Run("powershell", "-NoProfile -Command \"Disable-WindowsOptionalFeature -Online -FeatureName SMB1Protocol -NoRestart\"")) : null
        });

        // ---- Secure Boot ----
        var sb = Reg(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled");
        list.Add(new CheckItem
        {
            Title = "Inicialização segura (Secure Boot)", Glyph = "",
            Level = sb is int sbv && sbv == 1 ? 0 : 1,
            Detail = sb is int sbv2 && sbv2 == 1 ? "Ligada. Protege contra vírus que atacam a inicialização." : "Desligada ou não suportada. Pode ser ativada na BIOS (modo UEFI).",
            Tech = @"HKLM\SYSTEM\CurrentControlSet\Control\SecureBoot\State\UEFISecureBootEnabled"
        });

        // ---- SmartScreen ----
        var ss = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer")?.GetValue("SmartScreenEnabled")?.ToString();
        bool ssOff = ss != null && ss.Equals("Off", StringComparison.OrdinalIgnoreCase);
        list.Add(new CheckItem
        {
            Title = "Filtro de downloads perigosos (SmartScreen)", Glyph = "",
            Level = ssOff ? 1 : 0,
            Detail = ssOff ? "Desligado: o Windows não avisa sobre programas suspeitos." : "Ligado.",
            Tech = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SmartScreenEnabled"
        });

        // ---- Saúde do disco ----
        var life = SensorService.I.SsdLife;
        if (life is float l)
            list.Add(new CheckItem
            {
                Title = "Saúde do SSD", Glyph = "",
                Level = l >= 30 ? 0 : l >= 10 ? 1 : 2,
                Detail = l >= 30 ? $"{l:0}% de vida útil restante. Tudo bem." : $"Só {l:0}% de vida restante. Faça backup dos seus arquivos.",
                Tech = "S.M.A.R.T. via LibreHardwareMonitor"
            });

        return list;
    }
}
