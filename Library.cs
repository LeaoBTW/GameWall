using System.Text.RegularExpressions;

namespace GameWall;

public static class Library
{
    static List<Game> Safe(Func<List<Game>> scan)
    {
        try { return scan(); } catch { return new(); }
    }

    static string Key(string name) => Regex.Replace(name.ToLowerInvariant(), @"[^a-z0-9]", "");

    public static async Task<List<Game>> LoadAsync(AppConfig cfg, IProgress<string>? progress = null, bool retryMissing = false)
    {
        progress?.Report(L.T("Lendo bibliotecas..."));
        var all = new List<Game>();
        if (cfg.UseSteam) all.AddRange(Safe(SteamScanner.Scan));
        if (cfg.UseEpic) all.AddRange(Safe(EpicScanner.Scan));
        if (cfg.UseXbox) all.AddRange(Safe(XboxScanner.Scan));
        if (cfg.UseLaunchers) all.AddRange(Safe(LauncherScanners.Scan));
        all.AddRange(Safe(() => FolderScanner.Scan(cfg)));

        // Remove repetidos (mesmo id ou mesmo nome); Steam e Epic têm prioridade sobre pastas.
        var seenIds = new HashSet<string>();
        var seenNames = new HashSet<string>();
        var games = new List<Game>();
        foreach (var g in all)
        {
            if (!seenIds.Add(g.Id)) continue;
            var k = Key(g.Name);
            if (k.Length > 0 && !seenNames.Add(k)) continue;
            games.Add(g);
        }

        ApplyNames(games, cfg);
        await CoverService.ResolveAllAsync(games, cfg, progress, retryMissing);
        progress?.Report(L.GamesFound(games.Count));
        return games;
    }

    public static void ApplyNames(IEnumerable<Game> games, AppConfig cfg)
    {
        foreach (var g in games)
            g.DisplayName = cfg.CustomNames.TryGetValue(g.Id, out var n) && !string.IsNullOrWhiteSpace(n) ? n : g.Name;
    }

    public static List<Game> Visible(AppConfig cfg, IEnumerable<Game> games)
    {
        var v = games.Where(g => !cfg.Hidden.Contains(g.Id));
        return (cfg.Sort switch
        {
            SortMode.Nome => v.OrderBy(g => g.DisplayName, StringComparer.CurrentCultureIgnoreCase),
            SortMode.NomeZA => v.OrderByDescending(g => g.DisplayName, StringComparer.CurrentCultureIgnoreCase),
            SortMode.Instalacao => v.OrderByDescending(g => g.InstalledAt ?? DateTime.MinValue).ThenBy(g => g.DisplayName),
            SortMode.InstalacaoAntigos => v.OrderBy(g => g.InstalledAt ?? DateTime.MaxValue).ThenBy(g => g.DisplayName),
            _ => v.OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue)
                  .ThenByDescending(g => g.InstalledAt ?? DateTime.MinValue),
        }).ToList();
    }
}
