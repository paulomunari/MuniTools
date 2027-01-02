using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MuniTools;

public enum Outcome { Updated, Reboot, Nothing, Failed, TimedOut }

/// Resultado de uma atualização: Reason é a frase para a pessoa; Tech é o detalhe técnico.
public record UpgradeResult(Outcome Outcome, string Reason = null, string Tech = null);

/// Resposta de uma fonte. Error preenchido = não deu para consultar (ou só em parte, se houver itens).
public class SourceResult
{
    public string Name;
    public List<UpdateItem> Items = new();
    public string Error;
}

/// Executa gerenciadores de pacotes lendo as duas saídas ao mesmo tempo e com limite de tempo de verdade.
public static class Exec
{
    public record Result(int Code, string Out, string Err, bool TimedOut);

    /// kill=false: ao estourar o tempo, para de esperar mas não interrompe um instalador pela metade.
    public static Result Run(string exe, IEnumerable<string> args, int timeoutMs, bool kill = true)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Environment.SystemDirectory
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        var so = new StringBuilder(); var se = new StringBuilder();
        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (so) so.Append(e.Data).Append('\n'); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (se) se.Append(e.Data).Append('\n'); };
        p.Start();
        p.StandardInput.Close(); // qualquer pergunta recebe fim de arquivo em vez de ficar esperando
        p.BeginOutputReadLine(); p.BeginErrorReadLine();
        bool done = p.WaitForExit(timeoutMs);
        if (!done && kill) try { p.Kill(true); } catch { }
        // o programa atualizado pode herdar a saída e continuar aberto: espera o resto do texto só por alguns segundos
        if (done) { using var cts = new CancellationTokenSource(5000); try { p.WaitForExitAsync(cts.Token).GetAwaiter().GetResult(); } catch (OperationCanceledException) { } }
        string o, er; lock (so) o = so.ToString(); lock (se) er = se.ToString();
        return new Result(done ? p.ExitCode : -1, o, er, !done);
    }

    /// Últimas linhas úteis da saída, para o detalhe técnico.
    public static string Tail(Result r, int lines = 4) => string.Join("\n", (r.Out + "\n" + r.Err).Split('\n').Select(l => l.Trim())
        .Where(l => l.Length > 2 && l.Any(char.IsLetter)).TakeLast(lines));
}

/// Atualização de programas pelo winget (gerenciador oficial da Microsoft), nas fontes winget e msstore.
public static class Winget
{
    const string Family = "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe";
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetPackagesByPackageFamily(string family, ref uint count, [Out] IntPtr[] names, ref uint length, [Out] char[] buffer);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetPackagePathByFullName(string fullName, ref uint length, [Out] char[] path);

