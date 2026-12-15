using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameWall;

public static class SteamScanner
{
    static readonly Regex Pair = new(@"""([^""]+)""\s+""((?:[^""\\]|\\.)*)""", RegexOptions.Compiled);
    static readonly Regex ToolName = new(@"^(Proton|Steam Linux Runtime|Steamworks Common|SteamVR)|Redistributable", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly HashSet<string> ToolIds = new() { "228980", "250820" };

    public static string? FindSteamPath()
    {
        var p = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
             ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
        if (p != null) p = Path.GetFullPath(p.Replace('/', '\\'));
        if (p != null && Directory.Exists(p)) return p;
        var def = @"C:\Program Files (x86)\Steam";
        return Directory.Exists(def) ? def : null;
    }

    static string Unescape(string s) => s.Replace(@"\\", @"\");

    /// <summary>Lê os pares "chave" "valor"; vale a primeira ocorrência (campos do topo).</summary>
    static Dictionary<string, string> ParseTop(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Pair.Matches(text))
            d.TryAdd(m.Groups[1].Value, Unescape(m.Groups[2].Value));
        return d;
    }

    /// <summary>Pastas steamapps de todas as bibliotecas (para vigiar mudanças).</summary>
    public static List<string> LibraryAppsDirs()
    {
        var steam = FindSteamPath();
        if (steam == null) return new();
        return Libraries(steam).Select(l => Path.Combine(l, "steamapps")).Where(Directory.Exists).ToList();
    }

    static List<string> Libraries(string steam)
    {
        var libs = new List<string> { steam };
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
            foreach (Match m in Pair.Matches(File.ReadAllText(vdf)))
                if (m.Groups[1].Value.Equals("path", StringComparison.OrdinalIgnoreCase))
                    libs.Add(Unescape(m.Groups[2].Value));
        return libs.Select(l => Path.GetFullPath(l).TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<Game> Scan()
    {
        var result = new List<Game>();
        var steam = FindSteamPath();
        if (steam == null) return result;

        foreach (var lib in Libraries(steam))
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                try
                {
                    var d = ParseTop(File.ReadAllText(acf));
                    if (!d.TryGetValue("appid", out var id) || !d.TryGetValue("name", out var name)) continue;
                    if (ToolIds.Contains(id) || ToolName.IsMatch(name)) continue;

                    DateTime? last = null;
                    if (d.TryGetValue("LastPlayed", out var lp) && long.TryParse(lp, out var secs) && secs > 0)
                        last = DateTimeOffset.FromUnixTimeSeconds(secs).LocalDateTime;

                    d.TryGetValue("installdir", out var installDir);

                    // StateFlags: 4 = instalado; 1024 = atualização/download rodando agora.
                    var flags = d.TryGetValue("StateFlags", out var sf) && int.TryParse(sf, out var f) ? f : 4;
                    var installing = (flags & 4) == 0 || (flags & 1024) != 0;
                    double? progress = null;
                    if (installing)
                    {
                        // O appmanifest só é atualizado quando o download pausa; o arquivo de estado mostra o progresso de verdade.
                        progress = SteamDownload.Progress(steam, apps, id);
                        if (progress == null && d.TryGetValue("BytesToDownload", out var tb) && long.TryParse(tb, out var total) && total > 0
                            && d.TryGetValue("BytesDownloaded", out var db) && long.TryParse(db, out var done) && done > 0)
                            progress = Math.Clamp(done / (double)total, 0, 1);
                    }
                    result.Add(new Game
                    {
                        Id = "steam:" + id,
                        Name = name,
                        Source = "Steam",
                        SteamAppId = id,
                        InstallDir = installDir == null ? null : Path.Combine(apps, "common", installDir),
                        LocalCover = FindLocalCover(steam, id),
                        Installing = installing,
                        Progress = progress,
                        LastPlayed = last,
                        InstalledAt = File.GetCreationTime(acf),
                    });
                }
                catch { /* manifesto ilegível: ignora */ }
            }
        }
        return result;
    }

    static string? FindLocalCover(string steam, string appId)
    {
        var dir = Path.Combine(steam, "appcache", "librarycache", appId);
        if (!Directory.Exists(dir)) return null;
        foreach (var n in new[] { "library_600x900_2x.jpg", "library_600x900.jpg" })
        {
            var f = Path.Combine(dir, n);
            if (File.Exists(f)) return f;
        }
        // Formato novo da Steam: subpastas com hash e a capa em pé chamada library_capsule.jpg.
        return Directory.EnumerateFiles(dir, "library_600x900*.jpg", SearchOption.AllDirectories).FirstOrDefault()
            ?? Directory.EnumerateFiles(dir, "library_capsule*.jpg", SearchOption.AllDirectories).FirstOrDefault();
    }
}

