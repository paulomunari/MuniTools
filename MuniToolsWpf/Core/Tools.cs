using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MuniTools;

public static class Shell
{
    /// Roda um comando e entrega a saída linha a linha (progresso com \r chega com replace=true).
    public static Task<int> Stream(string exe, string args, Action<string, bool> line, Encoding enc = null, CancellationToken ct = default) => Task.Run(() =>
    {
        var psi = new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = enc ?? Encoding.UTF8 };
        using var p = Process.Start(psi);
        p.ErrorDataReceived += (_, _) => { }; p.BeginErrorReadLine();
        using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
        var sb = new StringBuilder(); int c; bool cr = false;
        var r = p.StandardOutput;
        while ((c = r.Read()) >= 0)
        {
            char ch = (char)c;
            if (ch == '\0') continue;
            if (ch == '\r') { cr = true; continue; }
            if (ch == '\n') { line(sb.ToString(), false); sb.Clear(); cr = false; continue; }
            if (cr) { if (sb.Length > 0) line(sb.ToString(), true); sb.Clear(); cr = false; }
            sb.Append(ch);
        }
        if (sb.Length > 0) line(sb.ToString(), false);
        p.WaitForExit();
        return p.ExitCode;
    });

    /// Saída de comandos de console em UTF-8 (chcp 65001), para acentos corretos.
    public static string Utf8(string command)
    {
        var psi = new ProcessStartInfo("cmd.exe", "/c chcp 65001 >nul & " + command) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        using var p = Process.Start(psi); var s = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return s;
    }

    public static string Ps(string script)
    {
        var full = "[Console]::OutputEncoding=[Text.Encoding]::UTF8; $ProgressPreference='SilentlyContinue'; " + script;
        var b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
        var psi = new ProcessStartInfo("powershell", "-NoProfile -NonInteractive -EncodedCommand " + b64) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        using var p = Process.Start(psi); var s = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return s;
    }

    public static List<ManagementObject> Wmi(string query, string scope = @"root\cimv2")
    {
        var list = new List<ManagementObject>();
        try { using var s = new ManagementObjectSearcher(scope, query); foreach (ManagementObject o in s.Get()) list.Add(o); } catch { }
        return list;
    }
}

// ================= Backup =================
public record RestorePoint(uint Seq, string Desc, DateTime Date);

public static class Backup
{
    public static List<RestorePoint> Points()
    {
        if (App.Demo) return Demo.Points();
        var list = Shell.Wmi("SELECT * FROM SystemRestore", @"root\default")
            .Select(o => new RestorePoint(Convert.ToUInt32(o["SequenceNumber"]), (string)o["Description"], ManagementDateTimeConverter.ToDateTime((string)o["CreationTime"])))
            .ToList();
        if (list.Count == 0)
        {
            var txt = Shell.Ps("Get-ComputerRestorePoint | ForEach-Object { \"$($_.SequenceNumber)|$($_.ConvertToDateTime($_.CreationTime).ToString('o'))|$($_.Description)\" }");
            foreach (var l in txt.Split('\n'))
            {
                var p = l.Trim().Split('|', 3);
                if (p.Length == 3 && uint.TryParse(p[0], out var seq) && DateTime.TryParse(p[1], out var d)) list.Add(new RestorePoint(seq, p[2], d));
            }
        }
        return list.OrderByDescending(p => p.Date).ToList();
    }

    /// Proteção do sistema ligada no disco C:?
    public static bool ProtectionOn()
    {
        if (App.Demo) return true;
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore");
            return Convert.ToInt32(k?.GetValue("RPSessionInterval") ?? 0) != 0;
        }
        catch { return true; }
    }

    public static void OpenRestore() { try { Process.Start(new ProcessStartInfo("rstrui.exe") { UseShellExecute = true }); } catch { } }

    public static (int count, string folder) ExportDrivers(string folder)
    {
        var dest = Path.Combine(folder, "Drivers " + DateTime.Now.ToString("yyyy-MM-dd HH-mm"));
        Directory.CreateDirectory(dest);
        Util.Run("pnputil.exe", $"/export-driver * \"{dest}\"");
        return (Directory.GetFiles(dest, "*.inf", SearchOption.AllDirectories).Length, dest);
    }
}

// ================= Dispositivos =================
public record DeviceProblem(string Name, int Code, string Meaning, string Id);

