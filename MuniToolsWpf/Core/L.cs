using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace MuniTools;

/// Idiomas: o texto em português é a chave; inglês e espanhol vêm de Lang/en.json e Lang/es.json.
/// Textos com partes variáveis usam {0}, {1}... na chave e na tradução.
/// A tradução é aplicada sozinha em toda a interface (TextBlock, botões, dicas, títulos),
/// então o código continua escrito em português.
public static class L
{
    public static readonly string[] Codes = { "pt", "en", "es" };
    public static readonly string[] Names = { "Português (Brasil)", "English", "Español" };
    public static string Lang { get; private set; } = "pt";
    public static bool IsPt => Lang == "pt";

    static Dictionary<string, string> _exact = new();
    static readonly HashSet<string> _values = new();
    static readonly Regex Bullet = new(@"(\s+•\s+)");
    static List<(Regex rx, string to)> _templates = new();
    static readonly ConcurrentDictionary<string, string> _cache = new();
    static readonly ConcurrentDictionary<string, byte> _missing = new();
    public static IEnumerable<string> Missing => _missing.Keys.OrderBy(x => x);
    static readonly Regex Hole = new(@"\{(\d+)\}");
    static readonly Regex HasWords = new(@"[A-Za-zÀ-ú]{3}|^às$|^de \d"); // os dois últimos: textos curtos que também têm tradução

    /// Escolhe o idioma: configuração salva, argumento --lang xx ou o idioma do Windows.
    public static void Init(string forced = null)
    {
        var want = forced ?? AppSettings.I.Language;
        if (string.IsNullOrEmpty(want) || want == "auto")
        {
            var sys = CultureInfo.InstalledUICulture.TwoLetterISOLanguageName;
            want = sys == "es" ? "es" : sys == "pt" ? "pt" : sys == "en" ? "en" : "en";
        }
        if (!Codes.Contains(want)) want = "pt";
        Lang = want;
        var culture = new CultureInfo(Lang switch { "en" => "en-US", "es" => "es-419", _ => "pt-BR" });
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
        if (IsPt) return;
        try
        {
            using var s = typeof(L).Assembly.GetManifestResourceStream($"Lang.{Lang}.json");
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? new();
            foreach (var (k, v) in map)
            {
                if (string.IsNullOrEmpty(v)) continue;
                _values.Add(v);
                if (Hole.IsMatch(k))
                {
                    // partes fixas escapadas; cada {n} vira um grupo
                    var parts = Hole.Split(k);
                    var rx = "^";
                    for (int i = 0; i < parts.Length; i++)
                        rx += i % 2 == 0 ? Regex.Escape(parts[i]) : $"(?<g{parts[i]}>.+?)";
                    _templates.Add((new Regex(rx + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant), v));
                }
                else _exact[k] = v;
            }
            // modelos com mais texto fixo primeiro (mais específicos)
            _templates = _templates.OrderByDescending(t => Hole.Replace(t.rx.ToString(), "").Length).ToList();
        }
        catch { }
    }

    /// Traduz um texto em português. Se não houver tradução, devolve o original.
    public static string T(string pt)
    {
        if (IsPt || string.IsNullOrWhiteSpace(pt) || !HasWords.IsMatch(pt)) return pt;
        if (_cache.TryGetValue(pt, out var hit)) return hit;
        var r = Translate(pt);
        if (_cache.Count < 20000) _cache[pt] = r;
        return r;
    }

    /// Singular ou plural conforme a contagem: N(1, "{0} arquivo", "{0} arquivos").
    public static string N(long n, string one, string many) => string.Format(n == 1 ? one : many, n.ToString("N0"));

    public static string F(string ptFormat, params object[] args) => string.Format(T(ptFormat), args);

    static string Translate(string pt)
    {
        // espaços nas pontas e quebras de linha preservados
        var lead = pt.Length - pt.TrimStart().Length; var trail = pt.Length - pt.TrimEnd().Length;
        var core = pt.Trim();
        if (_exact.TryGetValue(core, out var v)) return pt[..lead] + v + pt[(pt.Length - trail)..];
        foreach (var (rx, to) in _templates)
        {
            var m = rx.Match(core);
            if (!m.Success) continue;
            var res = Hole.Replace(to, h => { var g = m.Groups["g" + h.Groups[1].Value]; return g.Success ? T(g.Value) : h.Value; });
            return pt[..lead] + res + pt[(pt.Length - trail)..];
        }
        // partes separadas por " • ": traduz cada uma
        if (core.Contains('•'))
        {
            var parts = Bullet.Split(core);
            if (parts.Length > 1) return pt[..lead] + string.Concat(parts.Select((p, i) => i % 2 == 1 ? p : T(p))) + pt[(pt.Length - trail)..];
        }
        // várias linhas: traduz linha por linha
        if (core.Contains('\n'))
        {
            var lines = core.Split('\n');
            if (lines.Length > 1) return pt[..lead] + string.Join("\n", lines.Select(T)) + pt[(pt.Length - trail)..];
        }
        if (App.SelfTest && !_values.Contains(core)) _missing.TryAdd(core, 0);
        return pt;
    }

