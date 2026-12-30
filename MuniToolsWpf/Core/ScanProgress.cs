using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace MuniTools;

/// Andamento de uma verificação: porcentagem, tempo que falta (chkdsk) e partes conferidas (SFC).
public class ScanProgress
{
    static readonly Regex Eta = new(@"ETA:\s*(\d+):(\d\d):(\d\d)");
    readonly object _lock = new();
    int _pct = -1, _parts; TimeSpan? _left;

    public int Percent { get { lock (_lock) return _pct; } }
    public int Parts { set { lock (_lock) _parts = value; } }
    public void Reset() { lock (_lock) { _pct = -1; _parts = 0; _left = null; } }

    public void Feed(string line)
    {
        if (Scans.Percent(line) is not int v) return;
        var m = Eta.Match(line);
        lock (_lock) { _pct = v; _left = m.Success ? new TimeSpan(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) : null; }
    }

    /// Texto depois do relógio. typical: faixa comum; key: verificação, para lembrar quanto levou neste PC.
    public string Text(string typical, string key)
    {
        int pct, parts; TimeSpan? left; lock (_lock) (pct, parts, left) = (_pct, _parts, _left);
        var s = pct >= 0 ? $"  •  {pct}%" : "";
        if (parts > 0 && pct < 0) s += $"  •  {parts:N0} partes conferidas";
        if (left is { TotalSeconds: > 0 } l) return s + $"  •  falta cerca de {Clock(l)}";
        if (key != null && AppSettings.I.ScanSeconds.TryGetValue(key, out int sec)) return s + $"  •  da última vez levou {Clock(TimeSpan.FromSeconds(sec))}";
        return typical == null ? s : s + $"  •  costuma levar {typical}";
    }

    public static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");

    /// Guarda quanto levou, só quando a verificação chegou ao fim.
    public static void Remember(string key, TimeSpan took, StepResult r)
    {
        if (App.Demo || key == null || r.Level is ScanLevel.Unknown or ScanLevel.Stopped) return;
        AppSettings.I.ScanSeconds[key] = Math.Max(1, (int)took.TotalSeconds); AppSettings.I.Save();
    }

    static readonly Regex Bar = new(@"^\[[= ]*\d{1,3}[.,]\d%[= ]*\]?$");
    /// Barra de texto do DISM: cada passo substitui o anterior, para não encher os detalhes.
    public static bool IsBar(string line) => Bar.IsMatch(line.Trim());
}
