using System.Globalization;

namespace GameWall;

/// <summary>
/// Idioma do programa: português ou inglês. O texto em português é a chave; em inglês, troca pelo do dicionário.
/// A janela de configurações tem o seu próprio dicionário (ui/index.html).
/// </summary>
static class L
{
    /// <summary>"pt" ou "en". Vazio na configuração = segue o idioma do Windows.</summary>
    public static string Lang { get; private set; } = Resolve("");

    public static bool English => Lang == "en";

    public static string Resolve(string? configured) =>
        configured is "pt" or "en" ? configured
        : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt" ? "pt" : "en";

    public static void Set(string? configured) => Lang = Resolve(configured);

    static readonly Dictionary<string, string> En = new()
    {
        ["Configurações"] = "Settings",
        ["Atualizar jogos"] = "Refresh games",
        ["Sair"] = "Exit",
        ["Todos"] = "All",
        ["Baixando…"] = "Downloading…",
        ["No PC"] = "On PC",
        ["Nenhum jogo nesta pasta."] = "No games in this folder.",
        ["Lendo bibliotecas..."] = "Reading libraries...",
        ["Papel de parede atualizado."] = "Wallpaper updated.",
        ["Erro ao aplicar: "] = "Could not apply: ",
        ["Não consegui abrir a interface (WebView2).\n"] = "Could not open the interface (WebView2).\n",
        ["Pasta com jogos (pode ter subpastas de categorias)"] = "Folder with games (may have category subfolders)",
        ["Executável do jogo"] = "Game executable",
        ["Programas (*.exe)|*.exe"] = "Programs (*.exe)|*.exe",
        ["Imagem de fundo"] = "Background image",
        ["Imagens|*.jpg;*.jpeg;*.png;*.bmp"] = "Images|*.jpg;*.jpeg;*.png;*.bmp",
        ["Programas e atalhos|*.exe;*.lnk;*.url;*.bat|Todos|*.*"] = "Programs and shortcuts|*.exe;*.lnk;*.url;*.bat|All|*.*",
    };

    /// <summary>Texto no idioma escolhido.</summary>
    public static string T(string pt) => English && En.TryGetValue(pt, out var en) ? en : pt;

    // frases com valores no meio
    public static string GamesFound(int n) => English ? $"{n} games found." : $"{n} jogos encontrados.";
    public static string DownloadingCovers(int done, int total) => English ? $"Downloading covers... {done}/{total}" : $"Baixando capas... {done}/{total}";
    public static string Downloading(double p) => English ? $"Downloading {p * 100:0}%" : $"Baixando {p * 100:0}%";
    public static string CoverFor(string game) => English ? $"Cover for {game} (portrait, 2:3)" : $"Capa para {game} (em pé, 2:3)";
    public static string HowToOpen(string game) => English ? $"How to open {game}" : $"Como abrir {game}";
    public static string ExeNotFound(string game) => English
        ? $"Could not find the executable for \"{game}\".\nChoose it in the settings (Choose how to open)."
        : $"Não achei o executável de \"{game}\".\nDefina qual é nas configurações (Escolher como abrir).";
    public static string CouldNotOpen(string game, string error) => English
        ? $"Could not open \"{game}\":\n{error}"
        : $"Não consegui abrir \"{game}\":\n{error}";
}