    // ================= tradução automática da interface =================
    static readonly DependencyPropertyDescriptor TextDesc = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
    static readonly DependencyPropertyDescriptor ContentDesc = DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(ContentControl));
    static readonly DependencyPropertyDescriptor HeaderDesc = DependencyPropertyDescriptor.FromProperty(HeaderedContentControl.HeaderProperty, typeof(HeaderedContentControl));
    static readonly DependencyProperty Hooked = DependencyProperty.RegisterAttached("Hooked", typeof(bool), typeof(L));
    [ThreadStatic] static bool _busy;

    public static void HookUi()
    {
        if (IsPt) return;
        // O Loaded só chega a elementos com handler próprio; o SizeChanged chega a todos na primeira vez
        // que aparecem na tela (inclusive em listas abertas e dicas), antes de serem desenhados.
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, _) => Attach((FrameworkElement)s)), true);
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Attach((FrameworkElement)s)), true);
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.ToolTipOpeningEvent, new ToolTipEventHandler((s, _) => FixToolTip((FrameworkElement)s)), true);
    }

    static readonly DependencyProperty Seen = DependencyProperty.RegisterAttached("Seen", typeof(bool), typeof(L));
    static readonly EventHandler OnText = (s, _) => FixText((TextBlock)s);
    static readonly EventHandler OnContent = (s, _) => FixContent((ContentControl)s);
    static readonly EventHandler OnHeader = (s, _) => FixHeader((HeaderedContentControl)s);

    static void Attach(FrameworkElement fe)
    {
        if (fe is not (TextBlock or ContentControl) || (bool)fe.GetValue(Hooked)) return;
        fe.SetValue(Hooked, true);
        if (!(bool)fe.GetValue(Seen))
        {
            // AddValueChanged segura o elemento na memória: solta quando ele sai da tela e religa se voltar
            fe.SetValue(Seen, true);
            fe.Unloaded += (s, _) => { if (!((FrameworkElement)s).IsLoaded) Detach((FrameworkElement)s); };
            fe.Loaded += (s, _) => Attach((FrameworkElement)s);
        }
        FixToolTip(fe);
        switch (fe)
        {
            case TextBlock tb:
                FixText(tb);
                TextDesc.AddValueChanged(tb, OnText);
                break;
            case ContentControl cc:
                FixContent(cc);
                ContentDesc.AddValueChanged(cc, OnContent);
                if (cc is HeaderedContentControl hc) { FixHeader(hc); HeaderDesc.AddValueChanged(hc, OnHeader); }
                if (cc is Window w) w.Title = T(w.Title);
                break;
        }
    }

    static void Detach(FrameworkElement fe)
    {
        if (!(bool)fe.GetValue(Hooked)) return;
        fe.SetValue(Hooked, false);
        if (fe is TextBlock) TextDesc.RemoveValueChanged(fe, OnText);
        else
        {
            ContentDesc.RemoveValueChanged(fe, OnContent);
            if (fe is HeaderedContentControl) HeaderDesc.RemoveValueChanged(fe, OnHeader);
        }
    }

    static void FixToolTip(FrameworkElement fe)
    {
        if (_busy || fe.ToolTip is not string s) return;
        _busy = true;
        try { var t = T(s); if (t != s) fe.SetCurrentValue(FrameworkElement.ToolTipProperty, t); } finally { _busy = false; }
    }

    // SetCurrentValue troca o valor exibido sem desfazer bindings; quando o binding mudar, traduz de novo.
    static void FixText(TextBlock tb)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            bool bound = System.Windows.Data.BindingOperations.IsDataBound(tb, TextBlock.TextProperty);
            if (!bound && (tb.Inlines.Count > 1 || (tb.Inlines.FirstInline != null && tb.Inlines.FirstInline is not Run)))
            {
                foreach (var run in tb.Inlines.OfType<Run>()) { var t = T(run.Text); if (t != run.Text) run.SetCurrentValue(Run.TextProperty, t); }
                return;
            }
            var s = tb.Text; var t2 = T(s);
            if (t2 != s) tb.SetCurrentValue(TextBlock.TextProperty, t2);
        }
        finally { _busy = false; }
    }

    static void FixContent(ContentControl cc)
    {
        if (_busy || cc.Content is not string s) return;
        _busy = true;
        try { var t = T(s); if (t != s) cc.SetCurrentValue(ContentControl.ContentProperty, t); } finally { _busy = false; }
    }

    static void FixHeader(HeaderedContentControl hc)
    {
        if (_busy || hc.Header is not string s) return;
        _busy = true;
        try { var t = T(s); if (t != s) hc.SetCurrentValue(HeaderedContentControl.HeaderProperty, t); } finally { _busy = false; }
    }

    /// Para o modo de teste: grava os textos que apareceram na tela sem tradução.
    public static void DumpMissing(string file)
    {
        if (IsPt) return;
        try { File.WriteAllLines(file, Missing); } catch { }
    }
}