public static class Devices
{
    static string Meaning(int c) => c switch
    {
        1 or 18 or 28 => "Sem driver instalado.",
        10 => "Não consegue iniciar. Normalmente o driver está errado ou corrompido.",
        22 => "Desativado manualmente.",
        24 => "Não foi detectado corretamente.",
        31 => "O driver não carregou.",
        39 => "Driver corrompido ou ausente.",
        43 => "O Windows parou o dispositivo porque ele relatou um problema.",
        _ => $"Problema código {c}."
    };

    public static List<DeviceProblem> Problems() => App.Demo ? new() : Shell.Wmi("SELECT Name, ConfigManagerErrorCode, DeviceID FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0")
        .Select(o => { int c = Convert.ToInt32(o["ConfigManagerErrorCode"]); return new DeviceProblem((string)o["Name"] ?? "Dispositivo desconhecido", c, Meaning(c), (string)o["DeviceID"]); })
        .Where(d => d.Code != 45).ToList();

    public static void Rescan() => Util.Run("pnputil.exe", "/scan-devices");
    public static void OpenManager() { try { Process.Start(new ProcessStartInfo("devmgmt.msc") { UseShellExecute = true }); } catch { } }
}

// ================= Processos =================
public class ProcItem : Obs
{
    double _cpu; long _ram; int _count;
    public string Name { get; init; }
    public string Friendly { get; set; }
    public string Path { get; set; }
    public double Cpu { get => _cpu; set { Set(ref _cpu, value); Raise(nameof(CpuText)); } }
    public long Ram { get => _ram; set { Set(ref _ram, value); Raise(nameof(RamText)); } }
    public int Count { get => _count; set { Set(ref _count, value); Raise(nameof(CountText)); } }
    public string CpuText => $"{_cpu:0.0}%";
    public string RamText => Util.Size(_ram);
    public string CountText => _count > 1 ? $"{_count} processos" : "";
    public bool Protected => Procs.Protected.Contains(Name);
}

public static class Procs
{
    public static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    { "System", "Idle", "csrss", "wininit", "winlogon", "services", "lsass", "smss", "svchost", "dwm", "Registry", "Memory Compression", "fontdrvhost", "MuniTools", "audiodg", "spoolsv", "MsMpEng", "sihost", "ctfmon", "explorer" };

    static readonly Dictionary<int, TimeSpan> _last = new();
    static DateTime _lastT = DateTime.MinValue;
    static readonly Dictionary<string, (string f, string p)> _info = new(StringComparer.OrdinalIgnoreCase);

    /// Agrupa por nome, com uso de CPU desde a amostra anterior.
    public static List<ProcItem> Sample()
    {
        var now = DateTime.UtcNow; double dt = (now - _lastT).TotalMilliseconds * Environment.ProcessorCount;
        var groups = new Dictionary<string, ProcItem>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<int>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == 0) continue;
                seen.Add(p.Id);
                double cpu = 0;
                try
                {
                    var t = p.TotalProcessorTime;
                    if (_last.TryGetValue(p.Id, out var prev) && _lastT != DateTime.MinValue && dt > 0) cpu = (t - prev).TotalMilliseconds / dt * 100;
                    _last[p.Id] = t;
                }
                catch { }
                if (!groups.TryGetValue(p.ProcessName, out var g))
                {
                    if (!_info.TryGetValue(p.ProcessName, out var inf))
                    {
                        string path = null, fr = null;
                        try { path = p.MainModule?.FileName; fr = path == null ? null : FileVersionInfo.GetVersionInfo(path).FileDescription; } catch { }
                        inf = (string.IsNullOrWhiteSpace(fr) ? p.ProcessName : fr.Trim(), path);
                        _info[p.ProcessName] = inf;
                    }
                    g = groups[p.ProcessName] = new ProcItem { Name = p.ProcessName, Friendly = inf.f, Path = inf.p };
                }
                g.Cpu += Math.Max(0, cpu); g.Ram += p.WorkingSet64; g.Count++;
            }
            catch { }
            finally { p.Dispose(); }
        }
        foreach (var k in _last.Keys.Where(k => !seen.Contains(k)).ToList()) _last.Remove(k);
        _lastT = now;
        return groups.Values.ToList();
    }

    public static int Kill(string name)
    {
        int n = 0;
        foreach (var p in Process.GetProcessesByName(name)) { try { p.Kill(true); n++; } catch { } finally { p.Dispose(); } }
        return n;
    }
}

// ================= Energia =================
public record PowerPlan(string Guid, string Name, bool Active);

