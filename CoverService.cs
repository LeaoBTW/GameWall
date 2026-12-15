using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameWall;

/// <summary>
/// Acha a capa de cada jogo, nesta ordem: própria, local (cache da Steam / pasta do jogo), baixada
/// (catálogo da Epic ou loja da Steam), logo do Xbox, e por fim uma capa feita com o ícone do .exe.
/// </summary>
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
    static string IconCoverPath(Game g) => Path.Combine(AppPaths.Covers, SafeName(g.Id) + ".icone.png");
    static string MissingPath(Game g) => Path.Combine(AppPaths.Covers, SafeName(g.Id) + ".sem-capa");

    public static void ResolveLocal(Game g, AppConfig cfg)
    {
        void Use(string p, CoverKind k) { g.CoverPath = p; g.CoverKind = k; }

        if (cfg.CustomCovers.TryGetValue(g.Id, out var custom) && File.Exists(custom)) { Use(custom, CoverKind.Propria); return; }
        if (g.LocalCover != null && File.Exists(g.LocalCover)) { Use(g.LocalCover, CoverKind.Local); return; }
        if (File.Exists(CachePath(g))) { Use(CachePath(g), CoverKind.Baixada); return; }

        // Sem capa da internet (ainda): só usa os substitutos depois que a busca falhou ou se ela está desligada.
        var gaveUp = !cfg.OnlineCovers || File.Exists(MissingPath(g));
        if (gaveUp && g.FallbackCover != null) { Use(g.FallbackCover, CoverKind.Local); return; }
        if (gaveUp && File.Exists(IconCoverPath(g))) { Use(IconCoverPath(g), CoverKind.Icone); return; }
        g.CoverPath = null; g.CoverKind = CoverKind.Nenhuma;
    }

    public static async Task ResolveAllAsync(List<Game> games, AppConfig cfg, IProgress<string>? progress, bool retryMissing)
    {
        Directory.CreateDirectory(AppPaths.Covers);
        var need = new List<Game>();
        foreach (var g in games)
        {
            if (retryMissing && g.CoverKind is CoverKind.Nenhuma or CoverKind.Icone) TryDelete(MissingPath(g));
            ResolveLocal(g, cfg);
            if (!cfg.OnlineCovers || g.CoverPath != null) continue;
            var miss = MissingPath(g);
            if (File.Exists(miss) && DateTime.Now - File.GetLastWriteTime(miss) < RetryMissingAfter) continue;
            need.Add(g);
        }

        int done = 0;
        await Parallel.ForEachAsync(need, new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (g, ct) =>
        {
            try
            {
                if (await DownloadAsync(g)) { g.CoverPath = CachePath(g); g.CoverKind = CoverKind.Baixada; }
                else
                {
                    File.WriteAllText(MissingPath(g), DateTime.Now.ToString("o"));
                    ResolveLocal(g, cfg);
                }
            }
            catch { /* sem rede: tenta de novo na próxima */ }
            progress?.Report($"Baixando capas... {Interlocked.Increment(ref done)}/{need.Count}");
        });

        // Quem ficou sem nada ganha uma capa feita com o ícone do executável.
        foreach (var g in games.Where(g => g.CoverPath == null && (!cfg.OnlineCovers || File.Exists(MissingPath(g)))))
        {
            try
            {
                var exe = g.ExePath != null && File.Exists(g.ExePath) ? g.ExePath : Launcher.FindExe(g.InstallDir);
                if (exe != null && MakeIconCover(exe, IconCoverPath(g))) { g.CoverPath = IconCoverPath(g); g.CoverKind = CoverKind.Icone; }
            }
            catch { }
        }
    }

    static void TryDelete(string p) { try { File.Delete(p); } catch { } }

    static async Task<bool> DownloadAsync(Game g)
    {
        if (g.RemoteCoverUrl != null && await TryDownloadAsync(g, g.RemoteCoverUrl)) return true;

        var appId = g.SteamAppId ?? await FindSteamAppIdAsync(g);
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

    // ---------- busca na loja da Steam ----------

    static string Normalize(string s) => Regex.Replace(RemoveAccents(s.ToLowerInvariant()), @"[^a-z0-9]", "");
    static string[] Words(string s) => Regex.Split(RemoveAccents(s.ToLowerInvariant()), @"[^a-z0-9]+").Where(w => w.Length > 0).ToArray();

    static string RemoveAccents(string s) =>
        new(s.Normalize(System.Text.NormalizationForm.FormD).Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());

    /// <summary>Nomes para tentar na busca: o nome do jogo, versões limpas e o nome de produto gravado no .exe.</summary>
    static IEnumerable<string> SearchTerms(Game g)
    {
        var terms = new List<string>();
        void Add(string? t)
        {
            if (string.IsNullOrWhiteSpace(t)) return;
            t = Regex.Replace(t, @"[™®©]|\(.*?\)|\[.*?\]", "").Trim();
            if (t.Length >= 2 && !terms.Any(x => Normalize(x) == Normalize(t))) terms.Add(t);
        }
        Add(g.Name);
        Add(FolderScanner.CleanName(g.Name));
        Add(Regex.Replace(g.Name, @"\s*[:\-–—]\s.*$", ""));                     // sem subtítulo
        Add(Regex.Replace(g.Name, @"\s+(season|episode|chapter|ep)\s*\d+.*$", "", RegexOptions.IgnoreCase));
        Add(Regex.Replace(g.Name, @"(?<=[a-zA-Z])(?=\d)", " "));                  // Train45 → Train 45
        try
        {
            var exe = g.ExePath ?? (g.SteamAppId == null && g.XboxAppId == null ? Launcher.FindExe(g.InstallDir) : null);
            if (exe != null)
            {
                var vi = FileVersionInfo.GetVersionInfo(exe);
                Add(vi.ProductName);
                Add(FolderScanner.CleanName(Path.GetFileNameWithoutExtension(exe)));
            }
        }
        catch { }
        return terms;
    }

    /// <summary>Quão parecidos são dois nomes (0 a 1), pelas palavras em comum.</summary>
    static double Similarity(string a, string b)
    {
        if (Normalize(a) == Normalize(b)) return 1;
        var wa = Words(a).ToHashSet();
        var wb = Words(b).ToHashSet();
        if (wa.Count == 0 || wb.Count == 0) return 0;
        var common = wa.Intersect(wb).Count();
        return common / (double)Math.Max(wa.Count, wb.Count);
    }

    static async Task<string?> FindSteamAppIdAsync(Game g)
    {
        string? best = null;
        double bestScore = 0;
        foreach (var term in SearchTerms(g))
        {
            JsonElement items;
            try
            {
                var url = $"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(term)}&l=english&cc=US";
                using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
                if (!doc.RootElement.TryGetProperty("items", out var it)) continue;
                items = it.Clone();
            }
            catch { continue; }

            foreach (var it in items.EnumerateArray())
            {
                var name = it.GetProperty("name").GetString() ?? "";
                var score = Math.Max(Similarity(term, name), Similarity(g.Name, name));
                var nt = Normalize(term); var nn = Normalize(name);
                // "Slay the Spire" x "Slay the Spire 2": um contém o outro e são quase do mesmo tamanho
                if (score < 0.8 && nt.Length >= 5 && (nn.StartsWith(nt) || nt.StartsWith(nn)) && Math.Min(nt.Length, nn.Length) >= 0.75 * Math.Max(nt.Length, nn.Length))
                    score = 0.8;
                if (score > bestScore) { bestScore = score; best = it.GetProperty("id").ToString(); }
            }
            if (bestScore >= 1) break;
        }
        return bestScore >= 0.75 ? best : null; // na dúvida, melhor sem capa do que capa errada
    }

    // ---------- capa a partir do ícone ----------

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, int[]? ids, uint count, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    static Bitmap? ExtractBigIcon(string exe)
    {
        foreach (var size in new[] { 256, 128, 64, 48 })
        {
            var h = new IntPtr[1];
            if (PrivateExtractIcons(exe, 0, size, size, h, null, 1, 0) == 0 || h[0] == IntPtr.Zero) continue;
            try
            {
                using var icon = Icon.FromHandle(h[0]);
                var bmp = icon.ToBitmap();
                if (bmp.Width >= 32) return bmp;
                bmp.Dispose();
            }
            finally { DestroyIcon(h[0]); }
        }
        return null;
    }

    /// <summary>Capa 600x900: fundo em degradê com a cor do ícone e o ícone grande no meio.</summary>
    static bool MakeIconCover(string exe, string outPath)
    {
        using var icon = ExtractBigIcon(exe);
        if (icon == null) return false;

        // cor média dos pixels visíveis do ícone
        long r = 0, gr = 0, b = 0, n = 0;
        for (var y = 0; y < icon.Height; y += 2)
            for (var x = 0; x < icon.Width; x += 2)
            {
                var c = icon.GetPixel(x, y);
                if (c.A < 128) continue;
                r += c.R; gr += c.G; b += c.B; n++;
            }
        if (n == 0) return false;
        var avg = Color.FromArgb((int)(r / n), (int)(gr / n), (int)(b / n));
        Color Shade(double f) => Color.FromArgb((int)(avg.R * f), (int)(avg.G * f), (int)(avg.B * f));

        using var bmp = new Bitmap(600, 900);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            using (var lg = new LinearGradientBrush(new Rectangle(0, 0, 600, 900), Shade(0.55), Shade(0.15), LinearGradientMode.Vertical))
                g.FillRectangle(lg, 0, 0, 600, 900);
            using (var glow = new GraphicsPath())
            {
                glow.AddEllipse(-100, 120, 800, 660);
                using var pg = new PathGradientBrush(glow) { CenterColor = Color.FromArgb(90, Shade(1.0)), SurroundColors = new[] { Color.FromArgb(0, avg) } };
                g.FillPath(pg, glow);
            }
            var s = icon.Width >= 128 ? 340 : 240; // ícone pequeno não é esticado demais
            using (var shadow = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
                g.FillEllipse(shadow, 300 - s / 2, 450 + s / 2 - 10, s, 30);
            g.DrawImage(icon, new Rectangle(300 - s / 2, 450 - s / 2 - 20, s, s));
        }
        bmp.Save(outPath, ImageFormat.Png);
        return true;
    }
}
