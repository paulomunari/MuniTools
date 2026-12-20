using System;
using System.Collections.Generic;
using System.Linq;

namespace MuniTools;

/// Dados de exemplo usados só com --demo (capturas de tela), para não expor nada do PC real.
public static class Demo
{
    public static string Mask(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var prof = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return s.Replace(prof, @"C:\Users\Usuario", StringComparison.OrdinalIgnoreCase).Replace(Environment.UserName, "Usuario", StringComparison.OrdinalIgnoreCase);
    }

    public static string MaskIf(string s) => App.Demo ? Mask(s) : s;

    public static List<CheckItem> Security() => new()
    {
        new() { Title = "Antivírus", Glyph = "\uE83D", Detail = "Microsoft Defender está ativo e protegendo o PC.", Level = 0, Tech = "Get-MpComputerStatus → RealTimeProtectionEnabled" },
        new() { Title = "Definições de vírus", Glyph = "\uE895", Detail = "Atualizadas hoje.", Level = 0, Tech = "MpCmdRun -SignatureUpdate" },
        new() { Title = "Firewall", Glyph = "\uE785", Detail = "Ligado em todas as redes.", Level = 0, Tech = "netsh advfirewall show allprofiles" },
        new() { Title = "Controle de Conta de Usuário (UAC)", Glyph = "\uE7EF", Detail = "Ligado e pedindo confirmação.", Level = 0, Tech = "EnableLUA / ConsentPromptBehaviorAdmin" },
        new() { Title = "Acesso remoto (RDP)", Glyph = "\uE7F4", Detail = "Desligado.", Level = 0, Tech = "fDenyTSConnections" },
        new() { Title = "Protocolo antigo de compartilhamento (SMBv1)", Glyph = "\uE968", Detail = "Desligado.", Level = 0, Tech = "Get-SmbServerConfiguration" },
        new() { Title = "Inicialização segura (Secure Boot)", Glyph = "\uE8D7", Detail = "Ligada.", Level = 0, Tech = "Confirm-SecureBootUEFI" },
        new() { Title = "Criptografia do disco (BitLocker)", Glyph = "\uE72E", Detail = "Desligada. Recomendado em notebooks, que podem ser perdidos ou roubados.", Level = 1, Tech = "manage-bde -status C:", ActionText = "Abrir BitLocker", Action = () => System.Threading.Tasks.Task.CompletedTask },
    };

    static readonly Dictionary<string, long> _clean = new();
    public static long CleanSize(CleanItem it)
    {
        if (!_clean.TryGetValue(it.Name, out var v))
        {
            var r = new Random(it.Name.Aggregate(17, (a, c) => a * 31 + c));
            v = (long)(r.NextDouble() * r.NextDouble() * 1.8e9) + 4_000_000;
            _clean[it.Name] = v;
        }
        return v;
    }

    public static bool TweakOn(Tweak t) => (t.Name.Aggregate(7, (a, c) => a * 31 + c) & 3) == 0;

    public static List<RestorePoint> Points() => new()
    {
        new(41, "Antes de otimizar com MuniTools", DateTime.Today.AddHours(9.5)),
        new(40, "Windows Update", DateTime.Today.AddDays(-6).AddHours(3)),
        new(39, "Instalado Programa de Exemplo", DateTime.Today.AddDays(-13).AddHours(20)),
    };

    public static List<ConsentApp> Apps(string cap) => cap switch
    {
        "location" => new() { new("a", "Mapas", DateTime.Now.AddDays(-2), true, false), new("b", "Clima", DateTime.Now.AddHours(-5), true, false) },
        "webcam" => new() { new("a", "Câmera", DateTime.Now.AddDays(-1), true, false), new("b", "Navegador", DateTime.Now.AddDays(-3), true, true) },
        "microphone" => new() { new("a", "Gravador de Som", DateTime.Now.AddDays(-9), true, false), new("b", "Navegador", DateTime.Now.AddDays(-3), true, true), new("c", "Chamadas de vídeo", DateTime.Now.AddHours(-20), true, true) },
        _ => new()
    };