public static class Power
{
    public const string Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61";
    public static List<PowerPlan> Plans() => Regex.Matches(Shell.Utf8("powercfg /list"), @"([0-9a-fA-F-]{36})\s+\((.+?)\)\s*(\*)?")
        .Select(m => new PowerPlan(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Success)).ToList();
    public static void SetActive(string guid) => Util.Run("powercfg", "/setactive " + guid);
    public static void AddUltimate() => Util.Run("powercfg", "/duplicatescheme " + Ultimate);

    public record BatteryInfo(int Design, int Full, int Charge);
    public static BatteryInfo Battery()
    {
        var b = Shell.Wmi("SELECT EstimatedChargeRemaining FROM Win32_Battery").FirstOrDefault();
        if (b == null) return null;
        int design = 0, full = 0;
        foreach (var o in Shell.Wmi("SELECT DesignedCapacity FROM BatteryStaticData", @"root\wmi")) design = Convert.ToInt32(o["DesignedCapacity"]);
        foreach (var o in Shell.Wmi("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", @"root\wmi")) full = Convert.ToInt32(o["FullChargedCapacity"]);
        return new BatteryInfo(design, full, Convert.ToInt32(b["EstimatedChargeRemaining"] ?? 0));
    }

    public static string Report()
    {
        var f = Path.Combine(Path.GetTempPath(), "relatorio-bateria.html");
        Util.Run("powercfg", $"/batteryreport /output \"{f}\"");
        return File.Exists(f) ? f : null;
    }
}

// ================= Arquivos =================
public class FileEntry : Obs
{
    bool _sel;
    public string Path { get; init; }
    public long Size { get; init; }
    public DateTime Modified { get; init; }
    public bool Selected { get => _sel; set => Set(ref _sel, value); }
    public string Name => System.IO.Path.GetFileName(Path);
}

public static class Files
{
    static readonly string[] SkipDirs = { "Windows", "$Recycle.Bin", "System Volume Information", "Recovery", "ProgramData", "$WinREAgent" };