    /// Caminho real do winget, informado pelo Windows. O atalho em %LocalAppData% e o PATH não servem:
    /// ficam em pastas que qualquer programa comum pode alterar, e o MuniTools roda como administrador.
    public static string Path
    {
        get
        {
            try
            {
                uint count = 0, len = 0;
                GetPackagesByPackageFamily(Family, ref count, null, ref len, null);
                if (count == 0) return null;
                var buf = new char[len];
                if (GetPackagesByPackageFamily(Family, ref count, new IntPtr[count], ref len, buf) != 0) return null;
                foreach (var full in new string(buf).Split('\0', StringSplitOptions.RemoveEmptyEntries).OrderByDescending(Version))
                {
                    uint n = 0; GetPackagePathByFullName(full, ref n, null);
                    if (n == 0) continue;
                    var pb = new char[n];
                    if (GetPackagePathByFullName(full, ref n, pb) != 0) continue;
                    var exe = System.IO.Path.Combine(new string(pb).TrimEnd('\0'), "winget.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
            catch { }
            return null;
        }
    }
    static Version Version(string full) => System.Version.TryParse(full.Split('_').ElementAtOrDefault(1), out var v) ? v : new Version(0, 0);
    public static bool Available => Path != null;

    public const int NotApplicable = unchecked((int)0x8A15002B), NotFound = unchecked((int)0x8A150014);

    public static SourceResult Outdated()
    {
        var res = new SourceResult { Name = "winget" };
        var r = Exec.Run(Path, new[] { "upgrade", "--include-unknown", "--accept-source-agreements", "--disable-interactivity" }, 180000);
        if (r.TimedOut) { res.Error = "não respondeu em 3 minutos"; return res; }
        var list = Parse(r.Out);
        if (list != null) res.Items = list;
        if (r.Code != 0 && r.Code != NotApplicable && r.Code != NotFound) res.Error = $"respondeu com erro (código 0x{r.Code:X8})";
        else if (list == null) res.Error = "a resposta veio em um formato que o MuniTools não conhece";
        return res;
    }

    /// Largura na tela: caracteres orientais e emojis ocupam duas colunas, e o winget alinha a tabela assim.
    static int Width(Rune r)
    {
        int c = r.Value;
        var cat = Rune.GetUnicodeCategory(r);
        if (cat is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.EnclosingMark or System.Globalization.UnicodeCategory.Format) return 0;
        return c is >= 0x1100 and <= 0x115F or >= 0x2E80 and <= 0x303E or >= 0x3041 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3 or >= 0xF900 and <= 0xFAFF
            or >= 0xFE30 and <= 0xFE6F or >= 0xFF00 and <= 0xFF60 or >= 0xFFE0 and <= 0xFFE6 or >= 0x1F300 and <= 0x1FAFF or >= 0x20000 and <= 0x3FFFD ? 2 : 1;
    }

    /// Divide a linha nas colunas do cabeçalho. Devolve null se o texto não respeitar as colunas.
    static string[] Cells(string line, List<int> starts)
    {
        var cells = starts.Select(_ => new StringBuilder()).ToArray();
        int pos = 0, col = 0; bool space = true;
        foreach (var r in line.EnumerateRunes())
        {
            int w = Width(r);
            while (col + 1 < starts.Count && pos >= starts[col + 1] && w > 0)
            {
                if (!space) return null;
                col++;
            }
            cells[col].Append(r.ToString()); pos += w;
            if (w > 0) space = Rune.IsWhiteSpace(r);
        }
        return cells.Select(c => c.ToString().Trim()).ToArray();
    }

    /// Lê a primeira tabela do "winget upgrade" em qualquer idioma: usa a posição das colunas, não os nomes.
    /// Lista vazia = nada para atualizar. null = havia uma tabela, mas em formato desconhecido.
    public static List<UpdateItem> Parse(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var list = new List<UpdateItem>();
        int sep = Array.FindIndex(lines, l => l.Trim().Length >= 20 && l.Trim().All(c => c == '-' || c == '─'));
        if (sep < 1) return list;
        // "Os pacotes a seguir exigem direcionamento explícito:" e parecidas: essa tabela não entra
        var before = lines.Take(sep - 1).LastOrDefault(l => l.Trim().Length > 0)?.Trim();
        if (before != null && (before.EndsWith(':') || before.EndsWith('：'))) return list;

        var starts = new List<int>(); int pos = 0; bool sp = true;
        foreach (var r in lines[sep - 1].EnumerateRunes()) { bool ws = Rune.IsWhiteSpace(r); if (sp && !ws) starts.Add(pos); sp = ws; pos += Width(r); }
        if (starts.Count is not (4 or 5)) return null;
        for (int i = sep + 1; i < lines.Length; i++)
        {
            var c = lines[i].Trim().Length == 0 ? null : Cells(lines[i], starts);
            if (c == null || c[0] == "" || c[1] == "" || c[1].Contains(' ') || c[3] == "" || c[3].Contains(' ') || (c.Length == 5 && (c[4] == "" || c[4].Contains(' ')))) break;
            var src = c.Length == 5 ? c[4] : null;
            bool cut = c[1].Contains('…');
            if (list.Any(x => x.PackageId == c[1] && x.Source == src)) continue;
            var it = new UpdateItem
            {
                Title = c[0], PackageId = c[1], Source = src, SourceText = src == "msstore" ? "Microsoft Store" : "winget", Kind = "Programa", Glyph = "\uE7B8",
                Current = c[2].Any(char.IsDigit) ? c[2] : null, Available = c[3], Selectable = !cut
            };
            it.Keys.Add("winget:" + c[1]);
            if (cut) it.StatusDetail = "O winget cortou o nome deste pacote. Atualize pelo próprio programa.";
            list.Add(it);
        }
        return list.Count > 0 ? list : null;
    }

    public static List<string> UpgradeArgs(UpdateItem it)
    {
        var a = new List<string> { "upgrade", "--id", it.PackageId, "--exact" };
        if (!string.IsNullOrEmpty(it.Source)) { a.Add("--source"); a.Add(it.Source); }
        if (it.Current == null) a.Add("--include-unknown");
        a.AddRange(new[] { "--silent", "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity" });
        return a;
    }

    public static UpgradeResult Upgrade(UpdateItem it)
    {
        var r = Exec.Run(Path, UpgradeArgs(it), PackageSources.UpgradeTimeout, kill: false);
        return r.TimedOut ? PackageSources.Slow : Explain(r.Code, Exec.Tail(r));
    }

    /// Códigos de saída documentados em winget-cli/doc/windows/package-manager/winget/returnCodes.md.
    public static UpgradeResult Explain(int code, string output = null)
    {
        UpgradeResult R(Outcome o, string why) => new(o, why, $"winget 0x{code:X8}" + (string.IsNullOrEmpty(output) ? "" : "\n" + output));
        return (uint)code switch
        {
            0 => new(Outcome.Updated),
            0x8A150109 => R(Outcome.Reboot, "Reinicie o PC para concluir."),
            0x8A15010B => R(Outcome.Reboot, "O instalador vai reiniciar o PC para concluir. Salve seus trabalhos."),
            0x8A15010A => R(Outcome.Failed, "É preciso reiniciar o PC antes. Reinicie e tente de novo."),
            0x8A15002B or 0x8A15010D or 0x8A15010E => R(Outcome.Nothing, "Nada a fazer: já está atualizado ou a versão nova não serve para este PC."),
            0x8A150101 or 0x8A150103 or 0x8A150111 => R(Outcome.Failed, "O programa está aberto. Feche-o e tente de novo."),
            0x8A150102 => R(Outcome.Failed, "Outra instalação está em andamento. Espere terminar e tente de novo."),
            0x8A150005 or 0x8A15010C => R(Outcome.Failed, "A instalação foi cancelada."),
            0x8A150105 => R(Outcome.Failed, "Falta espaço em disco."),
            0x8A150106 => R(Outcome.Failed, "Falta memória. Feche outros programas e tente de novo."),
            0x8A150008 or 0x8A15002E or 0x8A150086 or 0x8A150107 or 0x8A150045 => R(Outcome.Failed, "Não foi possível baixar. Verifique a internet e tente de novo."),
            0x8A150011 or 0x8A15002D => R(Outcome.Failed, "O arquivo baixado não passou na verificação de segurança e não foi instalado. Tente de novo mais tarde."),
            0x8A15001B or 0x8A15001C or 0x8A15003A or 0x8A15010F => R(Outcome.Failed, "Uma política deste PC não permite a instalação."),
            0x8A150010 or 0x8A150113 => R(Outcome.Failed, "A versão nova não é compatível com este PC."),
            0x8A150014 => R(Outcome.Failed, "O winget não encontrou mais este programa. Procure de novo."),
            0x8A150056 or 0x8A15007D => R(Outcome.Failed, "O instalador não aceita rodar como administrador. Atualize pelo próprio programa."),
            0x8A150068 => R(Outcome.Failed, "Este programa está fixado no winget para não atualizar."),
            0x8A15008E or 0x8A150114 => R(Outcome.Failed, "O instalador novo é de outro tipo. Desinstale o programa e instale de novo."),
            0x8A150104 or 0x8A150110 or 0x8A15006B => R(Outcome.Failed, "Falta um componente de que o programa precisa."),
            0x8A15001E => R(Outcome.Failed, "A Microsoft Store não conseguiu instalar. Tente pela Store."),
            0x8A150006 => R(Outcome.Failed, "O instalador do programa terminou com erro. Feche o programa e tente de novo."),
            _ => R(Outcome.Failed, "Não foi possível atualizar. Feche o programa e tente de novo.")
        };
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
        var outp = Shell.Ps(ps); // sem gravar o script em disco, onde outro programa poderia trocá-lo
        try { Directory.Delete(dir, true); } catch { }
        return (outp.Contains("WINGET_OK") || Available, outp);
    }
}

/// Chocolatey, só se já estiver instalado.
public static class Choco
{
    static string Root
    {
        get
        {
            // só a variável da máquina: a do usuário pode ser trocada por qualquer programa
            string v = null; try { v = Environment.GetEnvironmentVariable("ChocolateyInstall", EnvironmentVariableTarget.Machine); } catch { }
            return !string.IsNullOrWhiteSpace(v) && System.IO.Path.IsPathFullyQualified(v) ? v : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "chocolatey");
        }
    }
    public static string Path { get { var p = System.IO.Path.Combine(Root, "bin", "choco.exe"); return File.Exists(p) ? p : null; } }
    public static bool Available => Path != null;

    /// O choco roda como administrador: se um usuário comum puder trocar os arquivos dele, é melhor não usar.
    public static bool Safe()
    {
        try
        {
            var bin = System.IO.Path.GetDirectoryName(Path);
            return new[] { Root, bin, System.IO.Path.Combine(Root, "lib"), System.IO.Path.Combine(Root, "helpers") }.Where(Directory.Exists).All(d => !UserWritable(new DirectoryInfo(d).GetAccessControl()))
                && new[] { Path, System.IO.Path.Combine(Root, "choco.exe") }.Where(File.Exists).All(f => !UserWritable(new FileInfo(f).GetAccessControl()));
        }
        catch { return false; }
    }

    public static bool UserWritable(FileSystemSecurity acl)
    {
        const FileSystemRights write = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
            | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
        var trusted = new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid, WellKnownSidType.CreatorOwnerSid }.Select(t => new SecurityIdentifier(t, null)).ToList();
        return acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(r => r.AccessControlType == AccessControlType.Allow
            && ((r.FileSystemRights & write) != 0 || ((uint)r.FileSystemRights & 0x50000000) != 0) && !trusted.Contains((SecurityIdentifier)r.IdentityReference)
            && !r.IdentityReference.Value.StartsWith("S-1-5-80-")); // serviços do Windows (TrustedInstaller)
    }

    public static SourceResult Outdated()
    {
        var res = new SourceResult { Name = "Chocolatey" };
        if (!Safe()) { res.Error = "está em uma pasta que qualquer programa pode alterar. Por segurança, não foi usado"; return res; }
        var r = Exec.Run(Path, new[] { "outdated", "-r" }, 180000);
        if (r.TimedOut) { res.Error = "não respondeu em 3 minutos"; return res; }
        res.Items = Parse(r.Out);
        if (r.Code != 0 && r.Code != 2) res.Error = $"respondeu com erro (código {r.Code})"; // 2 = há atualizações, com códigos de saída detalhados
        return res;
    }

    /// Linhas no formato nome|atual|nova|fixado. Fixados não entram.
    public static List<UpdateItem> Parse(string text)
    {
        var list = new List<UpdateItem>();
        foreach (var l in text.Replace("\r", "\n").Split('\n'))
        {
            var p = l.Trim().Split('|');
            if (p.Length < 4 || !Regex.IsMatch(p[0], @"^[\w.+-]+$") || !p[2].Any(char.IsDigit) || p[1] == p[2] || p[3].Equals("true", StringComparison.OrdinalIgnoreCase)) continue;
            if (list.Any(x => x.PackageId.Equals(p[0], StringComparison.OrdinalIgnoreCase))) continue;
            var it = new UpdateItem { Title = p[0], PackageId = p[0], Source = "choco", SourceText = "Chocolatey", Kind = "Programa", Glyph = "\uE7B8", Current = p[1].Any(char.IsDigit) ? p[1] : null, Available = p[2] };
            it.Keys.Add("choco:" + p[0].ToLowerInvariant());
            list.Add(it);
        }
        return list;
    }

    public static List<string> UpgradeArgs(UpdateItem it)
    {
        var a = new List<string> { "upgrade", it.PackageId };
        a.AddRange(it.Also);
        a.AddRange(new[] { "--yes", "--limit-output", "--no-progress" });
        return a;
    }

    public static UpgradeResult Upgrade(UpdateItem it)
    {
        if (!Safe()) return new(Outcome.Failed, "O Chocolatey está em uma pasta que qualquer programa pode alterar. Por segurança, não foi usado.");
        var r = Exec.Run(Path, UpgradeArgs(it), PackageSources.UpgradeTimeout, kill: false);
        return r.TimedOut ? PackageSources.Slow : Explain(r.Code, Exec.Tail(r));
    }

    /// Códigos em docs.chocolatey.org (choco upgrade). Os demais são os do próprio instalador (Windows Installer).
    public static UpgradeResult Explain(int code, string output = null)
    {
        UpgradeResult R(Outcome o, string why) => new(o, why, $"choco {code}" + (string.IsNullOrEmpty(output) ? "" : "\n" + output));
        return code switch
        {
            0 => new(Outcome.Updated),
            3010 => R(Outcome.Reboot, "Reinicie o PC para concluir."),
            1641 => R(Outcome.Reboot, "O instalador vai reiniciar o PC para concluir. Salve seus trabalhos."),
            2 => R(Outcome.Nothing, "Nada a fazer: já está atualizado ou a versão nova não serve para este PC."),
            350 or 1604 => R(Outcome.Failed, "É preciso reiniciar o PC antes. Reinicie e tente de novo."),
            1602 => R(Outcome.Failed, "A instalação foi cancelada."),
            1618 => R(Outcome.Failed, "Outra instalação está em andamento. Espere terminar e tente de novo."),
            _ => R(Outcome.Failed, "Não foi possível atualizar. Feche o programa e tente de novo.")
        };
    }
}

/// Scoop: só leitura dos arquivos. Os scripts dele ficam na pasta do usuário, onde qualquer programa pode alterá-los,
/// então o MuniTools (administrador) não os executa: mostra o que está desatualizado e o comando para copiar.
public static class Scoop
{
    static IEnumerable<(string root, bool global)> Roots()
    {
        string v = null; try { v = Environment.GetEnvironmentVariable("SCOOP", EnvironmentVariableTarget.User); } catch { }
        yield return (string.IsNullOrWhiteSpace(v) ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop") : v, false);
        string g = null; try { g = Environment.GetEnvironmentVariable("SCOOP_GLOBAL", EnvironmentVariableTarget.Machine); } catch { }
        yield return (string.IsNullOrWhiteSpace(g) ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "scoop") : g, true);
    }
    static string User => Roots().First().root;
    public static bool Available => Directory.Exists(System.IO.Path.Combine(User, "apps", "scoop"));

