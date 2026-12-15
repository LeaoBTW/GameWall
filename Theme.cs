namespace GameWall;

/// <summary>Visuais prontos do mural: cores, fundo e abas. Cada tema já sugere um estilo de ícone.</summary>
public enum Theme { Padrao, Steam, Epic, Xbox, Claro }

/// <summary>Estilo do ícone (cartão do jogo): onde fica o nome, os cantos e o efeito do mouse.</summary>
public enum CardStyle { Padrao, Steam, Epic, Xbox }

/// <summary>Como o nome do jogo aparece no cartão.</summary>
public enum LabelStyle
{
    /// <summary>Faixa colorida embaixo da capa.</summary>
    Faixa,
    /// <summary>Texto solto embaixo da capa, centralizado.</summary>
    Abaixo,
    /// <summary>Nome em negrito e a loja embaixo, alinhados à esquerda.</summary>
    AbaixoComLoja,
    /// <summary>Nome por cima da parte de baixo da capa, sobre um degradê escuro.</summary>
    SobreCapa,
}

public sealed record CardSpec(CardStyle Id, string Name, string Description, LabelStyle LabelStyle, float Radius)
{
    public static readonly CardSpec[] All =
    {
        new(CardStyle.Padrao, "Padrão", "Nome numa faixa embaixo", LabelStyle.Faixa, 0.03f),
        new(CardStyle.Steam, "Steam", "Capa reta, nome embaixo, brilho azul", LabelStyle.Abaixo, 0.008f),
        new(CardStyle.Epic, "Epic", "Cantos redondos, nome e loja", LabelStyle.AbaixoComLoja, 0.06f),
        new(CardStyle.Xbox, "Xbox", "Nome sobre a capa, contorno verde", LabelStyle.SobreCapa, 0.04f),
    };

    public static CardSpec Of(CardStyle s) => All.FirstOrDefault(c => c.Id == s) ?? All[0];

    /// <summary>Altura da parte do nome, em relação à largura da capa.</summary>
    public float LabelRatio(bool names) => !names ? 0 : LabelStyle switch
    {
        LabelStyle.Faixa => 0.30f,
        LabelStyle.Abaixo => 0.24f,
        LabelStyle.AbaixoComLoja => 0.38f,
        _ => 0f,
    };
}

public sealed record ThemeSpec(
    Theme Id, string Name, string Description,
    string Background, string Label, string Text,
    CardStyle Card,         // estilo de ícone que o tema sugere
    bool Gradient,          // fundo em degradê (mais claro em cima)
    string? Tint,           // cor misturada no alto do degradê
    Color TabActive, Color TabActiveText, Color TabIdle, Color TabIdleText,
    bool Light)
{
    public static readonly ThemeSpec[] All =
    {
        new(Theme.Padrao, "Padrão", "Azul-acinzentado com faixa no nome",
            "#1B2130", "#3A404C", "#FFFFFF", CardStyle.Padrao, false, null,
            Color.FromArgb(240, 255, 255, 255), Color.FromArgb(25, 28, 36), Color.FromArgb(70, 0, 0, 0), Color.FromArgb(225, 255, 255, 255), false),
        new(Theme.Steam, "Steam", "Azul escuro em degradê",
            "#1B2838", "#1B2838", "#C7D5E0", CardStyle.Steam, true, "#2A475E",
            Color.FromArgb(102, 192, 244), Color.FromArgb(16, 24, 33), Color.FromArgb(90, 0, 0, 0), Color.FromArgb(199, 213, 224), false),
        new(Theme.Epic, "Epic", "Preto liso",
            "#121214", "#121214", "#FFFFFF", CardStyle.Epic, false, null,
            Color.FromArgb(255, 255, 255), Color.FromArgb(18, 18, 20), Color.FromArgb(40, 40, 44), Color.FromArgb(200, 255, 255, 255), false),
        new(Theme.Xbox, "Xbox", "Preto com verde no alto",
            "#101210", "#101210", "#FFFFFF", CardStyle.Xbox, true, "#14361A",
            Color.FromArgb(16, 124, 16), Color.White, Color.FromArgb(90, 0, 0, 0), Color.FromArgb(225, 255, 255, 255), false),
        new(Theme.Claro, "Claro", "Fundo claro, cartões brancos",
            "#E8ECF2", "#FFFFFF", "#1E2430", CardStyle.Padrao, false, null,
            Color.FromArgb(30, 36, 48), Color.White, Color.FromArgb(28, 0, 0, 0), Color.FromArgb(60, 66, 80), true),
    };

    public static ThemeSpec Of(Theme t) => All.FirstOrDefault(s => s.Id == t) ?? All[0];
}
