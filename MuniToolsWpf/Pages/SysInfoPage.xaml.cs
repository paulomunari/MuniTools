using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
namespace MuniTools.Pages;
public partial class SysInfoPage : UserControl
{
    List<InfoSection> _data;
    public SysInfoPage()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (_data != null) return;
            _data = App.Demo ? Demo.SysInfo() : await Task.Run(SysInfo.Collect);
            List.ItemsSource = _data; Busy.Visibility = Visibility.Collapsed;
        };
    }
    async void Copy(object s, RoutedEventArgs e)
    {
        if (_data == null) return;
        Clipboard.SetText(SysInfo.AsText(_data));
        CopyText.Text = "Copiado!"; await Task.Delay(2000); CopyText.Text = "Copiar ficha completa";
    }
}
