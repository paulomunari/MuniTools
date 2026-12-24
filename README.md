<p align="center">
  <img src="MuniToolsWpf/Assets/logo256.png" width="96" alt="MuniTools">
</p>

<h1 align="center">MuniTools</h1>
<p align="center"><b>Cuide do seu PC num só lugar.</b><br>
Temperaturas, limpeza, espaço em disco, segurança, atualizações e otimização do Windows, num programa leve e fácil para qualquer pessoa. Em português, inglês e espanhol.</p>

<p align="center">
  <a href="https://github.com/paulomunari/MuniTools/releases/latest/download/MuniTools-Setup.exe"><b>⬇ Baixar para Windows</b></a> &nbsp;·&nbsp;
  <a href="https://paulomunari.com.br/MuniTools/"><b>🌐 Página do projeto</b></a><br>
  <sub>Também em <a href="https://paulomunari.com.br/MuniTools/en/">English</a> · <a href="https://paulomunari.com.br/MuniTools/es/">Español</a></sub>
</p>

<p align="center"><img src="docs/telas/home.png" width="820" alt="Tela inicial"></p>

## Por que o MuniTools?

Em vez de instalar quatro ou cinco programas diferentes (um para ver temperaturas, outro para limpar, outro para analisar o disco, outro para otimizar), o MuniTools junta tudo com uma linguagem simples. Quem entende mais pode abrir os **detalhes técnicos** de cada item.

- **Sem propaganda, sem coleta de dados, sem assinatura.**
- Tudo que mexe no sistema é **reversível**: ponto de restauração antes, Lixeira em vez de apagar, ajustes que podem ser desfeitos.

## Funções

| | |
|---|---|
| ⚡ **Acelerar em 1 clique** | Limpeza, ajustes seguros e remoção de apps inúteis, com ponto de restauração antes |
| 🛡️ **Segurança** | Antivírus, firewall, UAC, acesso remoto, SMBv1, Secure Boot, saúde do SSD |
| 🔄 **Atualizações** | Windows Update (mesmo se estiver desativado), drivers e programas via winget |
| 🔒 **Privacidade** | Quem usou câmera e microfone, bloqueador de anúncios, verificação de senha vazada |
| 🧰 **Reparar e backup** | Pontos de restauração, backup de drivers, SFC/DISM/chkdsk, dispositivos com problema |
| 🌡️ **Sensores** | Temperatura, cooler, uso, clocks e consumo, com alertas |
| 📊 **Processos** | O que está pesando agora, agrupado por programa |
| 🔥 **Teste de estresse** | Confere se o resfriamento aguenta carga máxima |
| 💽 **Espaço em disco** | Mapa visual do que ocupa o disco (leitura direta da MFT no NTFS) |
| 🧹 **Limpeza** | Temporários, caches de navegadores, Windows Update, Lixeira |
| 📁 **Arquivos** | Grandes e antigos, organizar Downloads, destruidor de arquivos |
| 🧬 **Duplicados** | Arquivos idênticos, mesmo com nomes diferentes |
| 🗑️ **Desinstalar** | Programas e apps do Windows, com limpeza de sobras |
| ⚙️ **Otimizar / Inicialização / Serviços** | Ajustes do Windows, programas que iniciam com o PC, serviços e tarefas |
| 🔋 **Energia e bateria** | Planos de energia e saúde da bateria |
| 🌐 **Rede** | Teste de velocidade, ping, DNS, reparo de internet, quem está usando a rede |
| 🤖 **Automação** | Limpeza semanal, iniciar com o Windows, alerta de temperatura |

## Telas

| | |
|---|---|
| <img src="docs/telas/sensors.png" alt="Sensores"> | <img src="docs/telas/security.png" alt="Segurança"> |
| <img src="docs/telas/clean.png" alt="Limpeza"> | <img src="docs/telas/stress.png" alt="Teste de estresse"> |
| <img src="docs/telas/repair.png" alt="Reparar e backup"> | <img src="docs/telas/privacy.png" alt="Privacidade"> |
| <img src="docs/telas/boost.png" alt="Acelerar em 1 clique"> | <img src="docs/telas/net.png" alt="Rede e internet"> |

| <img src="docs/telas/search.png" alt="Busca de recursos"> | <img src="docs/telas/sysinfo.png" alt="Meu PC"> |
| <img src="docs/telas/about.png" alt="Sobre e atualizações"> | |

<sub>Capturas feitas no modo demonstração, com dados de exemplo.</sub>

## Instalação

1. Baixe o [**MuniTools-Setup.exe**](https://github.com/paulomunari/MuniTools/releases/latest/download/MuniTools-Setup.exe) (sempre a versão mais recente).
2. Abra e clique em **Instalar**. Não precisa instalar mais nada.

Requisitos: Windows 10 (1809+) ou Windows 11, 64 bits. O programa pede permissão de administrador porque lê sensores e ajusta o sistema.

> O Windows pode mostrar o aviso "O Windows protegeu o computador" na primeira vez, porque o programa ainda não tem assinatura digital. Clique em **Mais informações → Executar assim mesmo**.

## Compilar

Precisa do [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
.\build.ps1 -Version 1.3.0
```

Gera `dist\portable\MuniTools.exe` (portátil) e `dist\MuniTools-Setup-<versão>.exe` (instalador).

## Idiomas

O programa e a página do projeto estão em português (Brasil), inglês e espanhol.

- **Programa:** segue o idioma do Windows (português, espanhol ou, nos demais, inglês). Dá para trocar na tela **Sobre e atualizações** → **Idioma**.
- **Página:** [Português](https://paulomunari.com.br/MuniTools/) · [English](https://paulomunari.com.br/MuniTools/en/) · [Español](https://paulomunari.com.br/MuniTools/es/)

## Atualizações

O MuniTools procura versões novas sozinho (uma vez por dia, dá para desligar) e sempre pergunta antes de instalar. Também dá para procurar na tela **Sobre e atualizações**.

## Onde baixar

- Download direto: [MuniTools-Setup.exe](https://github.com/paulomunari/MuniTools/releases/latest/download/MuniTools-Setup.exe)
- Página do projeto: [paulomunari.com.br/MuniTools](https://paulomunari.com.br/MuniTools/) ([EN](https://paulomunari.com.br/MuniTools/en/) · [ES](https://paulomunari.com.br/MuniTools/es/))
- Site oficial: [paulomunari.com.br](https://paulomunari.com.br)
- Contato: [contato@paulomunari.com.br](mailto:contato@paulomunari.com.br)
- GitHub: [Releases](https://github.com/paulomunari/MuniTools/releases/latest)

## Licença

[PolyForm Internal Use 1.0.0](LICENSE.md): qualquer pessoa ou empresa pode usar e modificar, inclusive no trabalho. Não é permitido vender nem redistribuir cópias, originais ou modificadas. Sem garantia: o autor não responde por danos causados pelo uso. Resumo nos [termos de uso](https://paulomunari.com.br/termos/).

## Apoie

Se o MuniTools te ajudou, considere apoiar o projeto. Isso mantém o programa gratuito e sem propaganda.