    public static List<FileEntry> Large(string root, long minSize, bool onlyOld, bool skipAppData, CancellationToken ct)
    {
        var limit = DateTime.Now.AddYears(-1);
        var opt = new System.IO.EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        var en = new System.IO.Enumeration.FileSystemEnumerable<FileEntry>(root,
            (ref System.IO.Enumeration.FileSystemEntry e) => new FileEntry { Path = e.ToFullPath(), Size = e.Length, Modified = e.LastWriteTimeUtc.LocalDateTime }, opt)
        {
            ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => !e.IsDirectory && e.Length >= minSize && (!onlyOld || e.LastWriteTimeUtc.LocalDateTime < limit),
            ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry e) =>
            {
                ct.ThrowIfCancellationRequested();
                var n = e.FileName.ToString();
                if (e.Directory.Length <= 3 && SkipDirs.Contains(n, StringComparer.OrdinalIgnoreCase)) return false;
                if (skipAppData && n.Equals("AppData", StringComparison.OrdinalIgnoreCase)) return false;
                return true;
            }
        };
        return en.OrderByDescending(f => f.Size).Take(400).ToList();
    }

    public static string Downloads => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    static readonly Dictionary<string, string> Cat = new(StringComparer.OrdinalIgnoreCase);
    static Files()
    {
        void Add(string folder, string exts) { foreach (var e in exts.Split(' ')) Cat["." + e] = folder; }
        Add("Imagens", "jpg jpeg png gif bmp webp heic svg tif tiff ico raw psd");
        Add("Vídeos", "mp4 mkv avi mov wmv webm flv m4v mpg mpeg");
        Add("Músicas", "mp3 wav flac aac ogg m4a wma opus");
        Add("Documentos", "pdf doc docx xls xlsx ppt pptx odt ods txt rtf csv md epub xml json");
        Add("Compactados", "zip rar 7z tar gz bz2 xz iso");
        Add("Instaladores", "exe msi msix msixbundle appx appxbundle");
    }
    static readonly string[] Partial = { ".crdownload", ".part", ".tmp", ".partial", ".download", ".opdownload" };

    public static string Category(string file) => Cat.TryGetValue(Path.GetExtension(file), out var c) ? c : "Outros";

    public static Dictionary<string, List<string>> Plan()
    {
        var d = new Dictionary<string, List<string>>();
        if (!Directory.Exists(Downloads)) return d;
        foreach (var f in Directory.EnumerateFiles(Downloads))
        {
            if (Partial.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase) || Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
            var c = Category(f);
            if (!d.TryGetValue(c, out var l)) d[c] = l = new();
            l.Add(f);
        }
        return d;
    }

    static string UndoFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MuniTools", "organizar-desfazer.json");

    public static (int moved, int failed) Organize()
    {
        var moves = new List<string[]>(); int fail = 0;
        foreach (var (cat, files) in Plan())
        {
            var dir = Path.Combine(Downloads, cat); Directory.CreateDirectory(dir);
            foreach (var f in files)
            {
                try
                {
                    var dest = Path.Combine(dir, Path.GetFileName(f)); int i = 2;
                    while (File.Exists(dest)) dest = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(f)} ({i++}){Path.GetExtension(f)}");
                    File.Move(f, dest); moves.Add(new[] { f, dest });
                }
                catch { fail++; }
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(UndoFile));
        File.WriteAllText(UndoFile, JsonSerializer.Serialize(moves));
        return (moves.Count, fail);
    }

    public static bool CanUndo => File.Exists(UndoFile);
    public static int Undo()
    {
        if (!CanUndo) return 0;
        var moves = JsonSerializer.Deserialize<List<string[]>>(File.ReadAllText(UndoFile)); int n = 0;
        foreach (var m in moves) { try { if (File.Exists(m[1]) && !File.Exists(m[0])) { File.Move(m[1], m[0]); n++; } } catch { } }
        foreach (var dir in moves.Select(m => Path.GetDirectoryName(m[1])).Distinct()) { try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { } }
        File.Delete(UndoFile);
        return n;
    }

    public static List<FileEntry> OldInstallers()
    {
        if (!Directory.Exists(Downloads)) return new();
        var lim = DateTime.Now.AddDays(-30);
        return new DirectoryInfo(Downloads).EnumerateFiles("*", new System.IO.EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
            .Where(f => Category(f.Name) == "Instaladores" && f.LastWriteTime < lim)
            .Select(f => new FileEntry { Path = f.FullName, Size = f.Length, Modified = f.LastWriteTime, Selected = true })
            .OrderByDescending(f => f.Size).ToList();
    }

    public static int ToRecycleBin(IEnumerable<string> paths)
    {
        int n = 0;
        foreach (var p in paths)
        {
            try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); n++; } catch { }
        }
        return n;
    }

    /// Sobrescreve com dados aleatórios, renomeia e apaga.
    public static bool Shred(string path)
    {
        try
        {
            var fi = new FileInfo(path); fi.Attributes = FileAttributes.Normal;
            long len = fi.Length;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.WriteThrough))
            {
                var buf = new byte[1 << 20];
                for (long done = 0; done < len; done += buf.Length)
                {
                    RandomNumberGenerator.Fill(buf);
                    fs.Write(buf, 0, (int)Math.Min(buf.Length, len - done));
                }
                fs.Flush(true); fs.SetLength(0);
            }
            var tmp = Path.Combine(fi.DirectoryName, Guid.NewGuid().ToString("N"));
            File.Move(path, tmp); File.Delete(tmp);
            return true;
        }
        catch { return false; }
    }
}

// ================= Apps do Windows (Store) =================
public class AppxItem : Obs
{
    bool _removed;
    public string Name { get; init; }
    public string Full { get; init; }
    public string Family { get; init; }
    public string Friendly { get; init; }
    public bool Bloat { get; init; }
    public bool Essential { get; init; }
    public bool Removed { get => _removed; set => Set(ref _removed, value); }
}