    public static SourceResult Outdated()
    {
        var res = new SourceResult { Name = "Scoop" };
        foreach (var (root, global) in Roots()) res.Items.AddRange(Read(root, User, global));
        return res;
    }

    /// Compara a versão instalada (apps) com a do catálogo baixado no último "scoop update" (buckets).
    public static List<UpdateItem> Read(string root, string bucketsRoot, bool global)
    {
        var list = new List<UpdateItem>();
        var apps = System.IO.Path.Combine(root, "apps");
        if (!Directory.Exists(apps)) return list;
        foreach (var dir in Directory.EnumerateDirectories(apps))
        {
            try
            {
                var name = System.IO.Path.GetFileName(dir);
                if (name == "scoop" || !Regex.IsMatch(name, @"^[\w.+-]+$")) continue;
                var cur = System.IO.Path.Combine(dir, "current");
                using var man = JsonDocument.Parse(File.ReadAllText(System.IO.Path.Combine(cur, "manifest.json")));
                using var ins = JsonDocument.Parse(File.ReadAllText(System.IO.Path.Combine(cur, "install.json")));
                if (ins.RootElement.TryGetProperty("hold", out var h) && h.ValueKind == JsonValueKind.True) continue;
                if (!ins.RootElement.TryGetProperty("bucket", out var bk) || bk.GetString() is not { Length: > 0 } bucket) continue;
                var bdir = System.IO.Path.Combine(bucketsRoot, "buckets", bucket);
                var file = new[] { System.IO.Path.Combine(bdir, "bucket", name + ".json"), System.IO.Path.Combine(bdir, name + ".json") }.FirstOrDefault(File.Exists);
                if (file == null) continue;
                using var latest = JsonDocument.Parse(File.ReadAllText(file));
                string a = man.RootElement.GetProperty("version").GetString(), b = latest.RootElement.GetProperty("version").GetString();
                if (PackageSources.Compare(a, b) >= 0) continue;
                var it = new UpdateItem { Title = name, PackageId = name, Source = "scoop", SourceText = "Scoop", Kind = "Programa", Glyph = "\uE7B8", Current = a, Available = b, Selectable = false,
                    Command = "scoop update " + name + (global ? " --global" : "") };
                it.Keys.Add("scoop:" + name.ToLowerInvariant());
                list.Add(it);
            }
            catch { } // pasta incompleta de um programa não impede os outros
        }
        return list;
    }
}

/// Junta as fontes em uma lista só, sem repetir o mesmo programa.
public static class PackageSources
{
    public const int UpgradeTimeout = 45 * 60 * 1000;
    public static readonly UpgradeResult Slow = new(Outcome.TimedOut, "Passou de 45 minutos e pode ainda estar instalando. Espere um pouco e procure de novo.");

