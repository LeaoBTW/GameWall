<div align="center">

<img src="docs/icone.png" width="72" alt="">

# GameWall

**Seus jogos instalados como papel de parede do Windows.**
Steam, Epic Games, Xbox e as suas pastas, numa grade de capas. Dois cliques numa capa e o jogo abre.

[**Baixar**](https://github.com/LeaoBTW/GameWall/releases/latest) · [Como usar](#como-usar) · [Perguntas](#perguntas)

[English](README.md) · **Português**

<img src="docs/mural-steam.jpg" alt="GameWall com o tema Steam" width="900">

</div>

## O que ele faz

- **Acha os jogos sozinho.** Lê a Steam (todas as bibliotecas, em qualquer disco), a Epic Games, o app Xbox / Game Pass, o HoYoPlay (Genshin Impact, Star Rail…), a Riot (VALORANT, LoL), a GOG e a Ubisoft. Também aceita pastas de jogos de fora das lojas, mesmo com subpastas de categorias, e sugere jogos que o Windows já viu você abrir.
- **Capas nítidas.** Usa as capas que a Steam e a Epic já guardam no PC. Quando falta alguma, procura na loja da Steam. Dá para trocar qualquer capa por uma imagem sua.
- **Abre o jogo.** Dois cliques (ou um, se preferir) na capa abrem o jogo pela loja certa.
- **Vivo.** Passe o mouse numa capa e ela sobe um pouco, como na biblioteca da Steam. Jogos baixando aparecem em cinza com a porcentagem.
- **Do seu jeito.** Temas prontos, estilo do ícone, cor e imagem de fundo, tamanho e opacidade das capas, posição na tela (em cima, no meio ou embaixo), ordem (último jogado, A–Z, Z–A, instalação), jogos escondidos e nomes trocados.
- **Pastas e abas.** No estilo Completo, crie pastas (Favoritos, Com amigos…) e elas viram abas no topo do mural, ao lado de "Todos".
- **Vários monitores.** Escolha em quais monitores o mural aparece.
- **Português e inglês.** Escolha o idioma em **Geral › Idioma** (de início, segue o idioma do Windows).
- **Leve.** Fica perto do relógio e só redesenha quando algo muda.

## Temas

| Padrão | Epic |
|:---:|:---:|
| <img src="docs/mural-padrao.jpg" alt="Tema Padrão"> | <img src="docs/mural-epic.jpg" alt="Tema Epic"> |
| **Xbox, com pastas (estilo Completo)** | **Steam** |
| <img src="docs/mural-xbox.jpg" alt="Tema Xbox com abas de pastas"> | <img src="docs/mural-steam.jpg" alt="Tema Steam"> |

O tema define as cores e o fundo. O **estilo do ícone** (Padrão, Steam, Epic ou Xbox) define onde fica o nome, os cantos e o efeito ao passar o mouse, e pode ser trocado à parte. Também há o tema **Claro**.

## Como usar

1. Baixe o `GameWall.exe` na [página de versões](https://github.com/LeaoBTW/GameWall/releases/latest).
2. Abra. Na primeira vez aparecem as configurações; os jogos das lojas já entram sozinhos.
3. Escolha o tema, adicione pastas de jogos se tiver e pronto. As mudanças entram no papel de parede na hora.

Para abrir as configurações depois: clique no ícone de tijolos perto do relógio, ou na engrenagem no canto da tela.
Para iniciar com o Windows: **Geral › Iniciar com o Windows**.

> O Windows pode avisar "O Windows protegeu o computador", porque o programa ainda não tem assinatura digital. Clique em **Mais informações › Executar assim mesmo**.

### O que precisa

- **Windows 10 ou 11** (64 bits).
- **WebView2**, que já vem no Windows 11 e na maioria dos Windows 10 atualizados. Se faltar, [baixe aqui](https://developer.microsoft.com/microsoft-edge/webview2/).

Não precisa instalar .NET, Python nem DirectX: o `.exe` já leva tudo.

## Perguntas

**O mural some quando fecho o programa?**
Não. Uma imagem igual fica como papel de parede. Só a animação e os cliques param.

**Atrapalha os ícones da área de trabalho?**
Não. O mural fica atrás dos ícones, e um clique em cima de um ícone continua sendo do ícone.

**Gasta processamento enquanto eu jogo?**
Quase nada: o mural só é redesenhado quando um jogo é instalado, removido ou muda o download, e a animação roda só na capa sob o mouse.

**Algum jogo ficou sem capa ou com o nome errado.**
Em **Jogos**, abra o menu ⋯ do jogo: dá para escolher uma imagem, renomear, esconder ou escolher como ele abre.

**Onde ficam as configurações?**
Em `%APPDATA%\GameWall\config.json`. As capas baixadas ficam em `%LOCALAPPDATA%\GameWall`.

**Com o Gerenciador de Tarefas aberto na frente, a animação para.**
O Gerenciador roda como administrador, e o Windows não deixa programas comuns acompanharem o mouse sobre ele. Ao clicar em outra janela, volta ao normal.

## Para desenvolvedores

Feito em C# (.NET 8, WinForms) com WebView2 para a interface e o mural.

```powershell
dotnet build -c Release                  # compila
.\tools\reiniciar.ps1                    # fecha, recompila e abre de novo
.\tools\publicar.ps1                     # gera dist\GameWall.exe (um arquivo, sem precisar de .NET)
.\bin\Release\net8.0-windows\GameWall.exe --preview mural.png --theme Steam --stores   # desenha o mural num arquivo
```

| Parte | Arquivo |
|---|---|
| Steam (bibliotecas, jogos e progresso do download) | `Scanners.cs`, `SteamDownload.cs` |
| Epic, Xbox e pastas | `OtherScanners.cs` |
| HoYoPlay, Riot, GOG, Ubisoft e sugestões | `LauncherScanners.cs` |
| Capas | `CoverService.cs` |
| Desenho, temas e estilos | `Renderer.cs`, `Theme.cs` |
| Mural vivo (uma janela por monitor) | `LiveWall.cs` + `ui/wall.html` |
| Papel de parede de reserva | `Wallpaper.cs` |
| Mouse e cliques na área de trabalho | `DesktopClicks.cs` |
| Configurações | `SettingsForm.cs` + `ui/index.html` |
| Traduções | `L.cs` (programa) e o dicionário em `ui/index.html` (janela de configurações) |

O ícone é gerado por `tools/make-icon.ps1`.

---

<sub>Capas e nomes de jogos pertencem aos seus donos. O GameWall não é ligado à Valve, Epic Games nem Microsoft.</sub>
