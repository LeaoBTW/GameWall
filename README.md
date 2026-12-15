# Mural de Jogos

Papel de parede para Windows que mostra os seus jogos instalados como uma grade de capas, com o nome embaixo.
Um duplo clique numa capa abre o jogo.

## O que faz

- Lê sozinho os jogos da **Steam** (todas as bibliotecas), da **Epic Games** (launcher novo e antigo) e do **app Xbox / Game Pass**.
- Aceita **pastas com jogos** de fora das lojas. A pasta pode ter subpastas de categorias: o programa desce até achar a pasta de cada jogo.
- Capas: usa as que a Steam já guarda no PC, as do catálogo da Epic, ou baixa da loja da Steam. Dá para trocar qualquer capa por uma imagem sua.
- Aparência: cor de fundo, imagem de fundo, cor da faixa e do texto, tamanho das capas, espaçamento, margens e ordem.
- Abre o jogo com duplo clique (ou um clique) na capa, pela Steam, Epic, Xbox ou direto pelo `.exe`.
- Engrenagem num canto da tela (você escolhe qual) que abre as configurações.
- Fica no canto do relógio e refaz o mural quando a resolução ou os monitores mudam. Pode iniciar com o Windows.

- Estilos **Minimalista** (só as capas) e **Completo** (abas no topo com "Todos" e as pastas que você criar).
- Passar o mouse numa capa faz ela subir um pouco, como na Steam.

O mural é desenhado numa janela própria, na resolução exata de cada monitor (capas nítidas), e só anima a capa sob o mouse.
Com os ícones da área de trabalho visíveis, a janela fica na camada atrás deles. Com os ícones escondidos, ela fica embaixo de todas as outras janelas: em algumas versões do Windows 11 a camada atrás dos ícones não é desenhada nesse caso.
Uma imagem igual fica como papel de parede de reserva, para quando o programa está fechado.

## Como usar

Requer Windows 10/11, [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) e o WebView2 (já vem no Windows 11).

```powershell
dotnet build -c Release
.\bin\Release\net8.0-windows\MuralDeJogos.exe
```

Na primeira vez abre a janela de configurações. As mudanças entram no papel de parede sozinhas.

## Como funciona

| Parte | Arquivo |
|---|---|
| Leitura da Steam | `Scanners.cs` (`libraryfolders.vdf`, `appmanifest_*.acf`, `appcache\librarycache`) |
| Epic, Xbox e pastas | `OtherScanners.cs` (`installations.jsonl` do launcher novo, `.GamingRoot` de cada disco, `MicrosoftGame.config`) |
| Capas | `CoverService.cs` |
| Desenho do mural | `Renderer.cs` |
| Mural vivo (um por monitor) | `LiveWall.cs` + `ui/wall.html` (WebView2) |
| Papel de parede de reserva | `Wallpaper.cs` (`IDesktopWallpaper`) |
| Clique nas capas | `DesktopClicks.cs`: observa os cliques do mouse e só reage quando o clique cai na área de trabalho vazia (sem janela por cima e sem ícone no lugar) |
| Interface | `ui/index.html` dentro de um WebView2 (`SettingsForm.cs`) |

O ícone é gerado por `tools/make-icon.ps1`.

As configurações ficam em `%APPDATA%\MuralDeJogos\config.json` e as capas baixadas em `%LOCALAPPDATA%\MuralDeJogos`.
