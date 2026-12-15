namespace GameWall;

public enum CoverKind { Nenhuma, Propria, Local, Baixada, Icone }

public class Game
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Source { get; init; }
    public string DisplayName { get; set; } = "";

    public string? SteamAppId { get; init; }
    public string? EpicLaunchUri { get; init; }
    public string? InstallDir { get; init; }
    public string? ExePath { get; init; }

    public string? XboxAppId { get; init; }   // PackageFamilyName!AppId

    /// <summary>Programa ou endereço que abre o jogo quando não dá pelo .exe (ex.: Riot Client, uplay://).</summary>
    public string? LaunchTarget { get; init; }
    public string? LaunchArgs { get; init; }

    public string? LocalCover { get; init; }
    /// <summary>Endereço de uma capa conhecida (ex.: catálogo da Epic), baixada antes de procurar na Steam.</summary>
    public string? RemoteCoverUrl { get; init; }
    /// <summary>Imagem local usada só se nada melhor for encontrado (ex.: logo quadrado do Xbox).</summary>
    public string? FallbackCover { get; init; }
    public string? CoverPath { get; set; }
    public CoverKind CoverKind { get; set; }

    /// <summary>Pasta escolhida pelo usuário de onde o jogo veio (só para jogos de pasta).</summary>
    public string? Group { get; init; }

    /// <summary>Ainda baixando ou instalando.</summary>
    public bool Installing { get; init; }
    /// <summary>Progresso do download, de 0 a 1, quando a loja informa.</summary>
    public double? Progress { get; set; }

    public DateTime? LastPlayed { get; init; }
    public DateTime? InstalledAt { get; init; }

    public override string ToString() => DisplayName;
}
