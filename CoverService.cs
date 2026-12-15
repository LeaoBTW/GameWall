using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameWall;

/// <summary>Acha a capa de cada jogo: própria, local (cache da Steam / pasta do jogo) ou baixada da loja da Steam.</summary>
public static class CoverService
{
    static readonly HttpClient Http = CreateClient();
    static readonly TimeSpan RetryMissingAfter = TimeSpan.FromDays(7);

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("MuralDeJogos/1.0");
        return c;
    }

    static string SafeName(string id) => Regex.Replace(id, @"[^\w\-]", "_");
    static string CachePath(Game g) => Path.Combine(AppPaths.Covers, SafeName(g.Id) + ".jpg");
    static string MissingPath(Game g) => Path.Combine(AppPaths.Covers, SafeName(g.Id) + ".sem-capa");

    public static void ResolveLocal(Game g, AppConfig cfg)
    {
        if (cfg.CustomCovers.TryGetValue(g.Id, out var custom) && File.Exists(custom))
        { g.CoverPath = custom; g.CoverKind = CoverKind.Propria; return; }
        if (g.LocalCover != null && File.Exists(g.LocalCover))
        { g.CoverPath = g.LocalCover; g.CoverKind = CoverKind.Local; return; }
        var cached = CachePath(g);
        if (File.Exists(cached))
        { g.CoverPath = cached; g.CoverKind = CoverKind.Baixada; return; }
        if (g.FallbackCover != null && (!cfg.OnlineCovers || File.Exists(MissingPath(g))))
        { g.CoverPath = g.FallbackCover; g.CoverKind = CoverKind.Local; return; }
        g.CoverPath = null; g.CoverKind = CoverKind.Nenhuma;
    }

    public static async Task ResolveAllAsync(List<Game> games, AppConfig cfg, IProgress<string>? progress, bool retryMissing)
    {
        Directory.CreateDirectory(AppPaths.Covers);
        var need = new List<Game>();
        foreach (var g in games)
        {
            ResolveLocal(g, cfg);
            if (!cfg.OnlineCovers || (g.CoverPath != null && g.CoverPath != g.FallbackCover)) continue;
            var miss = MissingPath(g);
            if (!retryMissing && File.Exists(miss) && DateTime.Now - File.GetLastWriteTime(miss) < RetryMissingAfter) continue;
            need.Add(g);
        }
        if (need.Count == 0) return;

        int done = 0;
        await Parallel.ForEachAsync(need, new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (g, ct) =>
        {
            try
            {
                if (await DownloadAsync(g))
                { g.CoverPath = CachePath(g); g.CoverKind = CoverKind.Baixada; }
                else
                {
                    File.WriteAllText(MissingPath(g), DateTime.Now.ToString("o"));
                    if (g.FallbackCover != null) { g.CoverPath = g.FallbackCover; g.CoverKind = CoverKind.Local; }
                }
            }
            catch { /* sem rede: tenta de novo na próxima */ }
            progress?.Report($"Baixando capas... {Interlocked.Increment(ref done)}/{need.Count}");
        });
    }

    static async Task<bool> DownloadAsync(Game g)
    {
        if (g.RemoteCoverUrl != null && await TryDownloadAsync(g, g.RemoteCoverUrl)) return true;

        var appId = g.SteamAppId ?? await SearchSteamAppIdAsync(g.Name);
        if (appId == null) return false;

        string[] urls =
        {
            $"https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/{appId}/library_600x900_2x.jpg",
            $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/library_600x900_2x.jpg",
            $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/library_600x900.jpg",
        };
        foreach (var url in urls)
            if (await TryDownloadAsync(g, url)) return true;
        return false;
    }

    static async Task<bool> TryDownloadAsync(Game g, string url)
    {
        try
        {
            using var resp = await Http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return false;
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            if (bytes.Length < 2000) return false;
            using (var ms = new MemoryStream(bytes))
            using (Image.FromStream(ms)) { } // garante que é imagem válida
            await File.WriteAllBytesAsync(CachePath(g), bytes);
            return true;
        }
        catch { return false; }
    }

    static string Normalize(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9]", "");

    static async Task<string?> SearchSteamAppIdAsync(string name)
    {
        var term = Regex.Replace(name, @"[™®©]|\(.*?\)|\[.*?\]", "").Trim();
        if (term.Length < 2) return null;
        var url = $"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(term)}&l=english&cc=US";
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
        if (!doc.RootElement.TryGetProperty("items", out var items)) return null;

        var want = Normalize(term);
        string? loose = null;
        foreach (var it in items.EnumerateArray())
        {
            var id = it.GetProperty("id").ToString();
            var n = Normalize(it.GetProperty("name").GetString() ?? "");
            if (n == want) return id;
            if (loose == null && n.Length > 0 && (n.StartsWith(want) || want.StartsWith(n))) loose = id;
        }
        return loose; // sem nada parecido: melhor sem capa do que capa errada
    }
}
