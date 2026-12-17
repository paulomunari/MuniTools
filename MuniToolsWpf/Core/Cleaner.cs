using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Runtime.InteropServices;

namespace MuniTools;

public class CleanItem : Obs
{
    bool _checked; string _sizeText = "—"; long _size;
    public string Name { get; init; }
    public string Desc { get; init; }
    public string Group { get; init; }
    public Func<IEnumerable<string>> Dirs { get; init; } = () => Array.Empty<string>();
    public string Pattern { get; init; } = "*";
    public bool RecycleBin { get; init; }
    public bool IsChecked { get => _checked; set => Set(ref _checked, value); }
    public long Size { get => _size; set { Set(ref _size, value); SizeText = Util.Size(value); } }
    public string SizeText { get => _sizeText; set => Set(ref _sizeText, value); }
    public string PathsText => RecycleBin ? "Lixeira de todos os discos" :
        Demo.MaskIf(string.Join("\n", Dirs().Select(d => Pattern == "*" ? d : Path.Combine(d, Pattern))));
}

public static class Cleaner
{
    static string E(string v) => Environment.ExpandEnvironmentVariables(v);
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    static IEnumerable<string> Chromium(string userData)
    {
        var root = Path.Combine(Local, userData);
        if (!Directory.Exists(root)) yield break;
        foreach (var prof in Directory.EnumerateDirectories(root))
        {
            var n = Path.GetFileName(prof);
            if (n != "Default" && !n.StartsWith("Profile")) continue;
            yield return Path.Combine(prof, "Cache");
            yield return Path.Combine(prof, "Code Cache");
            yield return Path.Combine(prof, "GPUCache");
            yield return Path.Combine(prof, "Service Worker", "CacheStorage");
        }
        yield return Path.Combine(root, "ShaderCache");
        yield return Path.Combine(root, "GrShaderCache");
    }

    public static List<CleanItem> Items() => new()
    {
        new() { Group = "Sistema", IsChecked = true, Name = "Arquivos temporários", Desc = "Sobras que programas deixam para trás. Seguro apagar.",
                Dirs = () => new[] { Path.GetTempPath(), E(@"%windir%\Temp") } },
        new() { Group = "Sistema", IsChecked = true, Name = "Lixeira", Desc = "Arquivos que você já apagou.", RecycleBin = true },
        new() { Group = "Sistema", IsChecked = true, Name = "Atualizações do Windows já instaladas", Desc = "Downloads antigos do Windows Update. O Windows baixa de novo se precisar.",
                Dirs = () => new[] { E(@"%windir%\SoftwareDistribution\Download"), E(@"%windir%\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache") } },
        new() { Group = "Sistema", IsChecked = true, Name = "Relatórios de erro", Desc = "Registros de travamentos antigos.",
                Dirs = () => new[] { E(@"%ProgramData%\Microsoft\Windows\WER\ReportArchive"), E(@"%ProgramData%\Microsoft\Windows\WER\ReportQueue"),
                                     Path.Combine(Local, "CrashDumps"), E(@"%windir%\Minidump"), Path.Combine(Local, @"Microsoft\Windows\WER") } },
        new() { Group = "Sistema", IsChecked = true, Name = "Miniaturas de imagens", Desc = "Prévias das fotos no Explorer. São recriadas automaticamente.",
                Dirs = () => new[] { Path.Combine(Local, @"Microsoft\Windows\Explorer") }, Pattern = "thumbcache_*.db" },
        new() { Group = "Sistema", IsChecked = true, Name = "Cache de jogos e vídeo (shaders)", Desc = "Recriado na próxima vez que você abrir o jogo.",
                Dirs = () => new[] { Path.Combine(Local, "D3DSCache"), Path.Combine(Local, @"AMD\DxCache"), Path.Combine(Local, @"AMD\DxcCache"), Path.Combine(Local, @"AMD\VkCache"), Path.Combine(Local, @"NVIDIA\DXCache") } },
        new() { Group = "Sistema", IsChecked = true, Name = "Logs do Windows", Desc = "Registros de instalação antigos.",
                Dirs = () => new[] { E(@"%windir%\Logs\CBS"), E(@"%windir%\Logs\DISM") }, Pattern = "*.log" },

        new() { Group = "Navegadores (feche-os antes)", IsChecked = true, Name = "Google Chrome", Desc = "Cache de páginas. Você NÃO perde senhas, histórico nem login.", Dirs = () => Chromium(@"Google\Chrome\User Data") },
        new() { Group = "Navegadores (feche-os antes)", IsChecked = true, Name = "Microsoft Edge", Desc = "Cache de páginas. Senhas e histórico ficam.", Dirs = () => Chromium(@"Microsoft\Edge\User Data") },
        new() { Group = "Navegadores (feche-os antes)", IsChecked = true, Name = "Brave", Desc = "Cache de páginas. Senhas e histórico ficam.", Dirs = () => Chromium(@"BraveSoftware\Brave-Browser\User Data") },
        new() { Group = "Navegadores (feche-os antes)", IsChecked = true, Name = "Firefox", Desc = "Cache de páginas. Senhas e histórico ficam.",
                Dirs = () => Directory.Exists(Path.Combine(Local, @"Mozilla\Firefox\Profiles"))
                    ? Directory.EnumerateDirectories(Path.Combine(Local, @"Mozilla\Firefox\Profiles")).Select(p => Path.Combine(p, "cache2")).ToList()
                    : new List<string>() },

        new() { Group = "Programador (avançado)", Name = "Cache do npm", Desc = "Pacotes Node baixados. São baixados de novo quando precisar.", Dirs = () => new[] { Path.Combine(Local, "npm-cache") } },
        new() { Group = "Programador (avançado)", Name = "Cache do pip", Desc = "Pacotes Python baixados.", Dirs = () => new[] { Path.Combine(Local, @"pip\cache") } },
        new() { Group = "Programador (avançado)", Name = "Cache HTTP do NuGet", Desc = "Downloads do NuGet (não mexe nos pacotes instalados).", Dirs = () => new[] { Path.Combine(Local, @"NuGet\v3-cache") } },
    };

