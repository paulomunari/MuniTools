using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MuniTools;

public class DNode
{
    public string Name, Path;
    public long Size, Files;
    public bool IsDir, IsGroup;
    public DNode Parent;
    public List<DNode> Children = new();
}

public class ScanResult
{
    public DNode Root;
    public List<(string Ext, long Size, long Count)> Extensions;
    public List<DNode> BigFiles;
    public TimeSpan Elapsed;
    public bool FastMode;
}

public static class DiskScanner
{
    const long ShowFile = 20L * 1024 * 1024;
    public static long Counter;

    static readonly EnumerationOptions Opts = new()
    {
        IgnoreInaccessible = true, RecurseSubdirectories = false, BufferSize = 64 * 1024,
        AttributesToSkip = FileAttributes.ReparsePoint, ReturnSpecialDirectories = false
    };

    public static ScanResult Scan(string path)
    {
        // Disco inteiro NTFS → leitura direta da MFT (muito mais rápida)
        if (Path.GetPathRoot(path)?.TrimEnd('\\') == path.TrimEnd('\\'))
        {
            try { var m = MftScanner.Scan(path); m.FastMode = true; return m; } catch { }
        }
        Interlocked.Exchange(ref Counter, 0);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var exts = new ConcurrentDictionary<string, long[]>(StringComparer.OrdinalIgnoreCase);
        var big = new ConcurrentBag<DNode>();
        var root = new DNode { Name = path, Path = path, IsDir = true };
        ScanDir(root, 0, exts, big);
        return new ScanResult
        {
            Root = root,
            Extensions = exts.Select(k => (k.Key, k.Value[0], k.Value[1])).OrderByDescending(x => x.Item2).ToList(),
            BigFiles = big.OrderByDescending(b => b.Size).Take(40).ToList(),
            Elapsed = sw.Elapsed
        };
    }

    readonly record struct Item(bool Dir, long Len, string Name);

    static void ScanDir(DNode node, int depth, ConcurrentDictionary<string, long[]> exts, ConcurrentBag<DNode> big)
    {
        long small = 0, smallCount = 0, files = 0;
        var lookup = exts.GetAlternateLookup<ReadOnlySpan<char>>();
        try
        {
            // Enumeração de baixo custo: não cria um FileInfo por arquivo
            var en = new System.IO.Enumeration.FileSystemEnumerable<Item>(node.Path, (ref System.IO.Enumeration.FileSystemEntry e) =>
            {
                if (e.IsDirectory) return new Item(true, 0, e.FileName.ToString());
                var fn = e.FileName;
                int dot = fn.LastIndexOf('.');
                var ext = dot > 0 ? fn.Slice(dot) : "(sem extensão)".AsSpan();
                if (!lookup.TryGetValue(ext, out var a))
                {
                    var key = ext.ToString().ToLowerInvariant();
                    a = exts.GetOrAdd(key, _ => new long[2]);
                }
                long len = e.Length;
                Interlocked.Add(ref a[0], len); Interlocked.Increment(ref a[1]);
                return new Item(false, len, len >= ShowFile ? fn.ToString() : null);
            }, Opts);

            foreach (var it in en)
            {
                if (it.Dir)
                    node.Children.Add(new DNode { Name = it.Name, Path = Path.Combine(node.Path, it.Name), IsDir = true, Parent = node });
                else
                {
                    files++;
                    if (it.Name != null)
                    {
                        var n = new DNode { Name = it.Name, Path = Path.Combine(node.Path, it.Name), Size = it.Len, Files = 1, Parent = node };
                        node.Children.Add(n);
                        if (it.Len >= 300L * 1024 * 1024) big.Add(n);
                    }
                    else { small += it.Len; smallCount++; }
                }
            }
        }
        catch { }
        Interlocked.Add(ref Counter, files);

        var dirs = node.Children.Where(c => c.IsDir).ToList();
        if (depth < 6 && dirs.Count > 1) Parallel.ForEach(dirs, d => ScanDir(d, depth + 1, exts, big));
        else foreach (var d in dirs) ScanDir(d, depth + 1, exts, big);

        if (smallCount > 0)
            node.Children.Add(new DNode { Name = L.N(smallCount, "{0} arquivo menor", "{0} arquivos menores"), Path = node.Path, Size = small, Files = smallCount, IsGroup = true, Parent = node });
        node.Size = node.Children.Sum(c => c.Size);
        node.Files = node.Children.Sum(c => c.Files);
        node.Children.Sort((a, b) => b.Size.CompareTo(a.Size));
    }

    /// Dicas em linguagem simples a partir do que foi encontrado.
    public static List<string> Tips(ScanResult r)
    {
        var tips = new List<string>();
        foreach (var f in r.BigFiles)
        {
            var n = f.Name.ToLowerInvariant();
            if (n.EndsWith(".vhdx") && f.Path.Contains("docker", StringComparison.OrdinalIgnoreCase))
                tips.Add($"Disco do Docker com {Util.Size(f.Size)}: no Docker Desktop use \"Clean / Purge data\" ou rode 'docker system prune -a'.");
            else if (n.EndsWith(".vhdx"))
                tips.Add($"Disco virtual {f.Name} ({Util.Size(f.Size)}): se for do WSL, rode 'wsl --shutdown' e compacte com o comando Optimize-VHD.");
            else if (n == "hiberfil.sys")
                tips.Add($"Arquivo de hibernação ({Util.Size(f.Size)}): desligar a hibernação em Otimizar libera esse espaço.");
            else if (n.EndsWith(".iso") || n.EndsWith(".rar") || n.EndsWith(".zip") || n.EndsWith(".7z"))
                tips.Add($"{f.Name} ({Util.Size(f.Size)}) em {System.IO.Path.GetDirectoryName(f.Path)}: instalador ou arquivo compactado, talvez não precise mais.");
        }
        var dl = r.Root.Children.FirstOrDefault(c => c.Name == "Users")?.Children.SelectMany(u => u.Children).FirstOrDefault(c => c.Name == "Downloads");
        if (dl != null && dl.Size > 5L * 1024 * 1024 * 1024)
            tips.Add($"Sua pasta Downloads tem {Util.Size(dl.Size)}. Vale revisar.");
        return tips.Distinct().Take(8).ToList();
    }
}
