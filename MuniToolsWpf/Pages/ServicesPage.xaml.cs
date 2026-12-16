using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace MuniTools.Pages;

public partial class ServicesPage : UserControl
{
    List<ServiceItem> _svc; List<TaskItem> _tasks;

    public ServicesPage()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (_svc != null) return;
            var svc = Task.Run(Services.Load);
            var tasks = Task.Run(() => { try { return ScheduledTasks.Load(); } catch { return new List<TaskItem>(); } });
            _svc = await svc; _tasks = await tasks;
            Busy.Visibility = Visibility.Collapsed;
            Filter(null, null);
        };
    }

    void Switch(object s, RoutedEventArgs e)
    {
        if (SvcList == null) return;
        SvcList.Visibility = TabSvc.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TaskList.Visibility = TabSvc.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        Filter(null, null);
    }

    void Filter(object s, RoutedEventArgs e)
    {
        if (_svc == null || Search == null) return;
        var q = Search.Text.Trim(); bool ms = ShowMs.IsChecked == true;
        Placeholder.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        bool M(string a) => q.Length == 0 || (a?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false);
        if (TabSvc.IsChecked == true)
        {
            var v = _svc.Where(x => (ms || !x.IsMicrosoft) && (M(x.Display) || M(x.Name) || M(x.Company))).ToList();
            SvcList.ItemsSource = v;
            Count.Text = $"{v.Count} serviço(s)  •  {v.Count(x => x.Running)} rodando" + (ms ? "" : $"  •  {_svc.Count(x => x.IsMicrosoft)} do Windows ocultos");
        }
        else
        {
            var v = _tasks.Where(x => (ms || !x.IsMicrosoft) && (M(x.Name) || M(x.Action) || M(x.Author))).ToList();
            TaskList.ItemsSource = v;
            Count.Text = $"{v.Count} tarefa(s)  •  {v.Count(x => x.IsEnabled)} ativa(s)" + (ms ? "" : $"  •  {_tasks.Count(x => x.IsMicrosoft)} do Windows ocultas");
        }
    }

    async void StartStop(object s, RoutedEventArgs e)
    {
        if (((FrameworkElement)s).Tag is not ServiceItem it) return;
        if (it.Running && it.Critical && !Dialog.Ask("Serviço importante do Windows", $"Parar \"{it.Display}\" pode causar problemas até reiniciar. Continuar?", "Parar", "Cancelar", DlgKind.Warning)) return;
        ((Button)s).IsEnabled = false;
        if (it.Running) await Task.Run(it.StopNow); else await Task.Run(it.StartNow);
        ((Button)s).IsEnabled = true;
    }
}
