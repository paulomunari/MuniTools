using System;
using System.Linq;

namespace MuniTools;

/// Novidades de cada versão, embutidas no programa (funcionam sem internet), da mais nova para a mais antiga.
/// Ao mudar o <Version> do csproj, acrescente aqui a versão nova: sem ela, a janela não abre depois de atualizar.
public static class News
{
    public record Entry(string Version, DateTime Date, string[] Items);

    public static readonly Entry[] All =
    {
        new("1.3.0", new(2026, 12, 23), new[]
        {
            "Botão \"?\" (ou F1) com ajuda: como usar, novidades, onde ficam seus dados e como relatar um problema.",
            "Depois de atualizar, o MuniTools mostra uma vez o que mudou.",
        }),
        new("1.2.0", new(2026, 12, 19), new[]
        {
            "Busca no menu (Ctrl+F): escreva o que você quer, como \"PC esquentando\", e vá direto à tela certa.",
            "Limpeza mais rápida: o cálculo do espaço a liberar ficou cerca de 3 vezes mais rápido.",
            "Espaço em disco mais leve: a memória da análise é liberada 5 minutos depois de você sair da tela.",
            "Licença nova: pessoas e empresas podem usar e modificar, mas não vender nem redistribuir.",
        }),
        new("1.1.0", new(2026, 12, 16), new[]
        {
            "Atualização mais segura: o instalador baixado só abre se for idêntico ao publicado.",
            "O MuniTools gasta menos processador quando está minimizado ou perto do relógio.",
            "Em inglês e espanhol, a tela Processos não acumula mais memória.",
        }),
        new("1.0.0", new(2026, 12, 13), new[]
        {
            "Primeira versão do MuniTools, em português, inglês e espanhol.",
        }),
    };

    public static bool HasCurrent => All.Any(e => e.Version == Updater.CurrentText);

    /// Decide na abertura normal se as novidades devem aparecer. Quem abre pela primeira vez só tem a versão gravada.
    public static bool Pending()
    {
        if (App.SelfTest || App.Demo || AppSettings.I.LastSeenVersion == Updater.CurrentText) return false;
        if (AppSettings.HadData && HasCurrent) return true;
        MarkSeen();
        return false;
    }

    public static void MarkSeen() { AppSettings.I.LastSeenVersion = Updater.CurrentText; AppSettings.I.Save(); }
}
