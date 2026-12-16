using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace MuniTools;

/// Item de verificação genérico (segurança, saúde) com ação opcional para corrigir.
public class CheckItem : Obs
{
    string _detail; int _level; bool _busy;
    public string Title { get; init; }
    public string Glyph { get; init; } = "";
    public string Tech { get; init; }
    public string ActionText { get; init; }
    public Func<Task> Action { get; init; }
    public string Detail { get => _detail; set => Set(ref _detail, value); }
    public int Level { get => _level; set { Set(ref _level, value); Raise(nameof(Brush)); Raise(nameof(StatusGlyph)); } }
    public bool Busy { get => _busy; set { Set(ref _busy, value); Raise(nameof(CanAct)); } }
    public bool HasAction => Action != null;
    public bool CanAct => Action != null && !_busy;
    public Brush Brush => (Brush)Application.Current.Resources[_level >= 2 ? "Bad" : _level == 1 ? "Warn" : "Good"];
    public string StatusGlyph => _level >= 2 ? "" : _level == 1 ? "" : "";
}