    public static List<ConnGroup> Conns() => new()
    {
        new("Navegador", @"C:\Program Files\Navegador\navegador.exe", 14, new(), new() { "142.250.79.46:443", "104.16.132.229:443" }),
        new("Chamadas de vídeo", @"C:\Program Files\Chamadas\chamadas.exe", 3, new(), new() { "52.112.0.10:443" }),
        new("Serviço do Windows", @"C:\Windows\System32\svchost.exe", 2, new() { 135, 5040 }, new() { "20.190.160.20:443" }),
        new("Sincronização de nuvem", @"C:\Program Files\Nuvem\nuvem.exe", 1, new(), new() { "13.107.42.12:443" }),
    };

    /// Ficha do PC de exemplo (a mesma máquina que a tela Início mostra no modo demonstração).
    public static List<InfoSection> SysInfo()
    {
        InfoSection S(string title, string glyph, string summary, params (string k, string v)[] rows)
        {
            var s = new InfoSection { Title = title, Glyph = glyph, Summary = summary };
            foreach (var (k, v) in rows) s.Add(k, v);
            return s;
        }
        return new()
        {
            S("Sistema", "\uE7F8", "Windows 11 Pro", ("Windows", "Windows 11 Pro"), ("Versão", "10.0.26100 (build 26100)"), ("Arquitetura", "64 bits"),
              ("Nome do PC", "PC-EXEMPLO"), ("Instalado em", DateTime.Today.AddDays(-212).ToString("dd/MM/yyyy")), ("Ligado há", "3 h 12 min")),
            S("Processador", "\uE950", "AMD Ryzen 5 5600 6-Core Processor", ("Modelo", "AMD Ryzen 5 5600 6-Core Processor"), ("Núcleos / threads", "6 / 12"),
              ("Frequência base", "3,50 GHz"), ("Soquete", "AM4")),
            S("Placa-mãe", "\uE964", "Fabricante Exemplo B550M", ("Fabricante", "Fabricante Exemplo"), ("Modelo", "B550M"), ("Revisão", "1.0"),
              ("BIOS", "F15 (American Megatrends International, LLC.)"), ("Data da BIOS", "14/03/2025")),
            S("Memória RAM", "\uEEA0", "16,0 GB em 2 pente(s) de 4 slots", ("Total", "16,0 GB em 2 pente(s) de 4 slots"),
              ("DIMM 1", "8,0 GB  •  3200 MHz  •  Fabricante Exemplo DDR4-3200"), ("DIMM 2", "8,0 GB  •  3200 MHz  •  Fabricante Exemplo DDR4-3200"),
              ("Dica", "Sobram 2 slot(s) livre(s) para ampliar a memória.")),
            S("Placa de vídeo", "\uE7F4", "NVIDIA GeForce RTX 3060", ("Modelo", "NVIDIA GeForce RTX 3060"), ("Driver", "32.0.15.6094 (10/10/2025)"),
              ("Tela", "1920 × 1080 a 144 Hz")),
            S("Discos e saúde", "\uEDA2", "SSD NVMe 1 TB — Saudável", ("SSD NVMe 1 TB", "SSD NVMe  •  931,5 GB  •  Saudável"),
              ("HD 2 TB", "HD SATA  •  1,8 TB  •  Saudável"), ("Vida útil do SSD", "96% restante")),
            S("Rede", "\uE839", "Adaptador de rede Gigabit", ("Adaptador de rede Gigabit", "IP 192.168.0.10  •  MAC 00-11-22-33-44-55")),
        };
    }

    public static List<Adapter> Adapters() => new() { new("Ethernet", "Adaptador de rede Gigabit", "1.1.1.1, 1.0.0.1", false) };

    public static List<PingResult> Pings() => new()
    {
        new("Seu roteador", "192.168.0.1", 1.2, 0, 4), new("Google DNS", "8.8.8.8", 11.4, 0, 4),
        new("Cloudflare", "1.1.1.1", 9.8, 0, 4), new("google.com", "google.com", 12.6, 0, 4),
    };
}
