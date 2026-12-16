using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace MuniTools;

public class DupFile : Obs
{
    bool _checked;
    public string Path { get; init; }
    public string Folder => System.IO.Path.GetDirectoryName(Path);
    public DateTime Modified { get; init; }
    public string ModifiedText => Modified.ToString("dd/MM/yyyy HH:mm");
    public bool IsChecked { get => _checked; set => Set(ref _checked, value); }
}

public class DupGroup
{
    public string Name { get; init; }
    public long Size { get; init; }
    public List<DupFile> Files { get; init; }
    public IEnumerable<DupFile> Head => Files.Take(4);
    public IEnumerable<DupFile> Tail => Files.Skip(4);
    public bool HasTail => Files.Count > 4;
    public string TailText => $"Ver mais {Files.Count - 4} cópia(s)";
    public string SizeText => Util.Size(Size);
    public long Wasted => Size * (Files.Count - 1);
    public string Summary => $"{Files.Count} cópias  •  {Util.Size(Size)} cada  •  {Util.Size(Wasted)} desperdiçados";
}

/// Encontra arquivos idênticos: agrupa por tamanho → hash do início → hash completo.
public static class Duplicates
{
    public static long Scanned;

    /// Pastas geradas por ferramentas de programação: costumam ter milhares de cópias que não devem ser apagadas à mão.
    public static readonly HashSet<string> DevDirs = new(StringComparer.OrdinalIgnoreCase)
    { "bin", "obj", "node_modules", ".git", ".vs", ".idea", "packages", "__pycache__", ".venv", "venv", "dist", "build", "target", ".gradle", "vendor" };

    public static List<DupGroup> Find(IEnumerable<string> roots, long minSize, CancellationToken ct, Action<string> stage, bool skipDev = true)
    {
        Interlocked.Exchange(ref Scanned, 0);
        var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        var bySize = new Dictionary<long, List<string>>();
        stage("Listando arquivos...");
        foreach (var root in roots)
        {
            var en = new System.IO.Enumeration.FileSystemEnumerable<(string, long)>(root,
                (ref System.IO.Enumeration.FileSystemEntry e) => (e.ToFullPath(), e.Length), opts)
            {
                ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => !e.IsDirectory && e.Length >= minSize,
                ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => !skipDev || !DevDirs.Contains(e.FileName.ToString())
            };
            foreach (var (p, len) in en)
            {
                ct.ThrowIfCancellationRequested();
                if (!bySize.TryGetValue(len, out var l)) bySize[len] = l = new List<string>();
                l.Add(p); Interlocked.Increment(ref Scanned);
            }
        }
        var candidates = bySize.Where(k => k.Value.Count > 1).ToList();

        stage("Comparando o início dos arquivos...");
        var partial = new ConcurrentBag<(long size, string hash, string path)>();
        Parallel.ForEach(candidates.SelectMany(k => k.Value.Select(p => (k.Key, p))), new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 4 },
            x => { var h = Hash(x.p, 64 * 1024); if (h != null) partial.Add((x.Key, h, x.p)); });

        var stage2 = partial.GroupBy(x => (x.size, x.hash)).Where(g => g.Count() > 1).ToList();
        stage("Confirmando conteúdo idêntico...");
        var full = new ConcurrentBag<(long size, string hash, string path)>();
        Parallel.ForEach(stage2.SelectMany(g => g), new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 4 },
            x => { var h = x.size <= 64 * 1024 ? x.hash : Hash(x.path, long.MaxValue); if (h != null) full.Add((x.size, h, x.path)); });

        return full.GroupBy(x => (x.size, x.hash)).Where(g => g.Count() > 1)
            .Select(g =>
            {
                var files = g.Select(x => new DupFile { Path = x.path, Modified = SafeTime(x.path) }).OrderBy(f => f.Modified).ToList();
                for (int i = 1; i < files.Count; i++) files[i].IsChecked = true; // mantém o mais antigo
                return new DupGroup { Name = System.IO.Path.GetFileName(files[0].Path), Size = g.Key.size, Files = files };
            })
            .OrderByDescending(g => g.Wasted).ToList();
    }

    static DateTime SafeTime(string p) { try { return File.GetLastWriteTime(p); } catch { return DateTime.MinValue; } }

    static string Hash(string path, long maxBytes)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            using var md5 = MD5.Create();
            if (maxBytes == long.MaxValue) return Convert.ToHexString(md5.ComputeHash(fs));
            var buf = new byte[maxBytes]; int n = fs.Read(buf, 0, buf.Length);
            return Convert.ToHexString(md5.ComputeHash(buf, 0, n));
        }
        catch { return null; }
    }

    public static void ToRecycleBin(string file) =>
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
}
