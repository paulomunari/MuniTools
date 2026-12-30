using System;
using System.Threading;

namespace MuniTools;

/// Operações que não devem ser cortadas no meio (instalar, desinstalar, limpar, reparar).
/// Quem começa uma guarda o resultado de Begin até terminar; ao sair, o programa pergunta antes.
public static class Work
{
    static int _count;
    public static bool Busy => Volatile.Read(ref _count) > 0 || Scans.Busy;

    public static IDisposable Begin() { Interlocked.Increment(ref _count); return new Token(); }

    sealed class Token : IDisposable
    {
        int _done;
        public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) Interlocked.Decrement(ref _count); }
    }

    /// Para quem precisa fechar ou reiniciar o programa: avisa e devolve true se houver algo em andamento.
    public static bool Blocked()
    {
        if (!Busy) return false;
        Dialog.Show("Há algo em andamento", "O MuniTools precisa fechar para continuar, mas uma operação ainda não terminou. Espere ela acabar e tente de novo.", DlgKind.Warning);
        return true;
    }
}
