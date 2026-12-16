using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace MuniTools;

/// Lê a Master File Table do NTFS diretamente (mesma técnica do WizTree).
/// Precisa de administrador. Lança exceção se o volume não for NTFS.
public static class MftScanner
{
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetFilePointerEx(SafeFileHandle h, long dist, out long newPos, uint method);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern unsafe bool ReadFile(SafeFileHandle h, byte* buf, int toRead, out int read, IntPtr ov);

    static unsafe int Read(SafeFileHandle h, Span<byte> buf, long offset)
    {
        if (!SetFilePointerEx(h, offset, out _, 0)) throw new IOException("Falha ao posicionar: " + Marshal.GetLastWin32Error());
        fixed (byte* p = buf)
            if (!ReadFile(h, p, buf.Length, out int read, IntPtr.Zero)) throw new IOException("Falha de leitura: " + Marshal.GetLastWin32Error());
            else return read;
    }

    const long ShowFile = 20L * 1024 * 1024, BigFile = 300L * 1024 * 1024;

    public static ScanResult Scan(string driveRoot)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string letter = driveRoot.Substring(0, 2); // "C:"
        using var h = CreateFile(@"\\.\" + letter, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h.IsInvalid) throw new IOException("Sem acesso ao volume (precisa de administrador).");

        var boot = new byte[512];
        Read(h, boot, 0);
        if (Encoding.ASCII.GetString(boot, 3, 4) != "NTFS") throw new IOException("Volume não é NTFS.");
        int bps = BitConverter.ToUInt16(boot, 0x0B);
        int spcRaw = boot[0x0D];
        long clusterSize = (long)bps * (spcRaw > 0x80 ? 1 << (256 - spcRaw) : spcRaw);
        long mftLcn = BitConverter.ToInt64(boot, 0x30);
        sbyte cpr = (sbyte)boot[0x40];
        int recSize = cpr < 0 ? 1 << -cpr : (int)(cpr * clusterSize);

        // Registro 0 = o próprio $MFT → descobre onde a MFT está espalhada no disco.
        var rec0 = new byte[recSize];
        var tmp = new byte[Math.Max(recSize, (int)clusterSize)];
        Read(h, tmp, mftLcn * clusterSize);
        Array.Copy(tmp, rec0, recSize);
        if (!Fixup(rec0, bps)) throw new IOException("MFT inválida.");
        var runs = MftRuns(rec0, out long mftBytes);
        long total = mftBytes / recSize;

        var parent = new uint[total];
        var size = new long[total];
        var names = new string[total];
        var nameNs = new byte[total];
        var flags = new byte[total]; // 1 = em uso, 2 = pasta

        // Leitura sequencial em blocos grandes
        const int Chunk = 8 * 1024 * 1024;
        var buf = new byte[Chunk];
        long index = 0;
        foreach (var (lcn, clusters) in runs)
        {
            long off = lcn * clusterSize, left = clusters * clusterSize;
            while (left > 0 && index < total)
            {
                int n = (int)Math.Min(Chunk, left);
                int read = Read(h, buf.AsSpan(0, n), off);
                if (read <= 0) break;
                for (int p = 0; p + recSize <= read && index < total; p += recSize, index++)
                    ParseRecord(buf.AsSpan(p, recSize), index, bps, parent, size, names, nameNs, flags);
                off += read; left -= read;
                Interlocked.Exchange(ref DiskScanner.Counter, index);
            }
        }

        // ---- Monta a árvore ----
        var exts = new Dictionary<string, long[]>(StringComparer.OrdinalIgnoreCase);
        var big = new List<DNode>();
        var dirs = new DNode[total];
        var small = new long[total]; var smallCnt = new long[total];
        string rootPath = letter + "\\";
        for (long i = 0; i < total; i++)
            if ((flags[i] & 3) == 3 && names[i] != null)
                dirs[i] = new DNode { Name = names[i], IsDir = true };
        var root = dirs[5] ?? throw new IOException("Raiz não encontrada.");
        root.Name = rootPath; root.Path = rootPath;

        long fileCount = 0;
        for (long i = 0; i < total; i++)
        {
            if ((flags[i] & 1) == 0 || names[i] == null || i == 5) continue;
            var par = parent[i] < total ? dirs[parent[i]] : null;
            if (par == null) continue;
            if ((flags[i] & 2) != 0) { dirs[i].Parent = par; par.Children.Add(dirs[i]); continue; }
            fileCount++;
            long len = size[i];
            var nm = names[i];
            int dot = nm.LastIndexOf('.');
            var ext = dot > 0 ? nm.Substring(dot).ToLowerInvariant() : "(sem extensão)";
            if (!exts.TryGetValue(ext, out var a)) exts[ext] = a = new long[2];
            a[0] += len; a[1]++;
            if (len >= ShowFile)
            {
                var fn = new DNode { Name = nm, Size = len, Files = 1, Parent = par };
                par.Children.Add(fn);
                if (len >= BigFile) big.Add(fn);
            }
            else { small[parent[i]] += len; smallCnt[parent[i]]++; }
        }
        for (long i = 0; i < total; i++)
            if (dirs[i] != null && smallCnt[i] > 0)
                dirs[i].Children.Add(new DNode { Name = L.N(smallCnt[i], "{0} arquivo menor", "{0} arquivos menores"), Size = small[i], Files = smallCnt[i], IsGroup = true, Parent = dirs[i] });

        Finish(root, rootPath, 0);
        Interlocked.Exchange(ref DiskScanner.Counter, fileCount);
        return new ScanResult
        {
            Root = root,
            Extensions = exts.Select(k => (k.Key, k.Value[0], k.Value[1])).OrderByDescending(x => x.Item2).ToList(),
            BigFiles = big.OrderByDescending(b => b.Size).Take(40).ToList(),
            Elapsed = sw.Elapsed
        };
    }