    static readonly EnumerationOptions Opts = new() { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    static IEnumerable<string> Files(CleanItem it)
    {
        foreach (var d in it.Dirs().Distinct())
        {
            if (!Directory.Exists(d)) continue;
            List<string> files;
            try { files = Directory.EnumerateFiles(d, it.Pattern, Opts).ToList(); } catch { continue; }
            foreach (var f in files) yield return f;
        }
    }

    public static long Measure(CleanItem it)
    {
        if (App.Demo) return Demo.CleanSize(it);
        if (it.RecycleBin) return RecycleSize();
        long s = 0;
        // o tamanho já vem na listagem da pasta: não precisa consultar arquivo por arquivo
        foreach (var d in it.Dirs().Distinct())
        {
            if (!Directory.Exists(d)) continue;
            try
            {
                var sizes = new FileSystemEnumerable<long>(d, (ref FileSystemEntry e) => e.Length, Opts)
                { ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory && FileSystemName.MatchesSimpleExpression(it.Pattern, e.FileName) };
                foreach (var len in sizes) s += len;
            }
            catch { }
        }
        return s;
    }

    public static (long freed, int skipped) Clean(CleanItem it)
    {
        if (it.RecycleBin) { long sz = RecycleSize(); SHEmptyRecycleBin(IntPtr.Zero, null, 0x7); return (sz, 0); }
        long fr = 0; int sk = 0;
        foreach (var file in Files(it))
        {
            try
            {
                var fi = new FileInfo(file); long len = fi.Length;
                if (fi.IsReadOnly) fi.IsReadOnly = false;
                fi.Delete(); fr += len;
            }
            catch { sk++; }
        }
        if (it.Pattern == "*") foreach (var d in it.Dirs()) RemoveEmptyDirs(d, true);
        return (fr, sk);
    }

    static void RemoveEmptyDirs(string dir, bool isRoot)
    {
        if (!Directory.Exists(dir)) return;
        try
        {
            foreach (var d in Directory.EnumerateDirectories(dir).ToList())
                if (!new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint)) RemoveEmptyDirs(d, false);
            if (!isRoot && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, uint flags);
    static long RecycleSize()
    {
        var i = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref i) == 0 ? i.i64Size : 0;
    }
}
