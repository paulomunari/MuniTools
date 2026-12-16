using System.Windows;
using System.Windows.Controls;
namespace MuniTools.Pages;
public partial class StartupPage : UserControl
{
    public StartupPage() { InitializeComponent(); Reload(null, null); }
    void Reload(object s, RoutedEventArgs e)
    {
        var items = StartupItem.Load();
        List.ItemsSource = items;
        Empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
