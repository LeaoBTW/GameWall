using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameWall;

/// <summary>
/// Jogos de launchers fora da Steam, Epic e Xbox. Cada um guarda onde instalou os jogos:
/// HoYoPlay e GOG no registro do Windows, Riot em ProgramData, Ubisoft no registro.
/// Sempre que dá, o jogo abre direto pelo .exe (ex.: Genshin pelo GenshinImpact.exe).
/// </summary>
public static class LauncherScanners
{
    public static List<Game> Scan()
    {
        var all = new List<Game>();
        void Add(Func<IEnumerable<Game>> f) { try { all.AddRange(f()); } catch { } }
        Add(HoYoPlay);
        Add(Riot);
        Add(Gog);
        Add(Ubisoft);
        return all;
    }

    static DateTime? Created(string dir) { try { return Directory.GetCreationTime(dir); } catch { return null; } }

    static bool HasExe(string dir)
    {
        try { return Directory.EnumerateFiles(dir, "*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).Any(); }
        catch { return false; }
    }

    // ---------- HoYoPlay (Genshin Impact, Honkai: Star Rail, Zenless Zone Zero, Honkai Impact 3rd)

    static readonly (string biz, string name, string[] exes)[] HoYoGames =
    {
        ("hk4e", "Genshin Impact", new[] { "GenshinImpact.exe", "YuanShen.exe" }),
        ("hkrpg", "Honkai: Star Rail", new[] { "StarRail.exe" }),
        ("nap", "Zenless Zone Zero", new[] { "ZenlessZoneZero.exe" }),
        ("bh3", "Honkai Impact 3rd", new[] { "BH3.exe" }),
    };

    static IEnumerable<Game> HoYoPlay()
    {
        foreach (var rootPath in new[] { @"Software\Cognosphere\HYP", @"Software\miHoYo\HYP" })
        {
            using var root = Registry.CurrentUser.OpenSubKey(rootPath);
            if (root == null) continue;
            foreach (var verName in root.GetSubKeyNames())
            {
                using var ver = root.OpenSubKey(verName);
                if (ver == null) continue;
                foreach (var bizName in ver.GetSubKeyNames())
                {
                    using var k = ver.OpenSubKey(bizName);
                    if (k?.GetValue("GameInstallPath") is not string dir || !Directory.Exists(dir)) continue;
                    var biz = (k.GetValue("GameBiz") as string ?? bizName).ToLowerInvariant();
                    var info = HoYoGames.FirstOrDefault(h => biz.StartsWith(h.biz));
                    var exe = info.exes?.Select(e => Path.Combine(dir, e)).FirstOrDefault(File.Exists) ?? Launcher.FindExe(dir);
                    if (exe == null) continue;
                    yield return new Game
                    {
                        Id = "hoyo:" + biz,
                        Name = info.name ?? FileVersionInfo.GetVersionInfo(exe).ProductName ?? Path.GetFileName(dir),
                        Source = "HoYoPlay",
                        InstallDir = dir,
                        ExePath = exe, // abre direto o jogo, não o HoYoPlay
                        InstalledAt = Created(dir),
                    };
                }
            }
        }
    }

    // ---------- Riot (VALORANT, League of Legends, 2XKO, Legends of Runeterra)

    static readonly Dictionary<string, string> RiotNames = new()
    {
        ["valorant"] = "VALORANT",
        ["league_of_legends"] = "League of Legends",
        ["bacon"] = "Legends of Runeterra",
        ["lion"] = "2XKO",
    };

    static IEnumerable<Game> Riot()
    {
        var baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games");
        var meta = Path.Combine(baseDir, "Metadata");
        if (!Directory.Exists(meta)) yield break;

        // O Riot Client é quem abre os jogos (o .exe do VALORANT sozinho não entra no jogo).
        string? client = null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(baseDir, "RiotClientInstalls.json")));
            foreach (var k in new[] { "rc_default", "rc_live" })
                if (doc.RootElement.TryGetProperty(k, out var v) && v.GetString() is { } p && File.Exists(p)) { client = p; break; }
        }
        catch { }

