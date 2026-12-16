using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Threading.Tasks;

namespace MuniTools;

public record PingResult(string Name, string Host, double? AvgMs, int Lost, int Sent)
{
    public string Text => AvgMs is double a ? $"{a:0} ms" + (Lost > 0 ? $"  •  {Lost}/{Sent} perdidos" : "") : "sem resposta";
    public string Verdict => AvgMs is not double a ? "Falhou" : a < 40 ? "Ótimo" : a < 100 ? "Bom" : "Lento";
}

public record Adapter(string Name, string Description, string Dns, bool Auto);

public static class Net
{
    public static async Task<List<PingResult>> PingAll()
    {
        if (App.Demo) { await Task.Delay(300); return Demo.Pings(); }
        var targets = new[] { ("Seu roteador", Gateway()), ("Google DNS", "8.8.8.8"), ("Cloudflare", "1.1.1.1"), ("google.com", "google.com") };
        var tasks = targets.Where(t => t.Item2 != null).Select(async t =>
        {
            using var p = new Ping(); var times = new List<long>(); int lost = 0;
            for (int i = 0; i < 5; i++)
            {
                try { var r = await p.SendPingAsync(t.Item2, 1500); if (r.Status == IPStatus.Success) times.Add(r.RoundtripTime); else lost++; }
                catch { lost++; }
            }
            return new PingResult(t.Item1, t.Item2, times.Count > 0 ? times.Average() : null, lost, 5);
        });
        return (await Task.WhenAll(tasks)).ToList();
    }

    static string Gateway() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .SelectMany(n => n.GetIPProperties().GatewayAddresses).Select(g => g.Address)
        .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)?.ToString();

    /// Mede download com várias conexões em paralelo (como o Speedtest), descartando o aquecimento inicial.
    public static Task<double> DownloadMbps(Action<double> progress) => Measure(progress, async (http, ct, add) =>
    {
        var buf = new byte[128 * 1024];
        while (!ct.IsCancellationRequested)
        {
            using var resp = await http.GetAsync("https://speed.cloudflare.com/__down?bytes=50000000", HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            using var s = await resp.Content.ReadAsStreamAsync(ct);
            int n;
            while ((n = await s.ReadAsync(buf, ct)) > 0) add(n);
        }
    });

    public static Task<double> UploadMbps(Action<double> progress) => Measure(progress, async (http, ct, add) =>
    {
        var chunk = new byte[4 * 1024 * 1024]; new Random().NextBytes(chunk);
        while (!ct.IsCancellationRequested)
        {
            using var content = new ByteArrayContent(chunk);
            await http.PostAsync("https://speed.cloudflare.com/__up", content, ct);
            add(chunk.Length);
        }
    }, streams: 4);

    static async Task<double> Measure(Action<double> progress, Func<HttpClient, System.Threading.CancellationToken, Action<long>, Task> worker, int streams = 6)
    {
        using var http = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 16 }) { Timeout = TimeSpan.FromSeconds(30) };
        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(9));
        long total = 0, warm = 0; var sw = Stopwatch.StartNew(); double warmT = 0;
        void Add(long n)
        {
            long t = System.Threading.Interlocked.Add(ref total, n);
            if (warmT == 0 && sw.Elapsed.TotalSeconds > 1.5) { warmT = sw.Elapsed.TotalSeconds; warm = t; }
        }
        var tasks = Enumerable.Range(0, streams).Select(_ => Task.Run(async () => { try { await worker(http, cts.Token, Add); } catch { } })).ToList();
        while (!cts.IsCancellationRequested)
        {
            await Task.Delay(300);
            if (warmT > 0) progress((System.Threading.Interlocked.Read(ref total) - warm) * 8 / (sw.Elapsed.TotalSeconds - warmT) / 1e6);
        }
        await Task.WhenAll(tasks);
        if (warmT == 0) return total * 8 / sw.Elapsed.TotalSeconds / 1e6;
        return (total - warm) * 8 / (sw.Elapsed.TotalSeconds - warmT) / 1e6;
    }

    public static List<Adapter> Adapters() => App.Demo ? Demo.Adapters() : NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                    && n.GetIPProperties().GatewayAddresses.Any())
        .Select(n =>
        {
            var dns = n.GetIPProperties().DnsAddresses.Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(a => a.ToString()).ToList();
            bool auto = true;
            try
            {
                using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{n.Id}");
                auto = string.IsNullOrWhiteSpace(k?.GetValue("NameServer") as string);
            }
            catch { }
            return new Adapter(n.Name, n.Description, string.Join(", ", dns), auto);
        }).ToList();

    public static int SetDns(string adapter, string[] servers)
    {
        var cmd = servers == null
            ? $"Set-DnsClientServerAddress -InterfaceAlias '{adapter.Replace("'", "''")}' -ResetServerAddresses"
            : $"Set-DnsClientServerAddress -InterfaceAlias '{adapter.Replace("'", "''")}' -ServerAddresses ('{string.Join("','", servers)}')";
        int r = Util.Run("powershell", $"-NoProfile -Command \"{cmd}; Clear-DnsClientCache\"");
        return r;
    }

    public static void FlushDns() => Util.Run("ipconfig", "/flushdns");
    public static void FullReset()
    {
        Util.Run("ipconfig", "/flushdns");
        Util.Run("netsh", "winsock reset");
        Util.Run("netsh", "int ip reset");
    }
}
