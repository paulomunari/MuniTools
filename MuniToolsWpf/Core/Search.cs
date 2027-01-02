using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace MuniTools;

/// Busca de recursos no menu. Cada item leva a uma tela e tem palavras nos 3 idiomas,
/// com sinônimos e jeitos comuns de pedir ("quero ver a saúde do HD", "check SSD health").
/// A pessoa pode buscar em qualquer idioma; título e dica aparecem no idioma do app.
public static class FeatureSearch
{
    public record Item(string Key, string Glyph, string[] Title, string[] Hint, string[] Words, HashSet<string> TitleWords, string Anchor)
    {
        public string TitleText => Pick(Title);
        public string HintText => Pick(Hint);
    }

    static string Pick(string[] t) => t[L.Lang == "en" ? 1 : L.Lang == "es" ? 2 : 0];

    static Item E(string key, string glyph, string title, string hint, string words, string anchor = null)
    {
        var t = title.Split('|'); var h = hint.Split('|');
        var all = Words(string.Join(' ', t) + " " + words).Where(w => !Stop.Contains(w)).Distinct().ToArray();
        return new Item(key, glyph, t, h, all, new HashSet<string>(Words(title)), anchor);
    }

    static readonly HashSet<string> Stop = new(Words(
        "quero queria gostaria ver olhar como meu minha meus minhas o a os as do da dos das de no na nos nas em um uma umas uns para pra pro por que e ou se eu esta estao ta tá " +
        "mais saber fazer onde qual quais tem ter pc computador maquina isso esse essa ele ela com sem " +
        "i want wanna to see my the an of on in for how do does is are check show me what which can find computer and or it this with " +
        "quiero queria ver mi mis el la los las del en un una unos para por como y es esta estan mostrar hacer donde cual computadora con sin"));

