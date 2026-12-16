using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
namespace MuniTools;
public class NotNullToVis : IValueConverter
{
    public object Convert(object v, Type t, object p, CultureInfo c) => v == null || (v is string s && s.Length == 0) ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}
