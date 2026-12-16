using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Text;

namespace MuniTools;

public record InfoRow(string Key, string Value);
public class InfoSection
{
    public string Title { get; init; }
    public string Glyph { get; init; }
    public string Summary { get; set; }
    public List<InfoRow> Rows { get; } = new();
    public void Add(string k, object v) { var s = v?.ToString()?.Trim(); if (!string.IsNullOrEmpty(s)) Rows.Add(new InfoRow(k, s)); }
}

public static class SysInfo
{
    static IEnumerable<ManagementObject> Q(string wql, string ns = @"root\cimv2")
    {
        ManagementObjectCollection col;
        try { col = new ManagementObjectSearcher(ns, wql).Get(); } catch { yield break; }
        foreach (ManagementObject o in col) yield return o;
    }
    static string Gb(object bytes) => bytes == null ? null : Util.Size(Convert.ToInt64(bytes));
    static string Date(object wmi) { try { return ManagementDateTimeConverter.ToDateTime(wmi.ToString()).ToString("dd/MM/yyyy"); } catch { return null; } }

    public static List<InfoSection> Collect()
    {
        var list = new List<InfoSection>();

        var os = new InfoSection { Title = "Sistema", Glyph = "" };
        foreach (var o in Q("SELECT Caption, Version, BuildNumber, OSArchitecture, InstallDate, LastBootUpTime, CSName FROM Win32_OperatingSystem"))
        {
            os.Summary = o["Caption"]?.ToString()?.Replace("Microsoft ", "");
            os.Add("Windows", os.Summary); os.Add("Versão", $"{o["Version"]} (build {o["BuildNumber"]})"); os.Add("Arquitetura", o["OSArchitecture"]);
            os.Add("Nome do PC", o["CSName"]); os.Add("Instalado em", Date(o["InstallDate"]));
            try
            {
                var up = DateTime.Now - ManagementDateTimeConverter.ToDateTime(o["LastBootUpTime"].ToString());
                os.Add("Ligado há", up.TotalDays >= 1 ? $"{(int)up.TotalDays} dia(s) e {up.Hours} h" : $"{up.Hours} h {up.Minutes} min");
            }
            catch { }
        }
        list.Add(os);

        var cpu = new InfoSection { Title = "Processador", Glyph = "" };
        foreach (var o in Q("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, SocketDesignation FROM Win32_Processor"))
        {
            cpu.Summary = o["Name"]?.ToString()?.Trim();
            cpu.Add("Modelo", cpu.Summary); cpu.Add("Núcleos / threads", $"{o["NumberOfCores"]} / {o["NumberOfLogicalProcessors"]}");
            cpu.Add("Frequência base", $"{Convert.ToInt32(o["MaxClockSpeed"]) / 1000.0:0.00} GHz"); cpu.Add("Soquete", o["SocketDesignation"]);
        }
        list.Add(cpu);

        var mb = new InfoSection { Title = "Placa-mãe", Glyph = "" };
        foreach (var o in Q("SELECT Manufacturer, Product, Version FROM Win32_BaseBoard"))
        { mb.Summary = $"{o["Manufacturer"]} {o["Product"]}"; mb.Add("Fabricante", o["Manufacturer"]); mb.Add("Modelo", o["Product"]); mb.Add("Revisão", o["Version"]); }
        foreach (var o in Q("SELECT SMBIOSBIOSVersion, ReleaseDate, Manufacturer FROM Win32_BIOS"))
        { mb.Add("BIOS", $"{o["SMBIOSBIOSVersion"]} ({o["Manufacturer"]})"); mb.Add("Data da BIOS", Date(o["ReleaseDate"])); }
        list.Add(mb);

        var ram = new InfoSection { Title = "Memória RAM", Glyph = "" };
        long total = 0; int used = 0;
        foreach (var o in Q("SELECT Capacity, Speed, ConfiguredClockSpeed, Manufacturer, PartNumber, DeviceLocator FROM Win32_PhysicalMemory"))
        {
            long cap = Convert.ToInt64(o["Capacity"]); total += cap; used++;
            ram.Add(o["DeviceLocator"]?.ToString() ?? $"Pente {used}",
                $"{Util.Size(cap)}  •  {o["ConfiguredClockSpeed"] ?? o["Speed"]} MHz  •  {o["Manufacturer"]?.ToString()?.Trim()} {o["PartNumber"]?.ToString()?.Trim()}");
        }
        int slots = Q("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray").Sum(o => Convert.ToInt32(o["MemoryDevices"] ?? 0));
        ram.Summary = $"{Util.Size(total)} em {used} pente(s)" + (slots > 0 ? $" de {slots} slots" : "");
        ram.Rows.Insert(0, new InfoRow("Total", ram.Summary));
        if (slots > used) ram.Rows.Add(new InfoRow("Dica", $"Sobram {slots - used} slot(s) livre(s) para ampliar a memória."));
        list.Add(ram);

        var gpu = new InfoSection { Title = "Placa de vídeo", Glyph = "" };
        foreach (var o in Q("SELECT Name, DriverVersion, DriverDate, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController"))
        {
            gpu.Summary ??= o["Name"]?.ToString();
            gpu.Add("Modelo", o["Name"]); gpu.Add("Driver", $"{o["DriverVersion"]} ({Date(o["DriverDate"])})");
            if (o["CurrentHorizontalResolution"] != null) gpu.Add("Tela", $"{o["CurrentHorizontalResolution"]} × {o["CurrentVerticalResolution"]} a {o["CurrentRefreshRate"]} Hz");
        }
        list.Add(gpu);

        var disk = new InfoSection { Title = "Discos e saúde", Glyph = "" };
        var health = new[] { "Saudável", "Atenção", "Com defeito", "Desconhecido" };
        var media = new Dictionary<int, string> { [3] = "HD", [4] = "SSD", [5] = "SCM" };
        foreach (var o in Q("SELECT FriendlyName, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage"))
        {
            int hs = Convert.ToInt32(o["HealthStatus"] ?? 3); int mt = Convert.ToInt32(o["MediaType"] ?? 0); int bus = Convert.ToInt32(o["BusType"] ?? 0);
            string busName = bus switch { 17 => "NVMe", 11 => "SATA", 7 => "USB", _ => "" };
            disk.Add(o["FriendlyName"]?.ToString(), $"{(media.TryGetValue(mt, out var m) ? m : "Disco")} {busName}  •  {Gb(o["Size"])}  •  {health[Math.Clamp(hs, 0, 3)]}");
            disk.Summary ??= $"{o["FriendlyName"]} — {health[Math.Clamp(hs, 0, 3)]}";
        }
        if (SensorService.I.SsdLife is float life) disk.Add("Vida útil do SSD", $"{life:0}% restante");
        list.Add(disk);

        var net = new InfoSection { Title = "Rede", Glyph = "" };
        foreach (var o in Q("SELECT Description, IPAddress, MACAddress FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled = TRUE"))
        {
            var ips = (o["IPAddress"] as string[])?.FirstOrDefault(i => i.Contains('.'));
            net.Add(o["Description"]?.ToString(), $"IP {ips}  •  MAC {o["MACAddress"]}");
            net.Summary ??= o["Description"]?.ToString();
        }
        list.Add(net);
        return list;
    }

    public static string AsText(IEnumerable<InfoSection> s)
    {
        var sb = new StringBuilder("Ficha técnica — gerada pelo MuniTools\n");
        foreach (var sec in s) { sb.AppendLine().AppendLine($"== {sec.Title} =="); foreach (var r in sec.Rows) sb.AppendLine($"{r.Key}: {r.Value}"); }
        return sb.ToString();
    }
}
