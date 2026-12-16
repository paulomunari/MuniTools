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

    public static List<Adapter> Adapters() => new() { new("Ethernet", "Adaptador de rede Gigabit", "1.1.1.1, 1.0.0.1", false) };

    public static List<PingResult> Pings() => new()
    {
        new("Seu roteador", "192.168.0.1", 1.2, 0, 4), new("Google DNS", "8.8.8.8", 11.4, 0, 4),
        new("Cloudflare", "1.1.1.1", 9.8, 0, 4), new("google.com", "google.com", 12.6, 0, 4),
    };
}