    public static bool Any => Winget.Available || Choco.Available || Scoop.Available;

    /// Consulta todas as fontes ao mesmo tempo. A falha de uma vira aviso e não derruba as outras.
    public static async Task<(List<UpdateItem> items, List<SourceResult> sources)> Load()
    {
        static Task<SourceResult> Q(string name, Func<SourceResult> f) => Task.Run(() =>
        {
            try { return f(); } catch (Exception ex) { return new SourceResult { Name = name, Error = "não foi possível consultar: " + ex.Message }; }
        });
        var tasks = new List<Task<SourceResult>>();
        if (Winget.Available) tasks.Add(Q("winget", Winget.Outdated));
        if (Choco.Available) tasks.Add(Q("Chocolatey", Choco.Outdated));
        if (Scoop.Available) tasks.Add(Q("Scoop", Scoop.Outdated));
        var res = await Task.WhenAll(tasks);
        var installed = await Task.Run(Installed);
        return (Merge(res.SelectMany(r => r.Items), installed), res.ToList());
    }

    public static UpgradeResult Upgrade(UpdateItem it)
    {
        try { return it.Source == "choco" ? Choco.Upgrade(it) : Winget.Upgrade(it); }
        catch (Exception ex) { return new(Outcome.Failed, "Não foi possível abrir o gerenciador de programas.", ex.Message); }
    }

