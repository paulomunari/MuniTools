using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace MuniTools;

public record UpdateInfo(Version Version, string Tag, string Notes, string DownloadUrl, long Size, string PageUrl);

/// Procura versões novas nas releases do GitHub e instala por cima, sem perder configurações.
public static class Updater
{
    public const string Site = "https://paulomunari.com.br";
    public const string Email = "contato@paulomunari.com.br";
    public const string Page = "https://paulomunari.com.br/MuniTools/";
    public const string Repo = "https://github.com/paulomunari/MuniTools";
    const string Api = "https://api.github.com/repos/paulomunari/MuniTools/releases/latest";

    public static Version Current => typeof(Updater).Assembly.GetName().Version ?? new Version(1, 0, 0);
    public static string CurrentText => Current.ToString(3);

    static HttpClient Http()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("MuniTools/" + CurrentText);
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    /// Devolve a versão nova, ou null se já está na mais recente.
    public static async Task<UpdateInfo> Check()
    {
        using var http = Http();
        using var doc = JsonDocument.Parse(await http.GetStringAsync(Api));
        var r = doc.RootElement;
        var tag = r.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var v)) return null;
        AppSettings.I.LastUpdateCheck = DateTime.Now; AppSettings.I.Save();
        if (v <= Current) return null;
        var asset = r.GetProperty("assets").EnumerateArray()
            .FirstOrDefault(a => (a.GetProperty("name").GetString() ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        if (asset.ValueKind == JsonValueKind.Undefined) return null;
        return new UpdateInfo(v, tag, r.TryGetProperty("body", out var b) ? b.GetString() : "",
            asset.GetProperty("browser_download_url").GetString(), asset.GetProperty("size").GetInt64(), r.GetProperty("html_url").GetString());
    }

    /// Baixa o instalador para a pasta temporária e confere o tamanho.
    public static async Task<string> Download(UpdateInfo u, Action<double> progress)
    {
        using var http = Http(); http.Timeout = TimeSpan.FromMinutes(15);
        var file = Path.Combine(Path.GetTempPath(), $"MuniTools-Setup-{u.Version.ToString(3)}.exe");
        using (var resp = await http.GetAsync(u.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            await using var src = await resp.Content.ReadAsStreamAsync();
            await using var dst = File.Create(file);
            var buf = new byte[1 << 16]; long got = 0; int n;
            while ((n = await src.ReadAsync(buf)) > 0) { await dst.WriteAsync(buf.AsMemory(0, n)); got += n; progress(u.Size > 0 ? (double)got / u.Size : 0); }
        }
        if (new FileInfo(file).Length != u.Size) { File.Delete(file); throw new IOException("O download veio incompleto. Tente de novo."); }
        return file;
    }

    /// Instalado: atualiza em silêncio e reabre. Portátil: abre o instalador normal.
    public static void Apply(string setup)
    {
        bool installed = Installer.InstalledDir() != null;
        Process.Start(new ProcessStartInfo(setup, installed ? "--update" : "") { UseShellExecute = true });
        System.Windows.Application.Current.Shutdown();
    }

    public static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }

    /// Fluxo completo com as janelas do app: perguntar, baixar com progresso, instalar.
    public static async Task Offer(UpdateInfo u)
    {
        var notes = string.IsNullOrWhiteSpace(u.Notes) ? "" : "\n\n" + (u.Notes.Length > 600 ? u.Notes[..600] + "…" : u.Notes);
        if (!Dialog.Ask($"Nova versão {u.Version.ToString(3)} disponível", $"Você usa a versão {CurrentText}. A atualização leva menos de um minuto e mantém suas configurações.{notes}",
                "Atualizar agora", "Depois", DlgKind.Question)) return;
        string file = null;
        await Dialog.Progress("Baixando atualização...", $"{Util.Size(u.Size)}. O MuniTools vai fechar e abrir de novo sozinho.",
            async () => { file = await Download(u, _ => { }); return true; },
            _ => ("Download concluído", "Clique em OK para instalar.", DlgKind.Success));
        if (file != null) Apply(file);
    }
}