public static class Appx
{
    static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Microsoft.BingNews"] = "Notícias", ["Microsoft.BingWeather"] = "Clima", ["Microsoft.GetHelp"] = "Obter Ajuda", ["Microsoft.Getstarted"] = "Dicas",
        ["Microsoft.MicrosoftSolitaireCollection"] = "Paciência (Solitaire)", ["Microsoft.People"] = "Pessoas", ["Microsoft.WindowsFeedbackHub"] = "Hub de Comentários",
        ["Microsoft.XboxApp"] = "Xbox (antigo)", ["Microsoft.GamingApp"] = "Xbox", ["Microsoft.XboxGamingOverlay"] = "Xbox Game Bar", ["Microsoft.XboxGameOverlay"] = "Xbox Game Overlay",
        ["Microsoft.XboxSpeechToTextOverlay"] = "Xbox conversão de voz", ["Microsoft.XboxIdentityProvider"] = "Xbox login", ["Microsoft.Xbox.TCUI"] = "Xbox interface",
        ["Microsoft.ZuneMusic"] = "Media Player", ["Microsoft.ZuneVideo"] = "Filmes e TV", ["Microsoft.YourPhone"] = "Vincular ao Celular", ["Microsoft.MicrosoftOfficeHub"] = "Microsoft 365 (Office)",
        ["Microsoft.SkypeApp"] = "Skype", ["Clipchamp.Clipchamp"] = "Clipchamp (editor de vídeo)", ["MicrosoftTeams"] = "Teams (pessoal)", ["MSTeams"] = "Teams",
        ["Microsoft.Todos"] = "Microsoft To Do", ["Microsoft.PowerAutomateDesktop"] = "Power Automate", ["Microsoft.WindowsMaps"] = "Mapas", ["Microsoft.MixedReality.Portal"] = "Realidade Misturada",
        ["Microsoft.Microsoft3DViewer"] = "Visualizador 3D", ["Microsoft.549981C3F5F10"] = "Cortana", ["Microsoft.OutlookForWindows"] = "Outlook (novo)", ["Microsoft.BingSearch"] = "Pesquisa Bing",
        ["Microsoft.Copilot"] = "Copilot", ["Microsoft.Windows.Photos"] = "Fotos", ["Microsoft.WindowsCalculator"] = "Calculadora", ["Microsoft.WindowsCamera"] = "Câmera",
        ["Microsoft.WindowsAlarms"] = "Relógio", ["Microsoft.WindowsSoundRecorder"] = "Gravador de Som", ["Microsoft.WindowsNotepad"] = "Bloco de Notas", ["Microsoft.Paint"] = "Paint",
        ["Microsoft.ScreenSketch"] = "Ferramenta de Captura", ["Microsoft.WindowsTerminal"] = "Terminal", ["Microsoft.MicrosoftStickyNotes"] = "Notas Autoadesivas",
        ["Microsoft.WindowsStore"] = "Microsoft Store", ["Microsoft.DesktopAppInstaller"] = "Instalador de Aplicativos (winget)", ["Microsoft.StorePurchaseApp"] = "Compras da Store",
        ["Microsoft.MicrosoftEdge.Stable"] = "Microsoft Edge", ["Microsoft.OneDriveSync"] = "OneDrive", ["Microsoft.Windows.DevHome"] = "Dev Home",
        ["MicrosoftWindows.Client.WebExperience"] = "Widgets", ["Microsoft.WindowsCommunicationsApps"] = "Email e Calendário", ["Microsoft.MicrosoftJournal"] = "Journal",
    };
    static readonly HashSet<string> BloatSet = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.GetHelp", "Microsoft.Getstarted", "Microsoft.MicrosoftSolitaireCollection", "Microsoft.People", "Microsoft.WindowsFeedbackHub",
        "Microsoft.XboxApp", "Microsoft.ZuneVideo", "Microsoft.MicrosoftOfficeHub", "Microsoft.SkypeApp", "Clipchamp.Clipchamp", "MicrosoftTeams", "Microsoft.Todos", "Microsoft.PowerAutomateDesktop",
        "Microsoft.WindowsMaps", "Microsoft.MixedReality.Portal", "Microsoft.Microsoft3DViewer", "Microsoft.549981C3F5F10", "Microsoft.BingSearch", "Microsoft.Windows.DevHome", "Microsoft.MicrosoftJournal"
    };
    static readonly HashSet<string> EssentialSet = new(StringComparer.OrdinalIgnoreCase)
    { "Microsoft.WindowsStore", "Microsoft.DesktopAppInstaller", "Microsoft.StorePurchaseApp", "Microsoft.SecHealthUI", "Microsoft.MicrosoftEdge.Stable", "Microsoft.WindowsNotepad", "Microsoft.WindowsTerminal" };

    static string Pretty(string n)
    {
        var last = n.Contains('.') ? n[(n.LastIndexOf('.') + 1)..] : n;
        return Regex.Replace(last, "(?<=[a-z])(?=[A-Z])", " ");
    }

    public static List<AppxItem> Load()
    {
        var json = Shell.Ps("Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable -and $_.SignatureKind -ne 'System' -and -not $_.IsResourcePackage } | " +
                            "Select-Object Name, PackageFullName, PackageFamilyName | ConvertTo-Json -Compress");
        var list = new List<AppxItem>();
        if (string.IsNullOrWhiteSpace(json)) return list;
        using var doc = JsonDocument.Parse(json);
        var arr = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : new List<JsonElement> { doc.RootElement };
        foreach (var e in arr)
        {
            var n = e.GetProperty("Name").GetString();
            list.Add(new AppxItem
            {
                Name = n, Full = e.GetProperty("PackageFullName").GetString(), Family = e.GetProperty("PackageFamilyName").GetString(),
                Friendly = Names.TryGetValue(n, out var f) ? f : Pretty(n), Bloat = BloatSet.Contains(n), Essential = EssentialSet.Contains(n)
            });
        }
        return list.GroupBy(a => a.Name).Select(g => g.First()).OrderByDescending(a => a.Bloat).ThenBy(a => a.Friendly).ToList();
    }

    public static bool Remove(AppxItem a)
    {
        Shell.Ps($"Remove-AppxPackage -Package '{a.Full.Replace("'", "''")}'");
        return !Shell.Ps($"Get-AppxPackage -Name '{a.Name.Replace("'", "''")}' | Select-Object -ExpandProperty Name").Contains(a.Name);
    }

    public static void OpenStore(AppxItem a) => Util.OpenUrl("ms-windows-store://pdp/?PFN=" + a.Family);
}

// ================= Privacidade =================
public record ConsentApp(string Key, string Name, DateTime? LastUsed, bool Allowed, bool Desktop);

public static class Privacy
{
    const string Root = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
    public static readonly (string key, string name, string glyph)[] Caps = { ("webcam", "Câmera", ""), ("microphone", "Microfone", ""), ("location", "Localização", "") };

    public static bool Get(string cap, string sub = null)
    {
        if (App.Demo) return true;
        using var k = Registry.CurrentUser.OpenSubKey(Root + cap + (sub == null ? "" : "\\" + sub));
        return !string.Equals(k?.GetValue("Value") as string, "Deny", StringComparison.OrdinalIgnoreCase);
    }

    public static void SetAllowed(string cap, string sub, bool allow)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Root + cap + (sub == null ? "" : "\\" + sub));
        k.SetValue("Value", allow ? "Allow" : "Deny");
    }

    static DateTime? Last(RegistryKey k)
    {
        try { var v = Convert.ToInt64(k.GetValue("LastUsedTimeStart") ?? 0L); return v > 0 ? DateTime.FromFileTime(v) : null; } catch { return null; }
    }

    public static List<ConsentApp> Apps(string cap)
    {
        if (App.Demo) return Demo.Apps(cap);
        var list = new List<ConsentApp>();
        using var root = Registry.CurrentUser.OpenSubKey(Root + cap);
        if (root == null) return list;
        foreach (var s in root.GetSubKeyNames())
        {
            if (s == "NonPackaged") continue;
            using var k = root.OpenSubKey(s);
            var nm = s.Split('_')[0]; nm = nm.Contains('.') ? nm[(nm.LastIndexOf('.') + 1)..] : nm;
            nm = nm.ToLowerInvariant() switch { "immersivecontrolpanel" => "Configurações do Windows", "windowscamera" => "Câmera", "windowssoundrecorder" => "Gravador de Som", "skypeapp" => "Skype", "yourphone" => "Vincular ao Celular", "windowsmaps" => "Mapas", "windowsstore" => "Microsoft Store", "photos" => "Fotos", "cortana" => "Cortana", _ => nm };
            list.Add(new ConsentApp(s, Regex.Replace(nm, "(?<=[a-z])(?=[A-Z])", " "), Last(k), !string.Equals(k.GetValue("Value") as string, "Deny", StringComparison.OrdinalIgnoreCase), false));
        }
        using var np = root.OpenSubKey("NonPackaged");
        if (np != null)
            foreach (var s in np.GetSubKeyNames())
            {
                using var k = np.OpenSubKey(s);
                var path = s.Replace('#', '\\');
                string name = Path.GetFileNameWithoutExtension(path);
                try { var d = FileVersionInfo.GetVersionInfo(path).FileDescription; if (!string.IsNullOrWhiteSpace(d)) name = d.Trim(); } catch { }
                list.Add(new ConsentApp(s, name, Last(k), true, true));
            }
        return list.OrderByDescending(a => a.LastUsed ?? DateTime.MinValue).ToList();
    }

    // ---- Bloqueio de anúncios ----
    static string Hosts => Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts");
    const string Begin = "# >>> MuniTools bloqueio de anuncios", End = "# <<< MuniTools bloqueio de anuncios";
    public static bool HostsBlockOn { get { if (App.Demo) return true; try { return File.ReadAllText(Hosts).Contains(Begin); } catch { return false; } } }

    static string WithoutBlock(string text)
    {
        int a = text.IndexOf(Begin), b = text.IndexOf(End);
        return a >= 0 && b > a ? text[..a].TrimEnd() + Environment.NewLine + text[(b + End.Length)..].TrimStart() : text;
    }

    public static async Task<int> EnableHostsBlock()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        var src = await http.GetStringAsync("https://raw.githubusercontent.com/StevenBlack/hosts/master/hosts");
        var lines = src.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("0.0.0.0 ") && !l.StartsWith("0.0.0.0 0.0.0.0")).Select(l => l.Split('#')[0].Trim()).Distinct().ToList();
        if (lines.Count < 1000) throw new Exception("A lista de bloqueio veio incompleta. Tente de novo mais tarde.");
        var bak = Hosts + ".munitools.bak"; if (!File.Exists(bak) && File.Exists(Hosts)) File.Copy(Hosts, bak);
        var cur = WithoutBlock(File.Exists(Hosts) ? File.ReadAllText(Hosts) : "");
        File.WriteAllText(Hosts, cur.TrimEnd() + Environment.NewLine + Environment.NewLine + Begin + Environment.NewLine + string.Join(Environment.NewLine, lines) + Environment.NewLine + End + Environment.NewLine);
        Net.FlushDns();
        return lines.Count;
    }

    public static void DisableHostsBlock()
    {
        File.WriteAllText(Hosts, WithoutBlock(File.ReadAllText(Hosts)));
        Net.FlushDns();
    }

    // ---- Senhas vazadas (Have I Been Pwned, k-anonimato: só os 5 primeiros caracteres do hash saem do PC) ----
    public static async Task<long> PwnedCount(string password)
    {
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.Add("Add-Padding", "true");
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MuniTools");
        var body = await http.GetStringAsync("https://api.pwnedpasswords.com/range/" + hash[..5]);
        foreach (var line in body.Split('\n'))
        {
            var p = line.Trim().Split(':');
            if (p.Length == 2 && p[0].Equals(hash[5..], StringComparison.OrdinalIgnoreCase)) return long.Parse(p[1]);
        }
        return 0;
    }
}