    public static readonly Item[] Items =
    {
        E("sysinfo", "\uEDA2", "Saúde do HD e do SSD|HDD and SSD health|Salud del HDD y del SSD",
          "Estado, desgaste e temperatura de cada disco, em Meu PC|Status, wear and temperature of each drive, in My PC|Estado, desgaste y temperatura de cada disco, en Mi PC",
          "saude disco discos hd hdd ssd nvme m2 sata smart desgaste vida util morrendo estragando defeito falhando temperatura " +
          "health drive drives disk disks hard wear lifespan life dying failing bad status " +
          "salud desgaste vida estado danado falla", "Discos e saúde"),
        E("sysinfo", "\uE7F8", "Peças do PC|PC specs|Componentes de la PC",
          "Processador, placa-mãe, memória, placa de vídeo e Windows, em Meu PC|Processor, motherboard, memory, graphics card and Windows, in My PC|Procesador, placa base, memoria, tarjeta de video y Windows, en Mi PC",
          "configuracao ficha tecnica pecas hardware processador cpu placa mae memoria ram video gpu modelo serie numero windows versao meu pc " +
          "specs specifications hardware processor motherboard memory graphics card model serial version system info information " +
          "especificaciones ficha componentes procesador placa base memoria tarjeta modelo version informacion sistema"),
        E("security", "\uE83D", "Segurança do Windows|Windows security|Seguridad de Windows",
          "Antivírus, firewall, UAC, Secure Boot e outras proteções|Antivirus, firewall, UAC, Secure Boot and other protections|Antivirus, firewall, UAC, Secure Boot y otras protecciones",
          "seguranca protecao protegido antivirus virus defender firewall uac bitlocker smartscreen rdp smb secure boot hacker invadido malware " +
          "security protection protected antivirus virus firewall hacked malware threat " +
          "seguridad proteccion protegido antivirus virus amenaza hackeado"),
        E("scan", "\uE9D5", "Verificação completa|Full check|Verificación completa",
          "Vírus, imagem do Windows, arquivos do sistema e erros no disco, numa só tela|Viruses, Windows image, system files and disk errors, on one screen|Virus, imagen de Windows, archivos del sistema y errores del disco, en una sola pantalla",
          "verificar verificacao escanear scanear scan completo virus malware defender offline sfc dism chkdsk cmd prompt erros disco corrompido agendar reparo " +
          "check scan full virus malware defender offline command prompt errors disk corrupted schedule repair " +
          "revisar revision escanear analizar completo virus defender errores disco danado programar reparacion"),
        E("updates", "\uE895", "Atualizações do Windows e programas|Windows and app updates|Actualizaciones de Windows y programas",
          "Windows Update, drivers e versões novas dos programas instalados|Windows Update, drivers and new versions of installed apps|Windows Update, controladores y versiones nuevas de los programas",
          "atualizacao atualizacoes atualizar windows update driver drivers programas desatualizado versao nova winget chocolatey choco scoop loja store ignorar nvidia amd intel fabricante " +
          "update updates upgrade outdated patch drivers apps new version " +
          "actualizacion actualizaciones actualizar controladores desactualizado parche"),
        E("privacy", "\uE72E", "Câmera, microfone e localização|Camera, microphone and location|Cámara, micrófono y ubicación",
          "Veja quais apps usaram cada um e desligue o acesso, em Privacidade|See which apps used each one and turn off access, in Privacy|Mira qué apps usaron cada uno y desactiva el acceso, en Privacidad",
          "privacidade camera webcam microfone mic localizacao gps espionando espiao " +
          "privacy camera webcam microphone mic location spying spy " +
          "privacidad camara microfono ubicacion espiando espia", "Câmera, microfone e localização"),
        E("privacy", "\uE72E", "Bloquear anúncios e rastreadores|Block ads and trackers|Bloquear anuncios y rastreadores",
          "Bloqueio em todos os navegadores de uma vez, em Privacidade|Blocks them in every browser at once, in Privacy|Bloqueo en todos los navegadores a la vez, en Privacidad",
          "anuncio anuncios propaganda propagandas bloqueador adblock rastreador rastreadores hosts sites maliciosos " +
          "ads advertising adblock blocker tracker trackers malicious sites " +
          "anuncios publicidad bloqueador rastreadores sitios", "Bloqueador de anúncios e rastreadores"),
        E("privacy", "\uE8D7", "Minha senha vazou?|Was my password leaked?|¿Se filtró mi contraseña?",
          "Confere se a senha aparece em vazamentos conhecidos, em Privacidade|Checks if the password shows up in known leaks, in Privacy|Comprueba si la contraseña aparece en filtraciones, en Privacidad",
          "senha senhas vazou vazamento vazada segura hackeada pwned " +
          "password passwords leaked leak breach pwned safe " +
          "contrasena filtro filtrada filtracion segura", "Minha senha vazou?"),
        E("privacy", "\uE839", "Quem está usando a internet|What's using the internet|Quién está usando internet",
          "Programas conectados agora; bloqueie um com um clique, em Privacidade|Apps connected right now; block one with a click, in Privacy|Programas conectados ahora; bloquea uno con un clic, en Privacidad",
          "conexoes conectados portas abertas bloquear programa internet consumo banda firewall " +
          "connections connected open ports block app internet bandwidth " +
          "conexiones conectados puertos abiertos bloquear programa", "Quem está usando a internet"),
        E("repair", "\uE90F", "Ponto de restauração|Restore point|Punto de restauración",
          "Crie um ponto ou volte o Windows para antes de um problema, em Reparar e backup|Create one or roll Windows back to before a problem, in Repair and backup|Crea uno o vuelve Windows a antes de un problema, en Reparar y respaldo",
          "ponto restauracao restaurar voltar backup copia seguranca desfazer " +
          "restore point system restore rollback backup undo " +
          "punto restauracion restaurar volver respaldo copia", "Pontos de restauração"),
        E("repair", "\uE90F", "Consertar o Windows|Fix Windows|Reparar Windows",
          "SFC e DISM para arquivos corrompidos do sistema, em Reparar e backup|SFC and DISM for corrupted system files, in Repair and backup|SFC y DISM para archivos dañados del sistema, en Reparar y respaldo",
          "reparar consertar arrumar corrigir corrompido corrompidos erro erros tela azul travando sfc dism problema " +
          "repair fix broken corrupted error errors blue screen bsod crash crashing problem " +
          "reparar arreglar corregir danado danados error pantalla azul problema", "Verificar e reparar o Windows"),
        E("repair", "\uE772", "Backup e problemas de drivers|Driver backup and problems|Respaldo y problemas de controladores",
          "Copie os drivers e veja dispositivos com erro, em Reparar e backup|Copy your drivers and see devices with errors, in Repair and backup|Copia los controladores y mira dispositivos con error, en Reparar y respaldo",
          "driver drivers dispositivo dispositivos backup copia erro amarelo gerenciador " +
          "driver drivers device devices backup error manager " +
          "controlador controladores dispositivo dispositivos respaldo error", "Backup de drivers"),
        E("sensors", "\uE9D9", "Temperatura e cooler|Temperature and fans|Temperatura y ventiladores",
          "Temperatura do processador e da placa de vídeo, rotação dos coolers, em Sensores|CPU and GPU temperature, fan speed, in Sensors|Temperatura del procesador y de la tarjeta de video, velocidad de ventiladores, en Sensores",
          "temperatura temperaturas quente esquentando superaquecendo calor graus cooler coolers ventoinha ventilador rpm sensor sensores voltagem " +
          "temperature temp hot overheating heat degrees fan fans rpm sensor sensors voltage " +
          "temperatura caliente calentando sobrecalentamiento calor grados ventilador ventiladores sensor sensores"),
        E("procs", "\uE7C4", "O que está deixando o PC lento|What's slowing the PC down|Qué está volviendo lenta la PC",
          "Programas abertos e quanto usam de processador e memória, em Processos|Running apps and how much CPU and memory they use, in Processes|Programas abiertos y cuánto usan de procesador y memoria, en Procesos",
          "processos processo programas abertos lento lentidao pesado travando uso cpu memoria ram consumo gerenciador tarefas fechar " +
          "processes process running slow heavy usage cpu memory ram task manager kill close " +
          "procesos proceso lenta lento pesado uso memoria administrador tareas cerrar"),
        E("stress", "\uE945", "Teste de estresse|Stress test|Prueba de estrés",
          "Põe o processador no máximo e vê se o resfriamento aguenta|Pushes the CPU to the max and checks if the cooling holds up|Lleva el procesador al máximo y ve si el enfriamiento aguanta",
          "estresse stress teste testar cooler pasta termica resfriamento aguenta benchmark " +
          "stress test cooling thermal paste benchmark burn " +
          "estres prueba probar enfriamiento pasta termica"),
        E("disk", "\uEDA2", "O que ocupa o disco|What's using disk space|Qué ocupa el disco",
          "Mapa das pastas e arquivos maiores, em Espaço em disco|Map of the biggest folders and files, in Disk space|Mapa de las carpetas y archivos más grandes, en Espacio en disco",
          "espaco disco cheio lotado ocupando ocupa pastas grandes armazenamento gb hd ssd " +
          "space disk full storage usage folders big largest drive " +
          "espacio disco lleno ocupa carpetas grandes almacenamiento"),
        E("clean", "\uE74D", "Limpar o PC e liberar espaço|Clean up and free space|Limpiar la PC y liberar espacio",
          "Temporários, Lixeira, caches e restos de atualizações, em Limpeza|Temp files, Recycle Bin, caches and update leftovers, in Cleanup|Temporales, Papelera, cachés y restos de actualizaciones, en Limpieza",
          "limpar limpeza liberar espaco lixo temporarios temp lixeira cache caches navegador " +
          "clean cleanup cleaner free space junk temp temporary recycle bin cache browser " +
          "limpiar limpieza liberar espacio basura temporales papelera cache"),
        E("files", "\uE8B7", "Arquivos grandes e esquecidos|Large, forgotten files|Archivos grandes y olvidados",
          "Vídeos, ISOs, backups e instaladores antigos, em Arquivos|Videos, ISOs, backups and old installers, in Files|Videos, ISO, respaldos e instaladores viejos, en Archivos",
          "arquivos grandes esquecidos videos iso backup instaladores antigos downloads organizar pastas " +
          "files large big forgotten videos iso installers old downloads organize " +
          "archivos grandes olvidados videos instaladores viejos descargas organizar", "Arquivos grandes e esquecidos"),
        E("files", "\uE74D", "Apagar arquivo de vez|Shred a file for good|Borrar archivo para siempre",
          "Destruidor que impede a recuperação, em Arquivos|Shredder that prevents recovery, in Files|Destructor que impide recuperarlo, en Archivos",
          "apagar definitivo destruir destruidor triturar sigiloso recuperacao seguro " +
          "delete permanently shred shredder wipe secure erase recovery " +
          "borrar definitivo destruir destructor triturar recuperacion", "Destruidor de arquivos"),
        E("dups", "\uE8C8", "Arquivos duplicados|Duplicate files|Archivos duplicados",
          "Encontre cópias iguais de fotos, vídeos e documentos|Find identical copies of photos, videos and documents|Encuentra copias iguales de fotos, videos y documentos",
          "duplicados duplicadas repetidos repetidas copias iguais fotos " +
          "duplicate duplicates copies identical same photos " +
          "duplicados repetidos copias iguales fotos"),
        E("uninstall", "\uE74C", "Desinstalar programas|Uninstall programs|Desinstalar programas",
          "Remove o programa e procura as sobras|Removes the app and looks for leftovers|Quita el programa y busca restos",
          "desinstalar remover tirar apagar programa programas aplicativo sobras " +
          "uninstall remove delete program programs app apps software leftovers " +
          "desinstalar quitar eliminar borrar programa programas aplicacion restos"),
        E("appx", "\uE71D", "Apps que vêm com o Windows|Built-in Windows apps|Apps que vienen con Windows",
          "Remova apps da Microsoft Store que ninguém usa, em Apps do Windows|Remove Microsoft Store apps nobody uses, in Windows apps|Quita apps de Microsoft Store que nadie usa, en Apps de Windows",
          "apps aplicativos windows store loja bloatware inuteis xbox candy pre instalados remover " +
          "apps builtin store bloatware preinstalled xbox remove debloat " +
          "apps aplicaciones tienda bloatware preinstaladas quitar"),
        E("tweaks", "\uE713", "Deixar o Windows mais leve|Make Windows lighter|Hacer Windows más liviano",
          "Ajustes de desempenho e de privacidade que dá para desfazer, em Otimizar|Performance and privacy tweaks you can undo, in Optimize|Ajustes de rendimiento y privacidad que se pueden deshacer, en Optimizar",
          "otimizar otimizacao ajustes leve rapido desempenho performance telemetria animacoes efeitos jogos game " +
          "optimize optimization tweaks faster performance telemetry animations effects gaming " +
          "optimizar optimizacion ajustes liviano rapido rendimiento telemetria animaciones juegos"),
        E("boost", "\uE945", "Acelerar o PC em 1 clique|Speed up the PC in 1 click|Acelerar la PC en 1 clic",
          "Os ajustes seguros que mais ajudam, com ponto de restauração antes|The safe tweaks that help most, with a restore point first|Los ajustes seguros que más ayudan, con punto de restauración antes",
          "acelerar rapido rapida lento lentidao melhorar turbo boost clique " +
          "speed up faster fast slow boost improve one click " +
          "acelerar rapida rapido lenta lento mejorar clic"),
        E("startup", "\uE7E8", "Programas que abrem com o Windows|Apps that start with Windows|Programas que inician con Windows",
          "Ligar mais rápido desativando o que não precisa, em Inicialização|Boot faster by turning off what you don't need, in Startup|Arranca más rápido desactivando lo que no necesitas, en Inicio",
          "inicializacao iniciar inicio ligar demora boot startup abrem sozinhos " +
          "startup boot slow start launch autostart " +
          "inicio arranque arrancar encender tarda"),
        E("services", "\uE912", "Serviços e tarefas agendadas|Services and scheduled tasks|Servicios y tareas programadas",
          "Veja e desative serviços e tarefas de outros programas|See and disable services and tasks from other apps|Mira y desactiva servicios y tareas de otros programas",
          "servicos servico tarefas agendadas agendador segundo plano " +
          "services service scheduled tasks scheduler background " +
          "servicios servicio tareas programadas segundo plano"),
        E("power", "\uE83F", "Bateria e plano de energia|Battery and power plan|Batería y plan de energía",
          "Saúde da bateria do notebook e modo de alto desempenho|Laptop battery health and high performance mode|Salud de la batería de la laptop y modo de alto rendimiento",
          "bateria notebook carga saude energia plano alto desempenho economia " +
          "battery laptop charge health power plan high performance saver " +
          "bateria laptop portatil carga salud energia plan alto rendimiento ahorro", "Bateria"),
        E("net", "\uE839", "Velocidade da internet|Internet speed test|Velocidad de internet",
          "Download, upload e ping, em Rede e internet|Download, upload and ping, in Network|Descarga, subida y ping, en Red e internet",
          "velocidade internet teste speedtest download upload ping lag latencia lenta wifi " +
          "speed internet test speedtest download upload ping lag latency slow wifi " +
          "velocidad internet prueba descarga subida ping latencia lenta"),
        E("net", "\uE839", "Internet com problema e DNS|Internet problems and DNS|Problemas de internet y DNS",
          "Reparo da conexão e troca de DNS, em Rede e internet|Connection repair and DNS change, in Network|Reparación de la conexión y cambio de DNS, en Red e internet",
          "internet caiu sem conexao problema reparar rede wifi dns cloudflare google " +
          "internet down no connection problem repair network wifi dns reset " +
          "internet caida sin conexion problema reparar red dns", "Internet com problema?"),
        E("auto", "\uE823", "Limpeza automática e alertas|Automatic cleanup and alerts|Limpieza automática y alertas",
          "Limpeza semanal, alerta de temperatura e iniciar com o Windows, em Automação|Weekly cleanup, temperature alert and start with Windows, in Automation|Limpieza semanal, alerta de temperatura e iniciar con Windows, en Automatización",
          "automatico automatica automacao agendar semanal alerta aviso bandeja iniciar windows " +
          "automatic automation schedule weekly alert notification tray " +
          "automatico automatica automatizacion programar semanal alerta aviso bandeja"),
        E("about", "\uE946", "Idioma, versão e atualizar o MuniTools|Language, version and MuniTools updates|Idioma, versión y actualizar MuniTools",
          "Trocar o idioma, ver a versão e a licença, em Sobre|Change language, see version and license, in About|Cambiar el idioma, ver la versión y la licencia, en Acerca de",
          "idioma lingua ingles espanhol portugues versao sobre licenca munitools atualizar " +
          "language english spanish portuguese version about license munitools " +
          "idioma lengua ingles espanol portugues version acerca licencia"),
        E("about", "\uE790", "Tema claro ou escuro|Light or dark theme|Tema claro u oscuro",
          "Mudar as cores do programa, em Sobre e ajuda|Change the program colors, in About and help|Cambiar los colores del programa, en Acerca de y ayuda",
          "tema claro escuro modo noturno cores aparencia fundo branco preto " +
          "theme light dark mode colors appearance white black " +
          "tema claro oscuro modo nocturno colores apariencia fondo blanco negro", "Tema"),
        E("help", "\uE897", "Ajuda e novidades|Help and what's new|Ayuda y novedades",
          "Como usar, o que mudou, onde ficam seus dados e relatar problema|How to use it, what changed, where your data is and report a problem|Cómo usarlo, qué cambió, dónde están tus datos y reportar un problema",
          "ajuda novidades duvida tutorial relatar mudou " +
          "help news changelog tutorial report bug feedback " +
          "ayuda novedades duda tutorial reportar cambio"),
    };