        foreach (var dir in Directory.EnumerateDirectories(meta, "*.live"))
        {
            var product = Path.GetFileName(dir)[..^".live".Length];
            if (!RiotNames.TryGetValue(product, out var name)) continue; // TFT faz parte do LoL
            var yaml = Path.Combine(dir, $"{product}.live.product_settings.yaml");
            if (!File.Exists(yaml)) continue;
            var m = Regex.Match(File.ReadAllText(yaml), @"product_install_full_path:\s*""?([^""\r\n]+)");
            if (!m.Success) continue;
            var install = m.Groups[1].Value.Trim().Replace('/', '\\');
            if (!Directory.Exists(install) || !HasExe(install)) continue;

            var icon = Directory.EnumerateFiles(dir, "*.ico").FirstOrDefault();
            yield return new Game
            {
                Id = "riot:" + product,
                Name = name,
                Source = "Riot",
                InstallDir = install,
                ExePath = Launcher.FindExe(install), // para o ícone da capa
                LaunchTarget = client,
                LaunchArgs = client == null ? null : $"--launch-product={product} --launch-patchline=live",
                FallbackCover = null,
                InstalledAt = Created(install),
            };
        }
    }

    // ---------- GOG

    static IEnumerable<Game> Gog()
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games")
                      ?? Registry.LocalMachine.OpenSubKey(@"SOFTWARE\GOG.com\Games");
        if (root == null) yield break;
        var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in root.GetSubKeyNames())
        {
            using var k = root.OpenSubKey(id);
            if (k == null) continue;
            // DLCs dependem de outro jogo e ficam na mesma pasta: só entra o jogo principal
            if (k.GetValue("dependsOn") is string dep && dep.Trim() != "") continue;
            if (k.GetValue("path") is not string dir || !Directory.Exists(dir) || !seenDirs.Add(dir)) continue;
            var exe = k.GetValue("exe") as string;
            if (exe != null && !Path.IsPathRooted(exe)) exe = Path.Combine(dir, exe);
            if (exe == null || !File.Exists(exe)) exe = Launcher.FindExe(dir);
            if (exe == null) continue;
            yield return new Game
            {
                Id = "gog:" + id,
                Name = k.GetValue("gameName") as string ?? Path.GetFileName(dir),
                Source = "GOG",
                InstallDir = dir,
                ExePath = exe,
                InstalledAt = Created(dir),
            };
        }
    }

    // ---------- Ubisoft Connect

    static IEnumerable<Game> Ubisoft()
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs");
        if (root == null) yield break;
        foreach (var id in root.GetSubKeyNames())
        {
            using var k = root.OpenSubKey(id);
            if (k?.GetValue("InstallDir") is not string dir) continue;
            dir = dir.Replace('/', '\\').TrimEnd('\\');
            if (!Directory.Exists(dir) || !HasExe(dir)) continue;
            yield return new Game
            {
                Id = "ubisoft:" + id,
                Name = Path.GetFileName(dir),
                Source = "Ubisoft",
                InstallDir = dir,
                ExePath = Launcher.FindExe(dir),
                LaunchTarget = $"uplay://launch/{id}/0", // jogos da Ubisoft exigem o Ubisoft Connect
                InstalledAt = Created(dir),
            };
        }
    }
}

/// <summary>Jogo encontrado na lista de jogos do Windows, ainda não adicionado.</summary>
public record Suggestion(string Exe, string Name);

/// <summary>
/// Sugestões: o Windows anota cada .exe que reconheceu como jogo (Modo de Jogo / Game Bar) em
/// HKCU\System\GameConfigStore. Os que existem e ainda não estão no mural viram sugestões.
/// </summary>
public static class GameSuggestions
{
    static readonly Regex NotGame = new(@"launcher|client|setup|unins|crash|helper|updater|redist|vc_redist|dxsetup", RegexOptions.IgnoreCase);
    static readonly Regex StoreDirs = new(@"\\steamapps\\|\\Epic Games\\|\\XboxGames\\|\\WindowsApps\\|\\Windows\\|\\Program Files\\WindowsApps", RegexOptions.IgnoreCase);
    static readonly HashSet<string> Inner = new(StringComparer.OrdinalIgnoreCase)
        { "binaries", "win64", "win32", "x64", "x86", "bin", "game", "live", "release", "shipping" };
    static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
        { "standalone", "launcher", "app", "client", "data", "main", "start", "play", "current" };

    static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s[1..];

    public static List<Suggestion> Find(AppConfig cfg, IReadOnlyList<Game> games)
    {
        var result = new List<Suggestion>();
        using var root = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
        if (root == null) return result;

        var known = games.Select(g => g.InstallDir).Where(d => d != null).Select(d => d!.TrimEnd('\\') + "\\").ToList();
        var knownExes = new HashSet<string>(games.Select(g => g.ExePath).Where(e => e != null)!, StringComparer.OrdinalIgnoreCase);
        knownExes.UnionWith(cfg.SingleGames);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var child in root.GetSubKeyNames())
        {
            using var k = root.OpenSubKey(child);
            if (k?.GetValue("MatchedExeFullPath") is not string exe || !seen.Add(exe)) continue;
            if (!File.Exists(exe) || StoreDirs.IsMatch(exe) || NotGame.IsMatch(Path.GetFileName(exe))) continue;
            if (cfg.IgnoredSuggestions.Contains(exe) || knownExes.Contains(exe)) continue;
            if (known.Any(d => exe.StartsWith(d, StringComparison.OrdinalIgnoreCase))) continue;
            if (cfg.GameFolders.Any(f => exe.StartsWith(f.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))) continue;
            result.Add(new Suggestion(exe, NameFor(exe)));
        }
        return result.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Nome do jogo: o que está gravado no .exe ou o nome da pasta (pulando Binaries\Win64 e afins).</summary>
    public static string NameFor(string exe)
    {
        try
        {
            var v = FileVersionInfo.GetVersionInfo(exe);
            foreach (var n in new[] { v.ProductName, v.FileDescription })
                if (!string.IsNullOrWhiteSpace(n) && n.Trim().Length > 2 && !Regex.IsMatch(n, @"^(UnrealGame|Unity|Epic Games|Microsoft|BootstrapPackagedGame)", RegexOptions.IgnoreCase))
                    return n.Trim();
        }
        catch { }
        var dir = new DirectoryInfo(Path.GetDirectoryName(exe)!);
        // pasta genérica (Standalone, Launcher...): o nome do .exe costuma ser melhor (kogama.exe → Kogama)
        var exeName = Path.GetFileNameWithoutExtension(exe);
        if (Generic.Contains(dir.Name) && exeName.Length >= 4 && !Generic.Contains(exeName) && !Inner.Contains(exeName))
            return Capitalize(FolderScanner.CleanName(exeName));
        while (dir.Parent != null && (Inner.Contains(dir.Name) || Generic.Contains(dir.Name))) dir = dir.Parent;
        return FolderScanner.CleanName(dir.Name);
    }
}