// ================= Conexões e firewall =================
public record ConnGroup(string Name, string Path, int Established, List<int> Listening, List<string> Remotes);

public static class Conns
{
    public static List<ConnGroup> Load()
    {
        if (App.Demo) return Demo.Conns();
        var rows = new List<(int pid, string local, string remote)>();
        foreach (var l in Util.RunOut("netstat", "-ano -p TCP").Split('\n'))
        {
            var p = l.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length == 5 && p[0] == "TCP" && int.TryParse(p[4], out int pid)) rows.Add((pid, p[1], p[2]));
        }
        var all = new List<ConnGroup>();
        foreach (var g in rows.GroupBy(r => r.pid))
        {
            if (g.Key <= 4) continue;
            string name, path = null;
            try { using var pr = Process.GetProcessById(g.Key); name = pr.ProcessName; try { path = pr.MainModule?.FileName; } catch { } } catch { continue; }
            var est = g.Where(r => r.remote != "0.0.0.0:0" && r.remote != "[::]:0" && !r.remote.StartsWith("127.") && !r.remote.StartsWith("[::1]")).ToList();
            var lis = g.Where(r => (r.remote == "0.0.0.0:0" || r.remote == "[::]:0") && (r.local.StartsWith("0.0.0.0:") || r.local.StartsWith("[::]:")))
                       .Select(r => int.TryParse(r.local[(r.local.LastIndexOf(':') + 1)..], out int pt) ? pt : 0).Where(x => x > 0).ToList();
            if (est.Count == 0 && lis.Count == 0) continue;
            all.Add(new ConnGroup(name, path, est.Count, lis, est.Select(r => r.remote[..r.remote.LastIndexOf(':')]).ToList()));
        }
        return all.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                  .Select(g => new ConnGroup(g.Key, g.Select(x => x.Path).FirstOrDefault(x => x != null), g.Sum(x => x.Established),
                      g.SelectMany(x => x.Listening).Distinct().OrderBy(x => x).ToList(), g.SelectMany(x => x.Remotes).Distinct().Take(4).ToList()))
                  .OrderByDescending(c => c.Established).ThenBy(c => c.Name).ToList();
    }

    const string Prefix = "MuniTools bloqueio: ";
    public static List<string> Blocked() => App.Demo ? new() : Regex.Matches(Shell.Utf8("netsh advfirewall firewall show rule name=all dir=out"), Regex.Escape(Prefix) + @"(.+)")
        .Select(m => m.Groups[1].Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    public static void Block(string exe) => Util.Run("netsh", $"advfirewall firewall add rule name=\"{Prefix}{exe}\" dir=out action=block program=\"{exe}\" enable=yes");
    public static void Unblock(string exe) => Util.Run("netsh", $"advfirewall firewall delete rule name=\"{Prefix}{exe}\"");
}

