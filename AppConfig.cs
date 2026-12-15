using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameWall;

public enum SortMode { UltimoJogado, Nome, NomeZA, Instalacao, InstalacaoAntigos }

public enum GearCorner { Nenhum, SuperiorEsquerdo, SuperiorDireito, InferiorEsquerdo, InferiorDireito }

/// <summary>Onde a grade de capas fica na vertical.</summary>
public enum VerticalAlign { Topo, Meio, Embaixo }

/// <summary>Minimalista: só a grade. Completo: abas no topo com "Todos" e as pastas criadas.</summary>
public enum WallStyle { Minimalista, Completo }

/// <summary>Pasta criada pelo usuário para agrupar jogos (aparece como aba no modo completo).</summary>
public class GameCollection
{
    public string Name { get; set; } = "";
    public List<string> Games { get; set; } = new();
}

public static class AppPaths
{
    public static string ConfigDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameWall");
    public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameWall");
    public static string ConfigFile => Path.Combine(ConfigDir, "config.json");
    public static string Covers => Path.Combine(DataDir, "capas");
    public static string Wallpapers => Path.Combine(DataDir, "papeis");
}

public class AppConfig
{
    // Bibliotecas
    public bool UseSteam { get; set; } = true;
    public bool UseEpic { get; set; } = true;
    public bool UseXbox { get; set; } = true;
    /// <summary>HoYoPlay, Riot, GOG e Ubisoft.</summary>
    public bool UseLaunchers { get; set; } = true;
    /// <summary>Sugestões (da lista de jogos do Windows) que o usuário dispensou.</summary>
    public HashSet<string> IgnoredSuggestions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Pastas em que cada subpasta é um jogo.</summary>
    public List<string> GameFolders { get; set; } = new();
    /// <summary>Jogos avulsos: um .exe ou a pasta de um jogo.</summary>
    public List<string> SingleGames { get; set; } = new();
    public bool OnlineCovers { get; set; } = true;

    // Aparência
    public string BackgroundColor { get; set; } = "#1B2130";
    public string? BackgroundImage { get; set; }
    public int BackgroundDim { get; set; } = 45;
    public string LabelColor { get; set; } = "#3A404C";
    public string TextColor { get; set; } = "#FFFFFF";
    public bool ShowNames { get; set; } = true;
    /// <summary>Opacidade das capas, de 10 a 100%. Com o mouse em cima, a capa fica inteira.</summary>
    public int IconOpacity { get; set; } = 100;
    public VerticalAlign VerticalAlign { get; set; } = VerticalAlign.Topo;
    public int MaxCoverWidth { get; set; } = 150;
    public int MinCoverWidth { get; set; } = 80;
    public int Spacing { get; set; } = 26;
    public int MarginLeft { get; set; } = 40;
    public int MarginTop { get; set; } = 40;
    public int MarginRight { get; set; } = 40;
    public int MarginBottom { get; set; } = 30;
    public SortMode Sort { get; set; } = SortMode.UltimoJogado;
    public WallStyle Style { get; set; } = WallStyle.Minimalista;
    /// <summary>Idioma: "pt", "en" ou vazio (segue o Windows).</summary>
    public string Language { get; set; } = "";
    public Theme Theme { get; set; } = Theme.Padrao;
    public CardStyle CardStyle { get; set; } = CardStyle.Padrao;
    /// <summary>Posição da aba "Todos" entre as pastas (0 = primeira). A primeira aba é a que o mural mostra ao abrir.</summary>
    public int AllTabIndex { get; set; } = 0;
    /// <summary>Monitores sem mural (nome do dispositivo, ex.: \\.\DISPLAY2).</summary>
    public List<string> DisabledMonitors { get; set; } = new();
    /// <summary>Papel de parede que cada monitor tinha antes do mural (para devolver quando ele é desligado).</summary>
    public Dictionary<string, string> OriginalWallpapers { get; set; } = new();

    public bool MonitorEnabled(Screen s) => !DisabledMonitors.Contains(s.DeviceName, StringComparer.OrdinalIgnoreCase);

    /// <summary>Aplica um tema pronto: estilo do cartão e as cores dele.</summary>
    public void ApplyTheme(Theme t)
    {
        var s = ThemeSpec.Of(t);
        Theme = t;
        CardStyle = s.Card;
        BackgroundColor = s.Background;
        LabelColor = s.Label;
        TextColor = s.Text;
    }
    public List<GameCollection> Collections { get; set; } = new();
    /// <summary>Aba aberta no mural (nome da pasta; vazio = Todos).</summary>
    public string ActiveTab { get; set; } = "";

    // Comportamento
    public bool DoubleClickToLaunch { get; set; } = true;
    public GearCorner Gear { get; set; } = GearCorner.InferiorDireito;

    // Por jogo
    public HashSet<string> Hidden { get; set; } = new();
    public Dictionary<string, string> CustomCovers { get; set; } = new();
    public Dictionary<string, string> CustomNames { get; set; } = new();
    public Dictionary<string, string> CustomExes { get; set; } = new();

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static bool Exists => File.Exists(AppPaths.ConfigFile);

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(AppPaths.ConfigFile))
                return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(AppPaths.ConfigFile), Json) ?? new();
        }
        catch { /* config corrompida: volta ao padrão */ }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.ConfigDir);
        File.WriteAllText(AppPaths.ConfigFile, JsonSerializer.Serialize(this, Json));
    }
}
