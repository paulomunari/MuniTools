using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MuniTools;

public enum ScanLevel { None, Good, Fixed, Warn, Bad, Unknown, Stopped }

/// Resultado de uma etapa: o que foi achado e o próximo passo (se houver).
public record StepResult(ScanLevel Level, string Text, string Next = null);

public record DefenderState(bool Ok, string Why);
public record ScanDisk(string Letter, string Label, long Size, bool System)
{
    public string Text => $"{Letter}{(string.IsNullOrWhiteSpace(Label) ? "" : "  " + Label)}  ({Util.Size(Size)})";
}
public record ThreatInfo(string Name, string Where, DateTime Date, bool Pending);

public enum SfcVerdict { Unknown, Clean, Fixed, NotFixed, StoreDamaged, RestartPending, Busy, NoService }

/// Verificações do próprio Windows (Defender, DISM, SFC e chkdsk) e a leitura correta dos resultados delas.
public static class Scans
{
    [DllImport("kernel32.dll")] static extern int GetOEMCP();
    [DllImport("kernel32.dll")] static extern int GetACP();

    static int _busy;
    /// Só uma verificação por vez no programa inteiro.
    public static bool TryBegin() => Interlocked.CompareExchange(ref _busy, 1, 0) == 0;
    public static bool Busy => Volatile.Read(ref _busy) != 0;
    public static void End() => Interlocked.Exchange(ref _busy, 0);

    public static readonly bool IsAdmin = CheckAdmin();
    static bool CheckAdmin() { try { using var id = WindowsIdentity.GetCurrent(); return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; } }

    static string Sys(string exe) => Path.Combine(Environment.SystemDirectory, exe);
    static string PowerShell => Sys(@"WindowsPowerShell\v1.0\powershell.exe");
    public static string SystemDisk => Path.GetPathRoot(Environment.SystemDirectory)[..2].ToUpperInvariant();

    /// Outro SFC, DISM ou chkdsk já aberto (na tela Reparar ou num Prompt)?
    static bool AlreadyRunning(string name)
    {
        var l = Process.GetProcessesByName(name);
        foreach (var p in l) p.Dispose();
        return l.Length > 0;
    }