// ================= Configurações e automação =================
public class AppSettings
{
    public double TempLimit { get; set; } = 75;
    public bool Alerts { get; set; } = true;
    public bool CloseToTray { get; set; }
    public bool BoostDone { get; set; }
    public bool AutoUpdate { get; set; } = true;
    public string Language { get; set; } = "auto";
    public string Theme { get; set; } = "escuro"; // escuro, claro ou auto
    public DateTime LastUpdateCheck { get; set; }
    public string LastSeenVersion { get; set; } = ""; // última versão com as novidades já vistas
    public List<string> CollapsedNav { get; set; } = new();
    public Dictionary<string, int> ScanSeconds { get; set; } = new(); // quanto cada verificação levou neste PC

    public const string FolderText = @"%LocalAppData%\MuniTools";
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MuniTools");
    static string FilePath => Path.Combine(Folder, "config.json");
    static AppSettings _i;
    public static AppSettings I => _i ??= Load();
    /// Já havia dados do MuniTools antes desta abertura, ou seja, não é o primeiro uso.
    public static bool HadData { get; private set; }
    static AppSettings Load() { try { HadData = Directory.Exists(Folder) && Directory.EnumerateFiles(Folder).Any(); } catch { }
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new(); } catch { return new(); } }
    public void Save() { try { Directory.CreateDirectory(Path.GetDirectoryName(FilePath)); File.WriteAllText(FilePath, JsonSerializer.Serialize(this)); } catch { } }
}