    /// Minúsculas, sem acento e só letras e números ("Saúde do HD/SSD" → saude, do, hd, ssd).
    public static IEnumerable<string> Words(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }
        return sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    static int Score(string q, string w)
    {
        if (q == w) return 4;
        if (q.Length >= 2 && w.StartsWith(q)) return q.Length >= 3 ? 3 : 1;   // ainda digitando
        if (w.Length >= 4 && q.Length - w.Length <= 2 && q.StartsWith(w)) return 3;                          // plural ("drivers", "ssds")
        if (q.Length >= 5 && w.Length >= 5 && Math.Abs(q.Length - w.Length) <= 2 && Dist(q, w) <= (q.Length >= 8 ? 2 : 1)) return 2; // erro de digitação
        return 0;
    }

    static int Dist(string a, string b)
    {
        var p = new int[b.Length + 1]; var c = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) p[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            c[0] = i;
            for (int j = 1; j <= b.Length; j++)
                c[j] = Math.Min(Math.Min(c[j - 1] + 1, p[j] + 1), p[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (p, c) = (c, p);
        }
        return p[b.Length];
    }

    /// Itens que combinam com a busca, do melhor para o pior.
    public static List<Item> Find(string query, int max = 6)
    {
        var all = Words(query ?? "").ToList();
        var q = all.Where(w => !Stop.Contains(w)).ToList();
        if (q.Count == 0) q = all.Where(w => w.Length >= 2).ToList(); // só palavras comuns: usa assim mesmo
        if (q.Count == 0) return new();
        var scored = Items.Select((it, i) =>
        {
            int hits = 0, sum = 0;
            foreach (var t in q)
            {
                int best = 0;
                foreach (var w in it.Words) { var s = Score(t, w); if (s > 0 && it.TitleWords.Contains(w)) s++; if (s > best) best = s; }
                if (best > 0) { hits++; sum += best; }
            }
            return (it, i, hits, sum);
        }).Where(x => x.hits > 0).ToList();
        if (scored.Count == 0) return new();
        int top = scored.Max(x => x.hits);
        return scored.Where(x => x.hits >= Math.Max(1, top - 1))
                     .OrderByDescending(x => x.hits).ThenByDescending(x => x.sum).ThenBy(x => x.i)
                     .Take(max).Select(x => x.it).ToList();
    }
}
