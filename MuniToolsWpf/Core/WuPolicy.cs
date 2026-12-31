using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Win32;

namespace MuniTools;

/// Políticas que impedem o Windows Update de falar com a Microsoft. São suspensas só durante a operação.
/// O que foi mudado fica anotado em HKLM (só administradores escrevem lá): se o programa for fechado no meio,
/// a próxima abertura devolve tudo como estava.
public static class WuPolicy
{
    public const string Pol = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", Cache = @"SOFTWARE\Microsoft\WindowsUpdate\UpdatePolicy\GPCache", Journal = @"SOFTWARE\MuniTools-WindowsUpdate";
    static readonly (string sub, string name)[] Flags = { ("", "DisableWindowsUpdateAccess"), ("", "DoNotConnectToWindowsUpdateInternetLocations"), (@"\AU", "UseWUServer") };
    static readonly object Gate = new();

    /// PC de empresa ou escola (domínio ou Entra ID): a política é de quem administra, e o MuniTools não mexe.
    public static bool Managed()
    {
        try
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo")) if (k?.SubKeyCount > 0) return true;
            foreach (var o in Shell.Wmi("SELECT PartOfDomain FROM Win32_ComputerSystem")) if (o["PartOfDomain"] is true) return true;
            return false;
        }
        catch { return true; } // na dúvida, não mexe
    }

    /// Cópias das políticas que o serviço do Windows Update lê de verdade (CacheSet001, CacheSet002...).
    static List<string> Caches(RegistryKey hive, string cache)
    {
        using var k = hive.OpenSubKey(cache);
        return k == null ? new() : k.GetSubKeyNames().Where(n => n.StartsWith("CacheSet", StringComparison.OrdinalIgnoreCase)).Select(n => $@"{cache}\{n}\WindowsUpdate").ToList();
    }

    static bool Swap(RegistryKey hive, string key, string name, int from, int to)
    {
        using var k = hive.OpenSubKey(key, true);
        if (k?.GetValue(name) is not int v || v != from) return false;
        k.SetValue(name, to, RegistryValueKind.DWord); return true;
    }
    static bool Is(RegistryKey hive, string key, string name) { using var k = hive.OpenSubKey(key); return k?.GetValue(name) is int v && v == 1; }

    /// Suspende as que estiverem ligadas. Devolve true se mudou alguma.
    public static bool Suspend(RegistryKey hive, string pol = Pol, string cache = Cache, string journal = Journal)
    {
        lock (Gate)
        {
            if (!Restore(hive, pol, cache, journal)) return false; // outra janela do MuniTools está usando
            bool any = false;
            foreach (var (sub, name) in Flags)
            {
                int where = (Is(hive, pol + sub, name) ? 1 : 0) | (Caches(hive, cache).Any(c => Is(hive, c + sub, name)) ? 2 : 0);
                if (where == 0) continue;
                using (var j = hive.CreateSubKey(journal)) { j.SetValue("pid", Environment.ProcessId); j.SetValue(name, where); } // anota antes de mudar
                Swap(hive, pol + sub, name, 1, 0);
                foreach (var c in Caches(hive, cache)) Swap(hive, c + sub, name, 1, 0);
                any = true;
            }
            return any;
        }
    }

    /// Religa o que foi suspenso. Devolve false se outro MuniTools aberto ainda está no meio da operação.
    public static bool Restore(RegistryKey hive, string pol = Pol, string cache = Cache, string journal = Journal)
    {
        lock (Gate)
        {
            using (var j = hive.OpenSubKey(journal))
            {
                if (j == null) return true;
                if (j.GetValue("pid") is int pid && pid != Environment.ProcessId && Alive(pid)) return false;
                foreach (var (sub, name) in Flags)
                {
                    if (j.GetValue(name) is not int where) continue;
                    // só religa o que está em 0: se alguém apagou a política, não recria
                    if ((where & 1) != 0) Swap(hive, pol + sub, name, 0, 1);
                    // todas as cópias: o Windows pode ter criado outra enquanto a política estava suspensa
                    if ((where & 2) != 0) foreach (var c in Caches(hive, cache)) Swap(hive, c + sub, name, 0, 1);
                }
            }
            hive.DeleteSubKeyTree(journal, false);
            return true;
        }
    }

    static bool Alive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName.StartsWith("MuniTools", StringComparison.OrdinalIgnoreCase); } catch { return false; }
    }

    /// Ao abrir e ao fechar o programa.
    public static void RestorePending() { try { Restore(Registry.LocalMachine); } catch { } }
}