public static class Auto
{
    public const string CleanTask = @"MuniTools\Limpeza semanal", StartTask = @"MuniTools\Iniciar com o Windows";
    static string Exe => Environment.ProcessPath;

    public static bool Exists(string task) => Util.Run("schtasks", $"/query /tn \"{task}\"") == 0;
    public static void Delete(string task) => Util.Run("schtasks", $"/delete /tn \"{task}\" /f");

    public static readonly string[] Days = { "SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT" };
    public static bool CreateClean(int day, int hour) =>
        Util.Run("schtasks", $"/create /tn \"{CleanTask}\" /tr \"\\\"{Exe}\\\" --autoclean\" /sc weekly /d {Days[day]} /st {hour:00}:00 /rl highest /f") == 0;
    public static bool CreateStartup() =>
        Util.Run("schtasks", $"/create /tn \"{StartTask}\" /tr \"\\\"{Exe}\\\" --tray\" /sc onlogon /rl highest /delay 0000:20 /f") == 0;

    /// Se o programa foi movido de pasta, refaz as tarefas apontando para o novo local.
    public static void RefreshPaths()
    {
        try
        {
            var xml = Util.RunOut("schtasks", $"/query /tn \"{StartTask}\" /xml");
            if (xml.Contains("<Command>") && !xml.Contains(Exe)) CreateStartup();
            var x2 = Util.RunOut("schtasks", $"/query /tn \"{CleanTask}\" /xml");
            if (x2.Contains("<Command>") && !x2.Contains(Exe))
            {
                var m = Regex.Match(x2, @"<StartBoundary>[^T]*T(\d\d)"); var d = Regex.Match(x2, @"<DaysOfWeek>\s*<(\w+)");
                int day = Math.Max(0, Array.IndexOf(new[] { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" }, d.Groups[1].Value));
                CreateClean(day, m.Success ? int.Parse(m.Groups[1].Value) : 12);
            }
        }
        catch { }
    }

    public static string LogFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MuniTools", "limpeza-automatica.log");

    public static long RunAutoClean()
    {
        long total = 0;
        foreach (var it in Cleaner.Items().Where(i => i.IsChecked)) { try { total += Cleaner.Clean(it).freed; } catch { } }
        try { Directory.CreateDirectory(Path.GetDirectoryName(LogFile)); File.AppendAllText(LogFile, $"{DateTime.Now:dd/MM/yyyy HH:mm}  liberados {Util.Size(total)}\n"); } catch { }
        return total;
    }

    public static string LastRun()
    {
        try { return File.Exists(LogFile) ? File.ReadLines(LogFile).LastOrDefault() : null; } catch { return null; }
    }
}