    // ================= repetidos =================
    /// Pares em que o id do Chocolatey não se parece com o do winget, mas o programa é o mesmo.
    static readonly Dictionary<string, (string winget, string name)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gh"] = ("GitHub.cli", "GitHub CLI"), ["vscode"] = ("Microsoft.VisualStudioCode", "Microsoft Visual Studio Code"),
        ["notepadplusplus"] = ("Notepad++.Notepad++", "Notepad++"), ["dotpeek"] = ("JetBrains.dotPeek", "JetBrains dotPeek"),
        ["k-litecodecpackmega"] = ("CodecGuide.K-LiteCodecPack.Mega", "K-Lite Mega Codec Pack"), ["powershell-core"] = ("Microsoft.PowerShell", "PowerShell"),
    };

    /// Finais de id que não identificam um programa sozinhos (GitHub.cli, Python.Launcher...).
    static readonly HashSet<string> Generic = new() { "app", "apps", "browser", "cli", "client", "code", "core", "desktop", "launcher", "office", "player", "reader", "runtime", "sdk", "server", "studio", "tools", "viewer" };

    static string Norm(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    static string Base(string chocoId) => Regex.Replace(chocoId, @"\.(install|portable)$", "", RegexOptions.IgnoreCase);
    /// "Notepad++ (64-bit x64)" → "Notepad++"; "WinRAR 7.01 (64-bit)" → "WinRAR".
    static string CleanName(string n) => Regex.Replace(Regex.Replace(n, @"\([^)]*\)", " "), @"(\s+(version|versão|versión))?\s+v?\d+(\.\d+)*\s*$", "", RegexOptions.IgnoreCase).Trim();

    /// O pacote do Chocolatey e o do winget são claramente o mesmo programa? Na dúvida, não.
    public static bool Same(string chocoId, string wingetId, string wingetName)
    {
        var b = Base(chocoId);
        if (Known.TryGetValue(b, out var k)) return k.winget.Equals(wingetId, StringComparison.OrdinalIgnoreCase);
        var key = Norm(b);
        if (key.Length < 3 || wingetId.Contains('…')) return false;
        var parts = wingetId.Split('.');
        if (key == Norm(wingetId)) return true; // googlechrome = Google.Chrome
        var tail = Norm(string.Concat(parts.Skip(1))); var name = Norm(wingetName);
        if (key == tail && !Generic.Contains(tail) && name.Contains(tail)) return true; // vlc = VideoLAN.VLC, python314 = Python.Python.3.14
        // nome igual, menos quando o id traz a linha da versão (Python 3.13 e 3.14 são programas separados)
        return !Generic.Contains(key) && !parts.Skip(1).Any(p => p.Length > 0 && p.All(char.IsDigit)) && key == Norm(CleanName(wingetName));
    }

    public static List<UpdateItem> Merge(IEnumerable<UpdateItem> all, IEnumerable<(string name, string version)> installed = null)
    {
        var items = all.ToList(); var inst = installed?.ToList() ?? new();
        var res = items.Where(i => i.Source != "choco" && i.Source != "scoop").ToList();
        var choco = items.Where(i => i.Source == "choco").ToList();
        // "x" só chama "x.install": vira um item, e os dois vão juntos no comando
        foreach (var i in choco.Where(i => i.PackageId.EndsWith(".install", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var meta = choco.FirstOrDefault(m => m.PackageId.Equals(Base(i.PackageId), StringComparison.OrdinalIgnoreCase));
            if (meta == null) continue;
            meta.Also.Add(i.PackageId); meta.Keys.AddRange(i.Keys); choco.Remove(i);
        }
        foreach (var c in choco)
        {
            var w = res.FirstOrDefault(x => x.Source != "choco" && x.Selectable && Same(c.PackageId, x.PackageId, x.Title));
            if (w != null) { w.Keys.AddRange(c.Keys); w.Extra = "Também no Chocolatey"; continue; }
            // o programa se atualizou sozinho ou pelo winget e o Chocolatey ainda anota a versão antiga
            var key = Base(c.PackageId); var want = Norm(Known.TryGetValue(key, out var k) ? k.name : key);
            if (want.Length >= 3 && inst.Any(p => Norm(CleanName(p.name)) == want && p.version.Any(char.IsDigit) && Compare(p.version, c.Available) >= 0)) continue;
            res.Add(c);
        }
        res.AddRange(items.Where(i => i.Source == "scoop"));
        return res.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// Compara versões número a número; o resto do texto só desempata.
    public static int Compare(string a, string b)
    {
        var x = Regex.Matches(a ?? "", @"\d+").Select(m => m.Value.TrimStart('0')).ToList(); var y = Regex.Matches(b ?? "", @"\d+").Select(m => m.Value.TrimStart('0')).ToList();
        for (int i = 0; i < Math.Max(x.Count, y.Count); i++)
        {
            string p = i < x.Count ? x[i] : "", q = i < y.Count ? y[i] : "";
            int c = p.Length != q.Length ? p.Length.CompareTo(q.Length) : string.CompareOrdinal(p, q);
            if (c != 0) return c;
        }
        return 0;
    }

    static List<(string name, string version)> Installed()
    {
        var list = new List<(string, string)>();
        foreach (var (hive, view) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Registry64) })
        {
            try
            {
                using var b = RegistryKey.OpenBaseKey(hive, view);
                using var r = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                foreach (var s in r?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    using var k = r.OpenSubKey(s);
                    if (k?.GetValue("DisplayName") is string n && k.GetValue("DisplayVersion") is string v) list.Add((n, v));
                }
            }
            catch { }
        }
        return list;
    }

    // ================= demonstração =================
    public static List<UpdateItem> DemoPrograms()
    {
        static UpdateItem I(string t, string id, string src, string cur, string av)
        {
            var it = new UpdateItem { Title = t, PackageId = id, Source = src, SourceText = src switch { "msstore" => "Microsoft Store", "choco" => "Chocolatey", "scoop" => "Scoop", _ => "winget" },
                Kind = "Programa", Glyph = "\uE7B8", Current = cur, Available = av, Selectable = src != "scoop", Command = src == "scoop" ? "scoop update " + id : null };
            it.Keys.Add(src + ":" + id.ToLowerInvariant());
            return it;
        }
        return Merge(new[]
        {
            I("7-Zip 24.08 (x64)", "7zip.7zip", "winget", "24.08", "25.01"), I("Mozilla Firefox (x64 pt-BR)", "Mozilla.Firefox", "winget", "142.0", "146.0"), I("VLC media player", "VideoLAN.VLC", "winget", "3.0.20", "3.0.21"),
            I("OpenAL", "CreativeTechnology.OpenAL", "winget", null, "1.1"), I("WhatsApp", "9NKSQGP7F2NH", "msstore", "2.2540.1", "2.2549.3"),
            I("vlc", "vlc", "choco", "3.0.20", "3.0.21"), I("ffmpeg", "ffmpeg", "choco", "7.1.0", "8.0.1"), I("ripgrep", "ripgrep", "scoop", "14.1.0", "15.1.0"),
        });
    }
}

/// Programas que a pessoa pediu para não ver mais (sempre ou só em uma versão). Arquivo próprio, ao lado das configurações.
public class IgnoredPackage
{
    public string Title { get; set; }
    public List<string> Keys { get; set; } = new();
    public string Version { get; set; } // null = qualquer versão
    [System.Text.Json.Serialization.JsonIgnore] public string Detail => Version == null ? "Todas as versões" : $"Só a versão {Version}";
}

public static class IgnoredPackages
{
    static string FilePath => System.IO.Path.Combine(AppSettings.Folder, "programas-ignorados.json");
    static List<IgnoredPackage> _list;
    public static List<IgnoredPackage> List => _list ??= Load();

    static List<IgnoredPackage> Load()
    {
        if (App.Demo) return new();
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<List<IgnoredPackage>>(File.ReadAllText(FilePath)) ?? new() : new(); } catch { return new(); }
    }

    public static bool Has(UpdateItem it) => Match(List, it);
    public static bool Match(IEnumerable<IgnoredPackage> list, UpdateItem it) =>
        list.Any(g => (g.Version == null || g.Version == it.Available) && g.Keys.Intersect(it.Keys, StringComparer.OrdinalIgnoreCase).Any());

    public static void Add(UpdateItem it, bool onlyThis)
    {
        List.RemoveAll(g => g.Keys.Intersect(it.Keys, StringComparer.OrdinalIgnoreCase).Any());
        List.Add(new IgnoredPackage { Title = it.Title, Keys = it.Keys.ToList(), Version = onlyThis ? it.Available : null });
        Save();
    }
    public static void Remove(IgnoredPackage g) { List.Remove(g); Save(); }

    static void Save()
    {
        if (App.Demo) return;
        Directory.CreateDirectory(AppSettings.Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(List));
    }
}

/// Página oficial de drivers do fabricante, pela placa de vídeo e pela marca do PC ou da placa-mãe.
public record DriverPage(string Part, string Brand, string Tool, string Url);

public static class DriverPages
{
    static DriverPage Gpu(string ven) => ven switch
    {
        "10DE" => new("Placa de vídeo", "NVIDIA", "NVIDIA App", "https://www.nvidia.com/en-us/software/nvidia-app/"),
        "1002" => new("Placa de vídeo", "AMD", "AMD Software: Adrenalin Edition", "https://www.amd.com/en/support/download/drivers.html"),
        "8086" => new("Placa de vídeo", "Intel", "Intel Driver & Support Assistant", "https://www.intel.com/content/www/us/en/support/detect.html"),
        _ => null
    };

