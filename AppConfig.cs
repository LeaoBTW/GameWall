using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameWall;

public enum SortMode { UltimoJogado, Nome, NomeZA, Instalacao, InstalacaoAntigos }

public enum GearCorner { Nenhum, SuperiorEsquerdo, SuperiorDireito, InferiorEsquerdo, InferiorDireito }

public static class AppPaths
{
    public static string ConfigDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MuralDeJogos");
    public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MuralDeJogos");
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
    public int MaxCoverWidth { get; set; } = 150;
    public int MinCoverWidth { get; set; } = 80;
    public int Spacing { get; set; } = 26;
    public int MarginLeft { get; set; } = 40;
    public int MarginTop { get; set; } = 40;
    public int MarginRight { get; set; } = 40;
    public int MarginBottom { get; set; } = 30;
    public SortMode Sort { get; set; } = SortMode.UltimoJogado;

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
