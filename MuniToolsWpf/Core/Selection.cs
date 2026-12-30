using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MuniTools;

/// Barra de seleção igual em todas as listas: Tudo, Nada, Inverter e Recomendados, com o total marcado.
/// A página diz como ler e marcar cada item (Setup) e chama Refresh quando a lista ou as marcas mudam.
public class SelectionBar : WrapPanel
{
    Func<IEnumerable<object>> _items = () => Enumerable.Empty<object>();
    Func<object, bool> _get; Action<object, bool> _set;
    Func<object, bool> _recommended, _selectable = _ => true;
    Func<object, long> _size;
    Action _changed;
    object _anchor;
    bool _busy;
    readonly TextBlock _count = Ui.T("", "Sub", wrap: false);
    readonly Button _rec;

    public SelectionBar()
    {
        VerticalAlignment = VerticalAlignment.Center;
        Children.Add(Make("Tudo", "Marcar todos os itens da lista", () => Apply(_ => true)));
        Children.Add(Make("Nada", "Desmarcar todos os itens da lista", () => Apply(_ => false)));
        Children.Add(Make("Inverter", "Trocar o que está marcado pelo que não está", () => Apply(i => !_get(i))));
        _rec = Make("Recomendados", "Marcar só o que é seguro ou indicado para a maioria das pessoas", () => Apply(i => _recommended(i)));
        Children.Add(_rec);
        _count.VerticalAlignment = VerticalAlignment.Center; _count.Margin = new Thickness(8, 0, 0, 0);
        _count.ToolTip = "Segure Shift e clique em outro item para marcar todos entre os dois";
        Children.Add(_count);
    }

    static Button Make(string text, string tip, Action click)
    {
        var b = new Button { Content = text, ToolTip = tip, Style = Ui.S("Ghost"), Padding = new Thickness(10, 4, 10, 4) };
        b.Click += (_, _) => click();
        return b;
    }

    /// items: os itens visíveis agora, na ordem da tela. recommended e size são opcionais.
    public void Setup(Func<IEnumerable<object>> items, Func<object, bool> get, Action<object, bool> set,
        Func<object, bool> recommended = null, Func<object, bool> selectable = null, Func<object, long> size = null, Action changed = null)
    {
        _items = items; _get = get; _set = set; _recommended = recommended; _size = size; _changed = changed;
        if (selectable != null) _selectable = selectable;
        _rec.Visibility = recommended == null ? Visibility.Collapsed : Visibility.Visible;
        Refresh();
    }

    List<object> Items() => _items().Where(_selectable).ToList();

    void Apply(Func<object, bool> want)
    {
        if (_get == null) return;
        _busy = true;
        try { foreach (var i in Items()) { bool w = want(i); if (_get(i) != w) _set(i, w); } }
        finally { _busy = false; }
        _anchor = null;
        Refresh(); _changed?.Invoke();
    }

    /// Chamar no Click da caixa de marcação: com Shift, repete a marca em todos entre o último clique e este.
    public void Clicked(object item)
    {
        if (_get == null) return;
        var list = Items(); int a = _anchor == null ? -1 : list.IndexOf(_anchor), b = list.IndexOf(item);
        if (a >= 0 && b >= 0 && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            bool on = _get(item);
            _busy = true;
            try { for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) if (_get(list[i]) != on) _set(list[i], on); }
            finally { _busy = false; }
        }
        _anchor = item;
        Refresh(); _changed?.Invoke();
    }

    /// Atualiza o contador e esconde a barra quando não há o que marcar.
    public void Refresh()
    {
        if (_busy || _get == null) return;
        var list = Items(); var sel = list.Where(_get).ToList();
        Visibility = list.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        var text = list.Count == 1 ? $"{sel.Count} de 1 marcado" : $"{sel.Count} de {list.Count} marcados";
        long total = _size == null ? 0 : sel.Sum(_size);
        _count.Text = total > 0 ? $"{text}  •  {Util.Size(total)}" : text;
    }
}
