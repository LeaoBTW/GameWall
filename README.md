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

O papel de parede é uma imagem comum: não gasta processador enquanto você joga.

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
| Papel de parede por monitor | `Wallpaper.cs` (`IDesktopWallpaper`) |
| Clique nas capas | `DesktopClicks.cs`: observa os cliques do mouse e só reage quando o clique cai na área de trabalho vazia (sem janela por cima e sem ícone no lugar) |
| Interface | `ui/index.html` dentro de um WebView2 (`SettingsForm.cs`) |

O ícone é gerado por `tools/make-icon.ps1`.

As configurações ficam em `%APPDATA%\MuralDeJogos\config.json` e as capas baixadas em `%LOCALAPPDATA%\MuralDeJogos`.