    static void Finish(DNode n, string path, int depth)
    {
        n.Path = path;
        if (depth > 200) return; // proteção contra ciclos
        foreach (var c in n.Children)
        {
            if (c.IsGroup) { c.Path = path; continue; }
            var cp = path.EndsWith('\\') ? path + c.Name : path + "\\" + c.Name;
            if (c.IsDir) Finish(c, cp, depth + 1); else c.Path = cp;
        }
        n.Size = 0; n.Files = 0;
        foreach (var c in n.Children) { n.Size += c.Size; n.Files += c.Files; }
        n.Children.Sort((a, b) => b.Size.CompareTo(a.Size));
    }

    static bool Fixup(Span<byte> r, int bps)
    {
        if (r[0] != 'F' || r[1] != 'I' || r[2] != 'L' || r[3] != 'E') return false;
        int usaOff = BitConverter.ToUInt16(r.Slice(4, 2)), usaCnt = BitConverter.ToUInt16(r.Slice(6, 2));
        ushort usn = BitConverter.ToUInt16(r.Slice(usaOff, 2));
        for (int i = 1; i < usaCnt; i++)
        {
            int pos = i * bps - 2;
            if (pos + 2 > r.Length) break;
            if (BitConverter.ToUInt16(r.Slice(pos, 2)) != usn) return false;
            r[pos] = r[usaOff + i * 2]; r[pos + 1] = r[usaOff + i * 2 + 1];
        }
        return true;
    }

    static List<(long lcn, long clusters)> MftRuns(byte[] rec, out long realSize)
    {
        realSize = 0;
        int off = BitConverter.ToUInt16(rec, 0x14);
        while (off + 8 < rec.Length)
        {
            uint type = BitConverter.ToUInt32(rec, off);
            int len = BitConverter.ToInt32(rec, off + 4);
            if (type == 0xFFFFFFFF || len <= 0) break;
            if (type == 0x80 && rec[off + 8] == 1)
            {
                realSize = BitConverter.ToInt64(rec, off + 0x30);
                return DecodeRuns(rec, off + BitConverter.ToUInt16(rec, off + 0x20), off + len);
            }
            off += len;
        }
        throw new IOException("$DATA da MFT não encontrado.");
    }

    static List<(long, long)> DecodeRuns(byte[] b, int p, int end)
    {
        var list = new List<(long, long)>();
        long lcn = 0;
        while (p < end && b[p] != 0)
        {
            int lenBytes = b[p] & 0xF, offBytes = b[p] >> 4; p++;
            long length = 0; for (int i = 0; i < lenBytes; i++) length |= (long)b[p + i] << (8 * i);
            p += lenBytes;
            long delta = 0;
            if (offBytes > 0)
            {
                for (int i = 0; i < offBytes; i++) delta |= (long)b[p + i] << (8 * i);
                if ((b[p + offBytes - 1] & 0x80) != 0) delta |= -1L << (8 * offBytes); // sinal
                p += offBytes;
                lcn += delta;
                list.Add((lcn, length));
            }
            // offBytes == 0 → trecho esparso, ignora
        }
        return list;
    }

    static void ParseRecord(Span<byte> r, long index, int bps, uint[] parent, long[] size, string[] names, byte[] nameNs, byte[] flags)
    {
        if (!Fixup(r, bps)) return;
        ushort f = BitConverter.ToUInt16(r.Slice(0x16, 2));
        if ((f & 1) == 0) return;
        long baseRef = (long)(BitConverter.ToUInt64(r.Slice(0x20, 8)) & 0xFFFFFFFFFFFF);
        long target = baseRef != 0 ? baseRef : index; // registros de extensão pertencem ao registro base
        if (target >= flags.Length) return;
        if (baseRef == 0) flags[target] = (byte)(1 | ((f & 2) != 0 ? 2 : 0));

        int off = BitConverter.ToUInt16(r.Slice(0x14, 2));
        while (off + 16 < r.Length)
        {
            uint type = BitConverter.ToUInt32(r.Slice(off, 4));
            int len = BitConverter.ToInt32(r.Slice(off + 4, 4));
            if (type == 0xFFFFFFFF || len <= 0 || off + len > r.Length) break;
            bool nonRes = r[off + 8] != 0;
            int nameLen = r[off + 9];
            if (type == 0x30 && !nonRes) // $FILE_NAME
            {
                int v = off + BitConverter.ToUInt16(r.Slice(off + 0x14, 2));
                byte ns = r[v + 0x41];
                // Prefere nome Win32/POSIX ao nome curto do DOS (8.3)
                if (names[target] == null || (nameNs[target] == 2 && ns != 2))
                {
                    int nl = r[v + 0x40];
                    names[target] = Encoding.Unicode.GetString(r.Slice(v + 0x42, nl * 2));
                    nameNs[target] = ns;
                    parent[target] = (uint)(BitConverter.ToUInt64(r.Slice(v, 8)) & 0xFFFFFFFFFFFF);
                }
            }
            else if (type == 0x80 && nameLen == 0) // $DATA principal
            {
                if (!nonRes) size[target] = BitConverter.ToUInt32(r.Slice(off + 0x10, 4));
                else if (BitConverter.ToInt64(r.Slice(off + 0x10, 8)) == 0) size[target] = BitConverter.ToInt64(r.Slice(off + 0x30, 8));
            }
            off += len;
        }
    }
}
