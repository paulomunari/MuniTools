using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace MuniTools;

public class ServiceItem : Obs
{
    string _status; int _start;
    public string Name { get; init; }
    public string Display { get; init; }
    public string Description { get; init; }
    public string ExePath { get; init; }
    public string Company { get; init; }
    public bool IsMicrosoft { get; init; }
    public bool Critical { get; init; }
    public string Status { get => _status; set { Set(ref _status, value); Raise(nameof(Running)); Raise(nameof(StatusText)); } }
    public bool Running => _status == "Running";
    public string StatusText => _status switch { "Running" => "Rodando", "Stopped" => "Parado", "StartPending" => "Iniciando", "StopPending" => "Parando", _ => _status };
    public string Origin => IsMicrosoft ? "Windows" : string.IsNullOrWhiteSpace(Company) ? "Terceiros" : Company;
    public string Tech => $"Nome interno: {Name}\nExecutável: {ExePath}";
    /// 0 = Automático, 1 = Manual, 2 = Desativado
    public int StartIndex
    {
        get => _start;
        set
        {
            if (value == _start) return;
            if (Critical && value == 2 && !Dialog.Ask("Serviço importante do Windows",
                    $"Desativar \"{Display}\" pode fazer o Windows parar de funcionar direito. Tem certeza?", "Desativar mesmo assim", "Cancelar", DlgKind.Danger))
            { Raise(); return; }
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{Name}", true);
                k.SetValue("Start", value switch { 0 => 2, 1 => 3, _ => 4 }, RegistryValueKind.DWord);
                if (value == 0) k.DeleteValue("DelayedAutostart", false);
                _start = value;
                if (value == 2 && Running) StopNow();
            }
            catch (Exception ex) { Dialog.Show("Não foi possível alterar", ex.Message, DlgKind.Error); }
            Raise();
        }
    }
    public void Init(int start, string status) { _start = start; _status = status; }

    public void StartNow() { try { using var s = new ServiceController(Name); s.Start(); s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15)); } catch (Exception ex) { Dialog.Show("Não iniciou", ex.Message, DlgKind.Error); } Refresh(); }
    public void StopNow() { try { using var s = new ServiceController(Name); s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); } catch (Exception ex) { Dialog.Show("Não parou", ex.Message, DlgKind.Error); } Refresh(); }
    public void Refresh() { try { using var s = new ServiceController(Name); Status = s.Status.ToString(); } catch { } }
}

public static class Services
{
    // Serviços que nunca devem ser desativados sem aviso
    static readonly HashSet<string> CriticalNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs","RpcEptMapper","DcomLaunch","LSM","SamSs","EventLog","PlugPlay","Power","ProfSvc","Winmgmt","CryptSvc","Dhcp","Dnscache",
        "BFE","mpssvc","WinDefend","wuauserv","TrustedInstaller","AudioSrv","AudioEndpointBuilder","Schedule","UserManager","CoreMessagingRegistrar",
        "BrokerInfrastructure","SystemEventsBroker","StateRepository","nsi","LanmanWorkstation","Themes","FontCache","gpsvc","Appinfo","wscsvc","SecurityHealthService","WdNisSvc"
    };

    public static List<ServiceItem> Load()
    {
        var list = new List<ServiceItem>();
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        using var q = new ManagementObjectSearcher("SELECT Name, DisplayName, Description, PathName, StartMode, State FROM Win32_Service");
        foreach (ManagementObject o in q.Get())
        {
            string path = o["PathName"]?.ToString() ?? "";
            string exe = ExtractExe(path);
            string company = null;
            try { if (File.Exists(exe)) company = FileVersionInfo.GetVersionInfo(exe).CompanyName?.Trim(); } catch { }
            bool ms = (company?.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) ?? false) || (exe.StartsWith(win, StringComparison.OrdinalIgnoreCase) && company == null);
            var mode = o["StartMode"]?.ToString();
            var it = new ServiceItem
            {
                Name = o["Name"]?.ToString(), Display = o["DisplayName"]?.ToString(), Description = o["Description"]?.ToString() ?? "Sem descrição.",
                ExePath = path, Company = company, IsMicrosoft = ms, Critical = CriticalNames.Contains(o["Name"]?.ToString() ?? "")
            };
            it.Init(mode == "Auto" ? 0 : mode == "Disabled" ? 2 : 1, o["State"]?.ToString() switch { "Running" => "Running", "Stopped" => "Stopped", var s => s });
            list.Add(it);
        }
        return list.OrderBy(s => s.IsMicrosoft).ThenBy(s => s.Display, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    static string ExtractExe(string path)
    {
        path = Environment.ExpandEnvironmentVariables(path.Trim());
        if (path.StartsWith('"')) { int e = path.IndexOf('"', 1); return e > 0 ? path[1..e] : path; }
        var m = Regex.Match(path, @"^(.+?\.exe)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : path;
    }
}

public class TaskItem : Obs
{
    bool _enabled;
    public string Name { get; init; }
    public string Path { get; init; }
    public string Folder => System.IO.Path.GetDirectoryName(Path)?.Replace('\\', ' ').Trim() is { Length: > 0 } f ? f : "Raiz";
    public string Action { get; init; }
    public string Author { get; init; }
    public string LastRun { get; init; }
    public string NextRun { get; init; }
    public bool IsMicrosoft { get; init; }
    public string SubLine => string.Join("   •   ", new[] { Author, NextRun != null ? "Próxima: " + NextRun : null, LastRun != null ? "Última: " + LastRun : null }.Where(x => !string.IsNullOrEmpty(x)));
    public string Tech => $"Tarefa: {Path}\nExecuta: {Action}";
    internal dynamic Com;
    public bool IsEnabled
    {
        get => _enabled;
        set
        {
            if (value == _enabled) return;
            try { Com.Enabled = value; _enabled = value; } catch (Exception ex) { Dialog.Show("Não foi possível alterar", ex.Message, DlgKind.Error); }
            Raise();
        }
    }
    public void Init(bool e) => _enabled = e;
}

public static class ScheduledTasks
{
    public static List<TaskItem> Load()
    {
        var list = new List<TaskItem>();
        dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        svc.Connect();
        Walk(svc.GetFolder("\\"), list);
        return list.OrderBy(t => t.IsMicrosoft).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    static string Time(dynamic d) { try { DateTime t = d; return t.Year < 2000 ? null : t.ToString("dd/MM/yyyy HH:mm"); } catch { return null; } }

    static void Walk(dynamic folder, List<TaskItem> list)
    {
        foreach (dynamic t in folder.GetTasks(1))
        {
            try
            {
                string action = "";
                try { foreach (dynamic a in t.Definition.Actions) { if ((int)a.Type == 0) { action = $"{a.Path} {a.Arguments}".Trim(); break; } } } catch { }
                string author = null; try { author = t.Definition.RegistrationInfo.Author; } catch { }
                string path = t.Path;
                var it = new TaskItem
                {
                    Name = System.Text.RegularExpressions.Regex.Replace(t.Name, @"\s+S-1-5-[\d\-]+.*$|\s+[0-9A-F]{16}$", ""), Path = path, Action = action, Author = author, Com = t,
                    LastRun = Time(t.LastRunTime), NextRun = Time(t.NextRunTime),
                    IsMicrosoft = path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase) || (author?.Contains("Microsoft") ?? false)
                };
                it.Init((bool)t.Enabled);
                list.Add(it);
            }
            catch { }
        }
        foreach (dynamic f in folder.GetFolders(0)) Walk(f, list);
    }
}