    // ================= execução =================
    static Encoding Oem() => Page(GetOEMCP());
    static Encoding Page(int cp)
    {
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); return Encoding.GetEncoding(cp); } catch { return Encoding.UTF8; }
    }

    /// Roda um comando e entrega as linhas; progresso com \r chega com replace=true. Cancelar encerra a árvore do processo.
    public static Task<(int code, string text)> Run(string exe, string[] args, Action<string, bool> line, CancellationToken ct, Encoding enc = null) => Task.Run(() =>
    {
        ct.ThrowIfCancellationRequested();
        var psi = new ProcessStartInfo(exe) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.StandardOutputEncoding = psi.StandardErrorEncoding = enc ?? Oem();
        foreach (var a in args) psi.ArgumentList.Add(a);
        var all = new StringBuilder();
        void Emit(string s, bool replace) { s = s.TrimEnd(); if (s.Length == 0) return; lock (all) all.AppendLine(s); line(s, replace); }
        using var p = Process.Start(psi);
        p.StandardInput.Close(); // se o comando perguntar algo, não fica esperando para sempre
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) Emit(e.Data.Replace("\0", ""), false); };
        p.BeginErrorReadLine();
        using (ct.Register(() => { try { p.Kill(true); } catch { } }))
        {
            var sb = new StringBuilder(); int c; bool cr = false, over = false;
            while ((c = p.StandardOutput.Read()) >= 0)
            {
                char ch = (char)c;
                if (ch is '\0' or '\uFEFF') continue;
                if (ch == '\r') { cr = true; continue; }
                if (ch == '\n') { Emit(sb.ToString(), over); sb.Clear(); cr = over = false; continue; }
                if (cr) { if (sb.Length > 0) { Emit(sb.ToString(), over); over = true; } sb.Clear(); cr = false; }
                sb.Append(ch);
            }
            if (sb.Length > 0) Emit(sb.ToString(), over);
            p.WaitForExit();
        }
        ct.ThrowIfCancellationRequested();
        lock (all) return (p.ExitCode, all.ToString());
    });

    static readonly Regex Pct = new(@"(\d{1,3})(?:[.,]\d+)?\s*%");
    /// Porcentagem da linha. O chkdsk mostra a da fase e depois a total: vale a última.
    public static int? Percent(string l)
    {
        var m = Pct.Matches(l);
        return m.Count > 0 && int.TryParse(m[^1].Groups[1].Value, out int v) && v <= 100 ? v : null;
    }

    static string Flat(string s) => Regex.Replace(s ?? "", @"\s+", " ").ToLowerInvariant();
    static bool Has(string t, params string[] any) => any.Any(t.Contains);

    // ================= Microsoft Defender =================
    /// MpCmdRun mais novo: a pasta Platform tem uma subpasta por versão ("4.18.26100.4-0").
    public static string MpCmd()
    {
        var best = NewestPlatform(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows Defender\Platform"));
        if (best != null) return best;
        var old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Windows Defender\MpCmdRun.exe");
        return File.Exists(old) ? old : null;
    }

    public static string NewestPlatform(string root)
    {
        try
        {
            return new DirectoryInfo(root).GetDirectories()
                .Select(d => (exe: Path.Combine(d.FullName, "MpCmdRun.exe"), v: PlatformVersion(d.Name)))
                .Where(x => x.v != null && File.Exists(x.exe)).OrderByDescending(x => x.v.Value.v).ThenByDescending(x => x.v.Value.rev).Select(x => x.exe).FirstOrDefault();
        }
        catch { return null; }
    }

    static (Version v, int rev)? PlatformVersion(string name)
    {
        var p = name.Split('-');
        return Version.TryParse(p[0], out var v) ? (v, p.Length > 1 && int.TryParse(p[1], out int r) ? r : 0) : null;
    }

    public static DefenderState Defender()
    {
        if (App.Demo) return new(true, null);
        if (MpCmd() == null) return new(false, "O Microsoft Defender não está instalado neste Windows.");
        bool? service = null, av = null; string mode = null;
        foreach (var o in Shell.Wmi("SELECT * FROM MSFT_MpComputerStatus", @"root\Microsoft\Windows\Defender"))
            try { service = o["AMServiceEnabled"] as bool?; av = o["AntivirusEnabled"] as bool?; mode = o["AMRunningMode"]?.ToString(); } catch { }
        // no modo passivo (outro antivírus no comando) o Defender ainda verifica quando alguém pede
        bool passive = mode != null && (mode.Contains("Passive", StringComparison.OrdinalIgnoreCase) || mode.Contains("EDR", StringComparison.OrdinalIgnoreCase));
        if (service == true && (av == true || passive)) return new(true, null);
        string other = null;
        foreach (var o in Shell.Wmi("SELECT displayName, productState FROM AntiVirusProduct", @"root\SecurityCenter2"))
            try
            {
                var n = o["displayName"]?.ToString();
                if (n != null && !n.Contains("Defender", StringComparison.OrdinalIgnoreCase) && ((Convert.ToInt32(o["productState"]) >> 12) & 0xF) == 1) other = n;
            }
            catch { }
        if (other != null) return new(false, $"O antivírus deste PC é o {other}, e por isso o Defender está desligado. Faça a verificação de vírus por ele.");
        return new(false, service == null ? "Não foi possível falar com o Microsoft Defender. O serviço dele pode estar desligado."
            : "O Microsoft Defender está desligado. Ligue a proteção na Segurança do Windows para verificar vírus.");
    }

    /// tipo: 1 rápida, 2 completa, 3 pasta ou disco escolhido.
    public static string[] VirusArgs(int type, string path) =>
        type == 3 ? new[] { "-Scan", "-ScanType", "3", "-File", path } : new[] { "-Scan", "-ScanType", type.ToString() };

    public static async Task<StepResult> Virus(int type, string path, Action<string, bool> line, CancellationToken ct)
    {
        var exe = MpCmd();
        if (exe == null) return new(ScanLevel.Unknown, "O Microsoft Defender não está instalado neste Windows.");
        if (type == 3 && !Directory.Exists(path)) return new(ScanLevel.Unknown, "A pasta escolhida não existe mais.", "Escolha outra pasta e verifique de novo.");
        var start = DateTime.Now;
        try
        {
            var (code, text) = await Run(exe, VirusArgs(type, path), line, ct);
            var found = await Task.Run(() => Threats(start.AddSeconds(-5)));
            return VirusResult(code, text, found);
        }
        catch (OperationCanceledException) when (type != 3)
        {
            // quem verifica é o serviço do Defender: encerrar o MpCmdRun não basta
            using var limit = new CancellationTokenSource(20000);
            try { await Run(exe, new[] { "-Scan", "-Cancel" }, line, limit.Token); } catch { }
            throw;
        }
    }

    /// Códigos documentados: 0 = nada achado, ou achado e já tratado; 2 = ameaça não tratada ou erro na verificação.
    /// found: ameaças registradas desde o início, ou null se o histórico não pôde ser lido.
    public static StepResult VirusResult(int code, string text, List<ThreatInfo> found)
    {
        int pending = found?.Count(f => f.Pending) ?? 0, total = found?.Count ?? 0;
        if (pending > 0)
            return new(ScanLevel.Bad, L.N(pending, "{0} ameaça ainda não foi resolvida.", "{0} ameaças ainda não foram resolvidas."), "Abra a Segurança do Windows e escolha o que fazer com cada ameaça.");
        if (code == 0)
        {
            if (Has(Flat(text), "was skipped", "foi ignorad", "se omiti"))
                return new(ScanLevel.Unknown, "O Defender pulou este local, que está na lista de exclusões dele.", "Confira as exclusões na Segurança do Windows.");
            if (total > 0) return new(ScanLevel.Warn, L.N(total, "{0} ameaça encontrada e já tratada pelo Defender.", "{0} ameaças encontradas e já tratadas pelo Defender."), "Reinicie o PC e faça uma verificação completa, para confirmar que não sobrou nada.");
            return found == null ? new(ScanLevel.Good, "Nenhuma ameaça pendente. Não foi possível ler o histórico para saber se alguma foi tratada agora.")
                                 : new(ScanLevel.Good, "Nenhuma ameaça encontrada.");
        }
        if (code == 2) return new(ScanLevel.Unknown, "O Defender avisou que achou algo não resolvido ou que a verificação falhou, sem dizer qual dos dois.", "Abra a Segurança do Windows, veja o histórico de proteção e verifique de novo.");
        return new(ScanLevel.Unknown, $"A verificação de vírus não terminou (código {code}).", "Tente de novo. Se repetir, use a Segurança do Windows.");
    }

    /// Mesmos dados de Get-MpThreatDetection e Get-MpThreat. Com since, só o que mudou desde então; sem, só o que está pendente.
    public static List<ThreatInfo> Threats(DateTime? since)
    {
        const string ns = @"root\Microsoft\Windows\Defender";
        try
        {
            var names = new Dictionary<string, string>(); var active = new HashSet<string>();
            using (var s = new ManagementObjectSearcher(ns, "SELECT * FROM MSFT_MpThreat"))
                foreach (ManagementObject o in s.Get()) { var id = o["ThreatID"]?.ToString() ?? ""; names[id] = o["ThreatName"]?.ToString(); if (o["IsActive"] is true) active.Add(id); }
            var list = new List<ThreatInfo>();
            using (var s = new ManagementObjectSearcher(ns, "SELECT * FROM MSFT_MpThreatDetection"))
                foreach (ManagementObject o in s.Get())
                {
                    var id = o["ThreatID"]?.ToString() ?? "";
                    DateTime first = Date(o["InitialDetectionTime"]), last = Date(o["LastThreatStatusChangeTime"]);
                    if (last < first) last = first;
                    bool pend = IsPending(Convert.ToInt32(o["ThreatStatusID"] ?? 0), active.Contains(id));
                    if (since is DateTime t ? last < t : !pend) continue;
                    var res = (o["Resources"] as string[] ?? Array.Empty<string>()).Select(CleanResource).Distinct().ToList();
                    list.Add(new(names.GetValueOrDefault(id) ?? "ID " + id, string.Join("\n", res.Take(3)), last, pend));
                }
            return list.OrderByDescending(x => x.Pending).ThenByDescending(x => x.Date).ToList();
        }
        catch { return null; }
    }

    static DateTime Date(object o) { try { return o is string s ? ManagementDateTimeConverter.ToDateTime(s) : DateTime.MinValue; } catch { return DateTime.MinValue; } }

    /// ThreatStatusID: 1 detectada; 2 limpa; 3 quarentena; 4 removida; 5 permitida; 6 bloqueada; 100 em diante, a ação falhou.
    public static bool IsPending(int status, bool active) => status is 1 or >= 100 || (status == 0 && active);

    /// "file:_C:\x.exe" vira "C:\x.exe"
    public static string CleanResource(string r) => Regex.Replace(r ?? "", @"^[a-zA-Z]+:_", "");

    /// Verificação offline: o Windows reinicia sozinho para fazê-la. Devolve o erro, ou null se foi aceita.
    public static async Task<string> OfflineScan()
    {
        var (code, text) = await Run(PowerShell, new[] { "-NoProfile", "-NonInteractive", "-Command", "[Console]::OutputEncoding=[Text.Encoding]::UTF8; try { Start-MpWDOScan -ErrorAction Stop } catch { $_.Exception.Message; exit 1 }" }, (_, _) => { }, default, Encoding.UTF8);
        return code == 0 ? null : text.Trim().Length > 0 ? text.Trim() : $"Código {code}";
    }

    // ================= DISM =================
    static string[] DismArgs(string action) => new[] { "/English", "/Online", "/Cleanup-Image", action, "/NoRestart" };

    public static async Task<StepResult> Dism(bool deep, Action<string, bool> line, Action repairing, CancellationToken ct)
    {
        if (AlreadyRunning("Dism")) return Occupied("DISM");
        var exe = Sys("Dism.exe");
        var (code, text) = await Run(exe, DismArgs(deep ? "/ScanHealth" : "/CheckHealth"), line, ct);
        var r = DismCheck(code, text, deep);
        if (r != null) return r;
        repairing();
        (code, text) = await Run(exe, DismArgs("/RestoreHealth"), line, ct);
        return DismRestore(code, text);
    }

    /// Lê a saída em inglês (o DISM aceita /English em qualquer Windows). Devolve null quando há dano e ele pode ser consertado.
    public static StepResult DismCheck(int code, string text, bool deep)
    {
        var t = Flat(text);
        if (code == 0)
        {
            if (Has(t, "no component store corruption detected"))
                return deep ? new(ScanLevel.Good, "Nenhum dano na imagem do Windows.")
                            : new(ScanLevel.Good, "Nenhum dano registrado antes. A verificação rápida só lê esse registro.");
            if (Has(t, "component store cannot be repaired", "component store is not repairable"))
                return new(ScanLevel.Bad, "A imagem do Windows está danificada e o DISM não consegue consertar.", "Faça backup dos seus arquivos e reinstale o Windows mantendo os arquivos pessoais.");
            if (Has(t, "component store is repairable")) return null;
        }
        return DismFail(code, t, "O DISM não informou o estado da imagem do Windows.");
    }

    public static StepResult DismRestore(int code, string text)
    {
        var t = Flat(text);
        if (code is 0 or 3010 && Has(t, "restore operation completed successfully"))
            return new(ScanLevel.Fixed, "A imagem do Windows estava danificada e foi consertada.", "Reinicie o PC.");
        return DismFail(code, t, "O DISM terminou sem confirmar o conserto da imagem do Windows.");
    }

    static StepResult DismFail(int code, string t, string noInfo)
    {
        if (code == 740) return NeedAdmin;
        var hex = Regex.Match(t, @"0x[0-9a-f]{8}").Value;
        if (hex.Length == 0 && code != 0) hex = "0x" + code.ToString("x8");
        if (hex is "0x800f081f" or "0x800f0906" or "0x800f0907")
            return new(ScanLevel.Bad, "A imagem do Windows está danificada, e os arquivos para o conserto não foram encontrados.", "Confira a internet e o Windows Update e verifique de novo.");
        if (code == 0) return new(ScanLevel.Unknown, noInfo, "Veja os detalhes técnicos e tente de novo.");
        return new(ScanLevel.Unknown, $"O DISM não terminou (erro {hex}).", "Reinicie o PC e tente de novo.");
    }

    // ================= SFC =================
    /// parts recebe quantas partes já foram conferidas, contadas pelo CBS.log: o SFC só escreve a porcentagem no final.
    public static async Task<StepResult> Sfc(Action<string, bool> line, CancellationToken ct, Action<int> parts = null)
    {
        if (AlreadyRunning("sfc")) return Occupied("SFC");
        var start = DateTime.Now;
        using var done = new CancellationTokenSource();
        var watch = parts == null ? Task.CompletedTask : Task.Run(() => SfcParts(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Logs\CBS\CBS.log"), parts, done.Token));
        int code; string text;
        try { (code, text) = await Run(Sys("sfc.exe"), new[] { "/scannow" }, line, ct, Encoding.Unicode); }
        finally { done.Cancel(); await watch; }
        var sr = await Task.Run(() => SrLines(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Logs\CBS"), start));
        var (v, files) = SfcParse(code, text, sr);
        if (files.Count > 0) line("CBS.log: " + string.Join(", ", files.Take(20)), false);
        return SfcResult(v, code);
    }

    static readonly Regex Verifying = new(@"\[SR\] Verifying (\d+)");
    /// Lê só o que for acrescentado ao log a partir de agora e soma as partes conferidas.
    public static async Task SfcParts(string log, Action<int> parts, CancellationToken stop, int every = 1000)
    {
        long pos = 0; int total = 0; var rest = "";
        try { pos = new FileInfo(log).Length; } catch { }
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(every, stop); } catch (OperationCanceledException) { return; }
            try
            {
                using var f = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (f.Length < pos) { pos = 0; rest = ""; } // o Windows começou um log novo
                if (f.Length == pos) continue;
                f.Position = pos;
                var buf = new byte[Math.Min(f.Length - pos, 8 << 20)]; int n = f.Read(buf, 0, buf.Length); pos += n;
                var t = rest + Encoding.UTF8.GetString(buf, 0, n); int cut = t.LastIndexOf('\n') + 1; rest = t[cut..];
                int add = Verifying.Matches(t[..cut]).Sum(m => int.Parse(m.Groups[1].Value));
                if (add > 0) parts(total += add);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// Linhas [SR] do CBS.log desde o início da verificação. São sempre em inglês, em qualquer idioma do Windows.
    public static List<string> SrLines(string folder, DateTime since)
    {
        var list = new List<string>();
        since = since.AddSeconds(-2);
        try
        {
            // durante a verificação o Windows pode trocar o CBS.log por um CbsPersist_*.log
            foreach (var f in new DirectoryInfo(folder).GetFiles("Cbs*.log").Where(f => f.LastWriteTime >= since).OrderBy(f => f.LastWriteTime))
                try
                {
                    using var r = new StreamReader(new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                    while (r.ReadLine() is string l)
                        if (l.Contains("[SR]") && l.Length > 19 && DateTime.TryParseExact(l[..19], "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) && d >= since) list.Add(l);
                }
                catch { }
        }
        catch { }
        return list;
    }

    static readonly Regex Cannot = new(@"Cannot repair member file\s*(?:\[[^\]]*\])?\s*['""]([^'""]+)['""]", RegexOptions.IgnoreCase);
    static readonly Regex Repairing = new(@"\[SR\] Repairing (\d+) components?", RegexOptions.IgnoreCase);

    /// Junta o texto do SFC (muda com o idioma) e o CBS.log (sempre igual). Se discordarem, vale o pior.
    public static (SfcVerdict verdict, List<string> files) SfcParse(int code, string text, List<string> sr)
    {
        var failed = sr.Select(l => Cannot.Match(l)).Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        failed.RemoveAll(f => sr.Any(l => l.Contains("[SR] Repaired file", StringComparison.OrdinalIgnoreCase) && l.Contains(f, StringComparison.OrdinalIgnoreCase)));
        var counts = sr.Select(l => Repairing.Match(l)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).ToList();
        bool finished = sr.Any(l => l.Contains("[SR] Repair complete", StringComparison.OrdinalIgnoreCase));
        var log = failed.Count > 0 ? SfcVerdict.NotFixed
            : code != 0 || !finished || counts.Count == 0 ? SfcVerdict.Unknown
            : counts.Any(c => c > 0) ? SfcVerdict.Fixed : SfcVerdict.Clean;

        var t = Flat(text);
        var said = Has(t, "metadados do componente", "component metadata", "component store metadata", "metadatos de") ? SfcVerdict.StoreDamaged
            : Has(t, "não conseguiu corrigir", "não pôde corrigir", "unable to fix", "no pudo corregir", "no pudo reparar") ? SfcVerdict.NotFixed
            : Has(t, "reparou com êxito", "reparou-os com êxito", "successfully repaired", "reparó correctamente") ? SfcVerdict.Fixed
            : Has(t, "não encontrou nenhuma violação", "did not find any integrity", "no encontró ninguna infracción", "no encontró infracciones") ? SfcVerdict.Clean
            : Has(t, "reparo de sistema pendente", "reparo do sistema pendente", "system repair pending", "reparación del sistema pendiente") ? SfcVerdict.RestartPending
            : Has(t, "há outro serviço ou operação", "another servicing or repair operation", "otra operación de mantenimiento o reparación") ? SfcVerdict.Busy
            : Has(t, "iniciar o serviço de reparo", "start the repair service", "iniciar el servicio de reparación") ? SfcVerdict.NoService : SfcVerdict.Unknown;

        var v = said == SfcVerdict.Unknown ? log
            : said is SfcVerdict.Clean or SfcVerdict.Fixed && log == SfcVerdict.NotFixed ? SfcVerdict.NotFixed
            : said == SfcVerdict.Clean && log == SfcVerdict.Fixed ? SfcVerdict.Fixed : said;
        return (v, failed);
    }

    public static StepResult SfcResult(SfcVerdict v, int code) => v switch
    {
        SfcVerdict.Clean => new(ScanLevel.Good, "Nenhum arquivo do sistema corrompido."),
        SfcVerdict.Fixed => new(ScanLevel.Fixed, "Havia arquivos do sistema corrompidos, e eles foram consertados.", "Reinicie o PC."),
        SfcVerdict.NotFixed => new(ScanLevel.Bad, "Alguns arquivos do sistema estão corrompidos e não puderam ser consertados.", "Verifique a imagem do Windows (DISM, modo completo), reinicie e repita os arquivos do sistema."),
        SfcVerdict.StoreDamaged => new(ScanLevel.Warn, "O SFC não garante o resultado, porque a cópia de segurança do Windows está danificada.", "Verifique a imagem do Windows (DISM, modo completo) e repita os arquivos do sistema."),
        SfcVerdict.RestartPending => new(ScanLevel.Unknown, "O Windows tem um reparo pendente e precisa reiniciar antes.", "Reinicie o PC e verifique de novo."),
        SfcVerdict.Busy => Occupied("SFC"),
        SfcVerdict.NoService => new(ScanLevel.Unknown, "O serviço de reparo do Windows não abriu.", "Reinicie o PC e verifique de novo."),
        _ => new(ScanLevel.Unknown, $"O SFC terminou (código {code}), mas não foi possível confirmar o resultado.", "Veja os detalhes técnicos e tente de novo."),
    };

    // ================= chkdsk =================
    public static List<ScanDisk> Disks()
    {
        if (App.Demo) return new() { new("C:", "Windows", 511L << 30, true), new("D:", "Dados", 1863L << 30, false) };
        var list = new List<ScanDisk>();
        foreach (var d in DriveInfo.GetDrives())
            try
            {
                if (d.DriveType == DriveType.Fixed && d.IsReady && d.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
                    list.Add(new(d.Name[..2].ToUpperInvariant(), d.VolumeLabel, d.TotalSize, d.Name[..2].Equals(SystemDisk, StringComparison.OrdinalIgnoreCase)));
            }
            catch { }
        return list.OrderByDescending(d => d.System).ThenBy(d => d.Letter).ToList();
    }

    /// Estado que o Windows guarda do volume: 0 saudável, 1 precisa verificar, 2 reparo pontual, 3 reparo completo. null: não deu para ler.
    public static int? VolumeHealth(string letter)
    {
        foreach (var o in Shell.Wmi("SELECT * FROM MSFT_Volume", @"root\Microsoft\Windows\Storage"))
            try { if (Convert.ToChar(o["DriveLetter"]) == letter[0]) return Convert.ToInt32(o["HealthStatus"]); } catch { }
        return null;
    }

    public static async Task<StepResult> Disk(string letter, Action<string, bool> line, CancellationToken ct)
    {
        if (AlreadyRunning("chkdsk")) return Occupied("chkdsk");
        var (code, _) = await Run(Sys("chkdsk.exe"), new[] { letter, "/scan" }, line, ct, Page(GetACP())); // fora do console, o chkdsk escreve em ANSI, não em OEM
        return DiskResult(letter, code, await Task.Run(() => VolumeHealth(letter)));
    }

    /// Códigos documentados: 0 sem erros; 1 erros corrigidos; 2 só limpeza opcional; 3 não verificou ou não corrigiu.
    /// O 3 junta "tem erro" e "não deu para verificar": quem separa é o estado do volume.
    public static StepResult DiskResult(string disk, int code, int? health)
    {
        const string next = "Copie os arquivos importantes e agende o reparo do disco na tela Verificação completa.";
        if (health is 2 or 3) return new(ScanLevel.Bad, $"O disco {disk} tem erros que só podem ser consertados fora de uso.", next);
        if (code is 0 or 2)
            return health == 1 ? new(ScanLevel.Warn, $"O chkdsk não achou erros, mas o Windows ainda pede outra verificação do disco {disk}.", next)
                               : new(ScanLevel.Good, $"Nenhum erro no sistema de arquivos do disco {disk}.");
        if (code == 1) return new(ScanLevel.Fixed, $"O disco {disk} tinha erros, e eles foram consertados.");
        return new(ScanLevel.Unknown, $"O disco {disk} não foi verificado por completo, ou restaram erros (código {code}).", "Feche os programas e verifique de novo. Se repetir, agende o reparo do disco.");
    }

    // ================= reparo do disco na inicialização =================
    public static List<string> Scheduled()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager");
            return ScheduledIn(k?.GetValue("BootExecute") as string[] ?? Array.Empty<string>());
        }
        catch { return new(); }
    }

    /// Discos com reparo marcado no BootExecute ("autocheck autochk /p \??\C:"). A linha padrão, com *, não conta.
    public static List<string> ScheduledIn(string[] lines) =>
        lines.Where(l => l.Contains("autochk", StringComparison.OrdinalIgnoreCase))
            .SelectMany(l => Regex.Matches(l, @"\\\?\?\\([A-Za-z]:)").Select(m => m.Groups[1].Value.ToUpperInvariant())).Distinct().ToList();

    /// Agenda pelo método documentado Win32_LogicalDisk.Chkdsk, que não faz pergunta nenhuma (o chkdsk /f espera S ou Y conforme o idioma)
    /// e repara de verdade na reinicialização (o chkntfs /c só age se o Windows já tiver marcado o disco com problema).
    /// Nunca força a desmontagem. 0: reparado agora; 1: agendado; outros: falhou.
    public static int ScheduleRepair(string letter)
    {
        using var disk = new ManagementObject(@"root\cimv2", $"Win32_LogicalDisk.DeviceID='{letter}'", null);
        using var p = disk.GetMethodParameters("Chkdsk");
        p["FixErrors"] = true; p["VigorousIndexCheck"] = false; p["SkipFolderCycle"] = false;
        p["ForceDismount"] = false; p["RecoverBadSectors"] = false; p["OKToRunAtBootUp"] = true;
        using var r = disk.InvokeMethod("Chkdsk", p, null);
        return Convert.ToInt32(r["ReturnValue"]);
    }

    /// Cancela os agendamentos: chkntfs /d devolve o padrão do Windows. Confere no registro se saiu mesmo.
    public static async Task<bool> CancelRepair()
    {
        await Run(Sys("chkntfs.exe"), new[] { "/d" }, (_, _) => { }, default);
        return Scheduled().Count == 0;
    }

    // ================= comuns =================
    public static StepResult NeedAdmin => new(ScanLevel.Unknown, "Esta etapa precisa de permissão de administrador.", "Feche o MuniTools e abra de novo como administrador.");
    static StepResult Occupied(string tool) => new(ScanLevel.Unknown, $"O {tool} já está em uso por outra tela ou programa.", "Espere terminar e verifique de novo.");
}
