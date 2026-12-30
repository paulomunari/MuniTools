using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace MuniTools;

public record UpdateInfo(Version Version, string Tag, string Notes, string DownloadUrl, long Size, string Sha256, string PageUrl);

/// Procura versões novas nas releases do GitHub e instala por cima, sem perder configurações.
public static class Updater
{
    public const string Site = "https://paulomunari.com.br";
    public const string Email = "contato@paulomunari.com.br";
    public const string Page = "https://paulomunari.com.br/MuniTools/";
    public const string Repo = "https://github.com/paulomunari/MuniTools";
    /// Página que monta o relato. Só vão na URL o nome do programa, a versão e o idioma.
    public static string ReportUrl => $"{Site}/relatar/?projeto=munitools&versao={CurrentText}&lang={L.Lang}";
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
            asset.GetProperty("browser_download_url").GetString(), asset.GetProperty("size").GetInt64(),
            ParseDigest(asset.TryGetProperty("digest", out var d) ? d.GetString() : null), r.GetProperty("html_url").GetString());
    }

    /// "sha256:<64 hex>" vira só o hash; qualquer outra coisa vira null.
    static string ParseDigest(string digest)
    {
        const string prefix = "sha256:";
        if (digest == null || !digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var hex = digest[prefix.Length..].Trim();
        return hex.Length == 64 && hex.All(Uri.IsHexDigit) ? hex : null;
    }

    /// Abre o instalador impedindo que outro programa o altere e confere o SHA-256 publicado no GitHub.
    static FileStream OpenVerified(string file, UpdateInfo u)
    {
        var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (u.Sha256 == null || !Convert.ToHexString(SHA256.HashData(fs)).Equals(u.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("O instalador baixado não é igual ao publicado e não será aberto. Tente de novo ou baixe pelo site.");
            return fs;
        }
        catch { fs.Dispose(); throw; }
    }

    /// Baixa o instalador para a pasta temporária e confere o tamanho e o SHA-256.
    public static async Task<string> Download(UpdateInfo u, Action<double> progress)
    {
        if (u.Sha256 == null) throw new InvalidDataException("Não deu para confirmar que o instalador é o original. Baixe a nova versão pelo site.");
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
        try { await Task.Run(() => OpenVerified(file, u).Dispose()); }
        catch (InvalidDataException) { File.Delete(file); throw; }
        return file;
    }

    /// Instalado: atualiza em silêncio e reabre. Portátil: abre o instalador normal.
    /// Confere de novo, porque o arquivo ficou na pasta temporária enquanto a janela esperava o OK.
    public static void Apply(string setup, UpdateInfo u)
    {
        if (Work.Blocked()) return;
        using var locked = OpenVerified(setup, u);
        bool installed = Installer.InstalledDir() != null;
        Process.Start(new ProcessStartInfo(setup, installed ? "--update" : "") { UseShellExecute = true });
        App.Quit();
    }

    public static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }

    /// As notas da release vêm em Markdown. Na janela, viram texto simples: sem títulos (##),
    /// negrito (**), código (`) e endereços de links, e com "•" nas listas.
    /// Se passarem do limite, param na última linha inteira.
    public static string PlainNotes(string md, int max = 900)
    {
        if (string.IsNullOrWhiteSpace(md)) return "";
        var lines = new List<string>();
        foreach (var raw in md.Replace("\r", "").Split('\n'))
        {
            var l = raw.Trim();
            if (l.StartsWith('#')) continue;
            l = System.Text.RegularExpressions.Regex.Replace(l, @"\[([^\]]+)\]\([^)]*\)", "$1");
            l = l.Replace("**", "").Replace("__", "").Replace("`", "");
            if (l.StartsWith("- ") || l.StartsWith("* ")) l = "• " + l[2..];
            if (l.Length == 0 && (lines.Count == 0 || lines[^1].Length == 0)) continue;
            lines.Add(l);
        }
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        var text = string.Join("\n", lines);
        if (text.Length <= max) return text;
        var cut = text.LastIndexOf('\n', max);
        return (cut > 0 ? text[..cut] : text[..max]).TrimEnd() + "\n…";
    }

    /// Fluxo completo com as janelas do app: perguntar, baixar com progresso, instalar.
    public static async Task Offer(UpdateInfo u)
    {
        var plain = PlainNotes(u.Notes);
        var notes = plain.Length == 0 ? "" : "\n\n" + plain;
        if (!Dialog.Ask($"Nova versão {u.Version.ToString(3)} disponível", $"Você usa a versão {CurrentText}. A atualização leva menos de um minuto e mantém suas configurações.{notes}",
                "Atualizar agora", "Depois", DlgKind.Question)) return;
        string file = null;
        await Dialog.Progress("Baixando atualização...", $"{Util.Size(u.Size)}. O MuniTools vai fechar e abrir de novo sozinho.",
            async () => { file = await Download(u, _ => { }); return true; },
            _ => ("Download concluído", "Clique em OK para instalar.", DlgKind.Success));
        if (file == null) return;
        try { Apply(file, u); }
        catch (Exception ex) { Dialog.Show("Não foi possível atualizar", ex.Message, DlgKind.Error); }
    }
}
