using System.Windows;
using System.Windows.Controls;
namespace MuniTools.Pages;
public partial class SensorsPage : UserControl
{
    public SensorsPage() { InitializeComponent(); DataContext = SensorService.I; }
    void Reset(object s, RoutedEventArgs e) => SensorService.I.ResetMinMax();
}