    static readonly (string rx, string brand, string tool, string url)[] Makers =
    {
        (@"^(dell|alienware)\b", "Dell", "SupportAssist", "https://www.dell.com/support/home/"),
        (@"^(hp|hewlett-packard)\b", "HP", "HP Support Assistant", "https://support.hp.com/drivers"),
        (@"^lenovo\b", "Lenovo", "Lenovo Vantage", "https://www.lenovo.com/us/en/software/vantage"),
        (@"^asus", "ASUS", "Central de downloads", "https://www.asus.com/support/download-center/"),
        (@"^(micro-star|msi\b)", "MSI", "Central de downloads", "https://www.msi.com/support/download"),
        (@"^gigabyte\b", "Gigabyte", "Central de downloads", "https://www.gigabyte.com/Support/Consumer/Download"),
        (@"^acer\b", "Acer", "Drivers e manuais", "https://www.acer.com/us-en/support/drivers-and-manuals"),
        (@"^samsung\b", "Samsung", "Central de downloads", "https://www.samsung.com/us/support/downloads/"),
    };

    public static List<DriverPage> For(IEnumerable<string> gpuPnpIds, string pcMaker, string boardMaker)
    {
        var list = gpuPnpIds.Select(p => Regex.Match(p ?? "", @"VEN_([0-9A-F]{4})", RegexOptions.IgnoreCase)).Where(m => m.Success)
            .Select(m => Gpu(m.Groups[1].Value.ToUpperInvariant())).Where(p => p != null).Distinct().ToList();
        // PC montado: a marca do computador costuma vir vazia ou genérica, e vale a da placa-mãe
        foreach (var (maker, part) in new[] { (pcMaker, "Computador"), (boardMaker, "Placa-mãe") })
        {
            var m = Makers.FirstOrDefault(x => Regex.IsMatch((maker ?? "").Trim(), x.rx, RegexOptions.IgnoreCase));
            if (m.url == null) continue;
            list.Add(new DriverPage(part == "Computador" && (maker ?? "").Trim() == (boardMaker ?? "").Trim() && m.brand is "Gigabyte" or "MSI" or "ASUS" ? "Computador ou placa-mãe" : part, m.brand, m.tool, m.url));
            break;
        }
        return list;
    }

    public static List<DriverPage> Detect()
    {
        if (App.Demo) return For(new[] { @"PCI\VEN_10DE&DEV_2882" }, "ASUSTeK COMPUTER INC.", "ASUSTeK COMPUTER INC.");
        string First(string cls) => Shell.Wmi($"SELECT Manufacturer FROM {cls}").Select(o => o["Manufacturer"] as string).FirstOrDefault();
        return For(Shell.Wmi("SELECT PNPDeviceID FROM Win32_VideoController").Select(o => o["PNPDeviceID"] as string), First("Win32_ComputerSystem"), First("Win32_BaseBoard"));
    }
}
