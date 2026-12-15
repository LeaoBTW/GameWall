<div align="center">

<img src="docs/icone.png" width="72" alt="">

# GameWall

**Your installed games as your Windows wallpaper.**
Steam, Epic Games, Xbox and your own folders, in a grid of covers. Double-click a cover and the game starts.

[**Download**](https://github.com/LeaoBTW/GameWall/releases/latest) · [How to use](#how-to-use) · [FAQ](#faq)

**English** · [Português](README.pt-BR.md)

<img src="docs/mural-steam.jpg" alt="GameWall with the Steam theme" width="900">

</div>

## What it does

- **Finds your games on its own.** Reads Steam (every library, on any drive), Epic Games, the Xbox app / Game Pass, HoYoPlay (Genshin Impact, Star Rail…), Riot (VALORANT, LoL), GOG and Ubisoft. It also takes folders of games from outside the stores, even with category subfolders, and suggests games that Windows has seen you play.
- **Sharp covers.** Uses the covers Steam and Epic already keep on your PC. If one is missing, it looks it up on the Steam store. You can swap any cover for your own image.
- **Launches the game.** Double-click (or single-click, if you prefer) a cover to open the game through the right store.
- **Alive.** Hover over a cover and it lifts a little, like in the Steam library. Games that are still downloading show in gray with the percentage.
- **Your way.** Ready-made themes, icon styles, background color and image, cover size and opacity, position on screen (top, middle or bottom), sort order (last played, A–Z, Z–A, install date), hidden games and custom names.
- **Folders and tabs.** In the Full layout, create folders (Favorites, With friends…) and they become tabs at the top of the wall, next to "All".
- **Multiple monitors.** Choose which monitors show the wall.
- **English and Portuguese.** Pick the language in **General › Language** (by default it follows Windows).
- **Lightweight.** Lives next to the clock and only redraws when something changes.

## Themes

| Default | Epic |
|:---:|:---:|
| <img src="docs/mural-padrao.jpg" alt="Default theme"> | <img src="docs/mural-epic.jpg" alt="Epic theme"> |
| **Xbox, with folders (Full layout)** | **Steam** |
| <img src="docs/mural-xbox.jpg" alt="Xbox theme with folder tabs"> | <img src="docs/mural-steam.jpg" alt="Steam theme"> |

The theme sets the colors and the background. The **icon style** (Default, Steam, Epic or Xbox) sets where the name goes, the corners and the hover effect, and can be changed on its own. There is also a **Light** theme.

> The screenshots show the app in Portuguese; it is also available in English.

## How to use

1. Download `GameWall.exe` from the [releases page](https://github.com/LeaoBTW/GameWall/releases/latest).
2. Run it. The first time, the settings window opens and your store games are already there.
3. Pick a theme, add game folders if you have any, and you're done. Changes go to the wallpaper right away.

To open the settings later: click the brick icon next to the clock, or the gear in the corner of the screen.
To start with Windows: **General › Start with Windows**.

> Windows may show "Windows protected your PC" because the app is not digitally signed yet. Click **More info › Run anyway**.

### Requirements

- **Windows 10 or 11** (64-bit).
- **WebView2**, which comes with Windows 11 and most up-to-date Windows 10 PCs. If it's missing, [get it here](https://developer.microsoft.com/microsoft-edge/webview2/).

No need to install .NET, Python or DirectX: the `.exe` includes everything.

## FAQ

**Does the wall disappear when I close the app?**
No. A matching image stays as your wallpaper. Only the animation and the clicks stop.

**Does it get in the way of my desktop icons?**
No. The wall sits behind the icons, and clicking an icon still clicks the icon.

**Does it use resources while I'm gaming?**
Almost none: the wall only redraws when a game is installed, removed or its download progresses, and the animation runs only on the cover under the mouse.

**A game has no cover or the wrong name.**
In **Games**, open the game's ⋯ menu: you can pick an image, rename it, hide it or choose how it launches.

**Where are the settings stored?**
In `%APPDATA%\GameWall\config.json`. Downloaded covers go to `%LOCALAPPDATA%\GameWall`.

**With Task Manager in front, the animation stops.**
Task Manager runs as administrator, and Windows doesn't let regular apps follow the mouse over it. Click another window and it goes back to normal.

## For developers

Written in C# (.NET 8, WinForms), with WebView2 for the settings window and the wall.

```powershell
dotnet build -c Release                  # build
.\tools\reiniciar.ps1                    # close, rebuild and reopen
.\tools\publicar.ps1                     # create dist\GameWall.exe (single file, no .NET needed)
.\bin\Release\net8.0-windows\GameWall.exe --preview wall.png --theme Steam --stores   # render the wall to a file
```

| Part | File |
|---|---|
| Steam (libraries, games and download progress) | `Scanners.cs`, `SteamDownload.cs` |
| Epic, Xbox and folders | `OtherScanners.cs` |
| HoYoPlay, Riot, GOG, Ubisoft and suggestions | `LauncherScanners.cs` |
| Covers | `CoverService.cs` |
| Drawing, themes and styles | `Renderer.cs`, `Theme.cs` |
| Live wall (one window per monitor) | `LiveWall.cs` + `ui/wall.html` |
| Fallback wallpaper | `Wallpaper.cs` |
| Mouse and clicks on the desktop | `DesktopClicks.cs` |
| Settings | `SettingsForm.cs` + `ui/index.html` |
| Translations | `L.cs` (app) and the dictionary in `ui/index.html` (settings window) |

The icon is generated by `tools/make-icon.ps1`. The code comments are in Portuguese.

---

<sub>Game covers and names belong to their owners. GameWall is not affiliated with Valve, Epic Games or Microsoft.</sub>
