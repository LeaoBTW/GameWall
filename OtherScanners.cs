using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;

namespace GameWall;

public static class EpicScanner
{
    public static List<Game> Scan()
    {
        var result = ScanNewLauncher();
        var ids = result.Select(g => g.Id).ToHashSet();
        foreach (var g in ScanOldLauncher())
            if (ids.Add(g.Id)) result.Add(g);
        return result;
    }

    static string Str(JsonElement e, string k) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    public static string NewLauncherDir =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Epic Games\EpicGamesLauncher", "AppDataPath", null) as string
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "com.epicgames.eglv2");

    /// <summary>Launcher novo (com.epicgames.eglv2): installations.jsonl é um histórico; vale a última linha de cada instalação.</summary>
    static List<Game> ScanNewLauncher()
    {
        var result = new List<Game>();
        var dir = NewLauncherDir;
        var file = Path.Combine(dir, "installations.jsonl");
        if (!File.Exists(file)) return result;

        var latest = new Dictionary<string, JsonElement>();
        foreach (var line in File.ReadLines(file))
        {
            try
            {
                var e = JsonDocument.Parse(line).RootElement;
                var id = Str(e, "installationId");
                if (id == "") continue;
                if (e.TryGetProperty("deleted", out var del) && del.ValueKind == JsonValueKind.True) latest.Remove(id);
                else latest[id] = e;
            }
            catch { }
        }

        // Nomes e capas vêm do cache do catálogo que o próprio launcher guarda.
        JsonElement items = default;
        try
        {
            var cat = Path.Combine(dir, "cache", "prod", "catalog-cache.json");
            if (File.Exists(cat)) items = JsonDocument.Parse(File.ReadAllText(cat)).RootElement.GetProperty("items");
        }
        catch { }

        var lastPlayed = ReadLastPlayed(Path.Combine(dir, "last-played.json"));

        foreach (var e in latest.Values)
        {
            var installDir = Str(e, "dir");
            if (installDir == "" || !Directory.Exists(installDir)) continue;
            string ns = Str(e, "namespace"), item = Str(e, "itemId"), artifact = Str(e, "artifactId");

            string title = "", tall = "";
            if (items.ValueKind == JsonValueKind.Object && items.TryGetProperty(item, out var entry) && entry.TryGetProperty("item", out var it))
            {
                title = Str(it, "title");
                if (it.TryGetProperty("keyImages", out var imgs) && imgs.ValueKind == JsonValueKind.Array)
                    foreach (var img in imgs.EnumerateArray())
                        if (Str(img, "type") is "DieselGameBoxTall" or "OfferImageTall") { tall = Str(img, "url"); break; }
            }
            if (title == "") title = FolderScanner.CleanName(Path.GetFileName(installDir.TrimEnd('\\')));

            var exe = Str(e, "launchExecutable");
            lastPlayed.TryGetValue($"{ns}:{item}:{artifact}", out var lp);
            result.Add(new Game
            {
                Id = "epic:" + artifact,
                Name = title,
                Source = "Epic",
                EpicLaunchUri = $"com.epicgames.launcher://apps/{ns}%3A{item}%3A{artifact}?action=launch&silent=true",
                InstallDir = installDir,
                ExePath = exe == "" ? null : Path.Combine(installDir, exe.Replace('/', '\\')),
                LocalCover = FolderScanner.FindCover(installDir),
                RemoteCoverUrl = tall == "" ? null : tall,
                Installing = e.TryGetProperty("complete", out var comp) && comp.ValueKind == JsonValueKind.False,
                LastPlayed = lp,
                InstalledAt = Directory.GetCreationTime(installDir),
            });
        }
        return result;
    }

    static Dictionary<string, DateTime> ReadLastPlayed(string file)
    {
        var d = new Dictionary<string, DateTime>();
        try
        {
            if (!File.Exists(file)) return d;
            foreach (var account in JsonDocument.Parse(File.ReadAllText(file)).RootElement.EnumerateObject())
                if (account.Value.ValueKind == JsonValueKind.Object)
                    foreach (var p in account.Value.EnumerateObject())
                        if (DateTime.TryParse(p.Value.GetString(), out var t) && (!d.TryGetValue(p.Name, out var old) || t > old))
                            d[p.Name] = t;
        }
        catch { }
        return d;
    }

    /// <summary>Launcher antigo: arquivos .item em ProgramData.</summary>
    static List<Game> ScanOldLauncher()
    {
        var result = new List<Game>();
        var dirs = new List<string> { @"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests" };
        if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Epic Games\EpicGamesLauncher", "AppDataPath", null) is string ad)
            dirs.Insert(0, Path.Combine(ad, "Manifests"));
        var dir = dirs.FirstOrDefault(Directory.Exists);
        if (dir == null) return result;

        foreach (var file in Directory.EnumerateFiles(dir, "*.item"))
        {
            try
            {
                var r = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
                if (r.TryGetProperty("bIsIncompleteInstall", out var inc) && inc.ValueKind == JsonValueKind.True) continue;
                if (r.TryGetProperty("AppCategories", out var cats) && cats.ValueKind == JsonValueKind.Array)
                {
                    var list = cats.EnumerateArray().Select(c => c.GetString() ?? "").ToList();
                    if (list.Count > 0 && (!list.Contains("games") || list.Contains("addons"))) continue;
                }
                string appName = Str(r, "AppName"), name = Str(r, "DisplayName"), install = Str(r, "InstallLocation"), exe = Str(r, "LaunchExecutable");
                if (appName == "" || name == "" || !Directory.Exists(install)) continue;
                result.Add(new Game
                {
                    Id = "epic:" + appName,
                    Name = name,
                    Source = "Epic",
                    EpicLaunchUri = $"com.epicgames.launcher://apps/{Str(r, "CatalogNamespace")}%3A{Str(r, "CatalogItemId")}%3A{appName}?action=launch&silent=true",
                    InstallDir = install,
                    ExePath = exe != "" ? Path.Combine(install, exe) : null,
                    LocalCover = FolderScanner.FindCover(install),
                    InstalledAt = File.GetLastWriteTime(file),
                });
            }
            catch { }
        }
        return result;
    }
}

/// <summary>Jogos instalados pelo app Xbox (pastas indicadas pelo arquivo .GamingRoot de cada disco).</summary>
public static class XboxScanner
{
    public static List<Game> Scan()
    {
        var result = new List<Game>();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            var root = ReadGamingRoot(drive.RootDirectory.FullName);
            if (root == null || !Directory.Exists(root)) continue;
            foreach (var sub in SafeDirs(root))
            {
                var content = Directory.Exists(Path.Combine(sub, "Content")) ? Path.Combine(sub, "Content") : sub;
                var g = ReadGame(content);
                if (g != null) result.Add(g);
            }
        }
        return result;
    }

    static IEnumerable<string> SafeDirs(string d)
    {
        try { return Directory.GetDirectories(d); } catch { return Array.Empty<string>(); }
    }

    /// <summary>.GamingRoot: cabeçalho "RGBX", 4 bytes, depois o caminho em UTF-16 relativo ao disco.</summary>
    static string? ReadGamingRoot(string driveRoot)
    {
        try
        {
            var f = Path.Combine(driveRoot, ".GamingRoot");
            if (!File.Exists(f)) return null;
            var b = File.ReadAllBytes(f);
            if (b.Length <= 8) return null;
            var rel = Encoding.Unicode.GetString(b, 8, b.Length - 8).TrimEnd('\0', ' ');
            return Path.Combine(driveRoot, rel);
        }
        catch { return null; }
    }

    static Game? ReadGame(string content)
    {
        try
        {
            var cfgFile = Directory.EnumerateFiles(content, "MicrosoftGame.config").FirstOrDefault();
            var manifestFile = Path.Combine(content, "appxmanifest.xml");
            if (cfgFile == null && !File.Exists(manifestFile)) return null;

            string? name = null, publisher = null, display = null, appId = null, logo = null;
            if (cfgFile != null)
            {
                var x = XDocument.Load(cfgFile).Root!;
                var id = x.Element("Identity");
                name = id?.Attribute("Name")?.Value;
                publisher = id?.Attribute("Publisher")?.Value;
                var vis = x.Element("ShellVisuals");
                display = vis?.Attribute("DefaultDisplayName")?.Value;
                logo = vis?.Attribute("Square480x480Logo")?.Value ?? vis?.Attribute("Square150x150Logo")?.Value;
                appId = x.Element("ExecutableList")?.Elements("Executable").FirstOrDefault()?.Attribute("Id")?.Value;
            }
            if (File.Exists(manifestFile))
            {
                var m = XDocument.Load(manifestFile).Root!;
                XNamespace ns = m.GetDefaultNamespace();
                var id = m.Element(ns + "Identity");
                name ??= id?.Attribute("Name")?.Value;
                publisher ??= id?.Attribute("Publisher")?.Value;
                var dn = m.Element(ns + "Properties")?.Element(ns + "DisplayName")?.Value;
                if (display == null && dn != null && !dn.StartsWith("ms-resource:")) display = dn;
                appId = m.Element(ns + "Applications")?.Elements(ns + "Application").FirstOrDefault()?.Attribute("Id")?.Value ?? appId;
            }
            if (name == null || publisher == null || appId == null) return null;
            display ??= FolderScanner.CleanName(Path.GetFileName(Path.GetDirectoryName(content.TrimEnd('\\')) ?? content));

            var logoPath = logo == null ? null : Path.Combine(content, logo);
            return new Game
            {
                Id = "xbox:" + name,
                Name = display,
                Source = "Xbox",
                XboxAppId = $"{name}_{PublisherHash(publisher)}!{appId}",
                InstallDir = content,
                LocalCover = FolderScanner.FindCover(content),
                FallbackCover = logoPath != null && File.Exists(logoPath) ? logoPath : null,
                InstalledAt = Directory.GetCreationTime(content),
            };
        }
        catch { return null; }
    }

    /// <summary>Parte final do PackageFamilyName: SHA-256 do Publisher em UTF-16, 8 primeiros bytes em base32 (13 letras).</summary>
    public static string PublisherHash(string publisher)
    {
        const string alphabet = "0123456789abcdefghjkmnpqrstvwxyz";
        var hash = SHA256.HashData(Encoding.Unicode.GetBytes(publisher));
        ulong v = 0;
        for (var i = 0; i < 8; i++) v = (v << 8) | hash[i];
        var sb = new StringBuilder();
        // 64 bits + 1 bit zero = 65 bits = 13 grupos de 5
        for (var i = 0; i < 13; i++)
        {
            var shift = 59 - i * 5;
            var idx = shift >= 0 ? (int)((v >> shift) & 31) : (int)((v << -shift) & 31);
            sb.Append(alphabet[idx]);
        }
        return sb.ToString();
    }
}

public static class FolderScanner
{
    static readonly HashSet<string> CoverNames = new(StringComparer.OrdinalIgnoreCase)
        { "cover", "capa", "poster", "folder", "boxart", "box", "library_600x900" };
    static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".bmp" };
    static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
        { "steamapps", "_CommonRedist", "CommonRedist", "Redist", "redist", "DirectX", "$RECYCLE.BIN", "System Volume Information", "Windows", "Program Files", "Program Files (x86)", "ProgramData" };
    static readonly HashSet<string> GameMarkers = new(StringComparer.OrdinalIgnoreCase)
        { "Binaries", "Engine", "bin", "x64", "Win64", "Content", "Paks", ".egstore", "MonoBleedingEdge", "Data", "Assets", "game" };
    static readonly string[] NotGameExe = { "unins", "setup", "install", "crash", "redist", "dxsetup", "vcredist", "vc_redist", "dotnet", "report", "updater", "prereq", "crs-", "handler", "uploader", "quicksfv", "dxweb" };

    public static string? FindCover(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir).FirstOrDefault(f =>
                ImageExts.Contains(Path.GetExtension(f)) && CoverNames.Contains(Path.GetFileNameWithoutExtension(f)));
        }
        catch { return null; }
    }

    /// <summary>"Stardew.Valley.v1.5.6H3" → "Stardew Valley".</summary>
    public static string CleanName(string n)
    {
        const RegexOptions I = RegexOptions.IgnoreCase;
        var s = n;
        s = Regex.Replace(s, @"-[A-Z0-9]{3,}$", "");                                              // -GRUPO
        for (var i = 0; i < 3; i++)                                                               // -pc, _win64...
            s = Regex.Replace(s, @"[\s._\-](pc|win(64|32)?|windows|x64|x86|portable|repack|gog)$", "", I);
        s = Regex.Replace(s, @"(^|[\s._\-])(v|ver|version)[\s.]?\d[\w.\-]*", "", I);              // v1.5.6
        s = Regex.Replace(s, @"(^|[\s._\-])Build[\s.]?\d+", "", I);
        s = Regex.Replace(s, @"[\s._\-]\d+([._\-]\d+)+[a-z]?$", "", I);                           // 0-20-15, 1.8E
        if (!s.Contains(' ')) s = Regex.Replace(s, @"[._\-]+", " ");
        if (!s.Contains(' ')) s = Regex.Replace(s, @"(?<=[a-z])(?=[A-Z])", " ");                   // SummertimeSaga
        s = Regex.Replace(s, @"\b(Repack|GOG|Portable|DRM\s*Free|MULTi\d+|Deluxe Edition Repack|x64|x86)\b", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"[\[\(][^\]\)]*[\]\)]", "");
        s = Regex.Replace(s, @"\s{2,}", " ").Trim(' ', '-', '_', '.');
        return s.Length == 0 ? n : s;
    }

    static bool GoodExe(string f) => !NotGameExe.Any(b => Path.GetFileName(f).Contains(b, StringComparison.OrdinalIgnoreCase));

    static bool LooksLikeGame(string dir)
    {
        try
        {
            if (Directory.EnumerateFiles(dir, "*.exe").Any(GoodExe)) return true;
            if (FindCover(dir) != null) return true;
            return Directory.EnumerateDirectories(dir).Any(d =>
            {
                var n = Path.GetFileName(d);
                return GameMarkers.Contains(n) || n.EndsWith("_Data", StringComparison.OrdinalIgnoreCase);
            });
        }
        catch { return false; }
    }

    static bool HasExeDeep(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true }).Any(GoodExe);
        }
        catch { return false; }
    }

    static bool Skip(string d)
    {
        var name = Path.GetFileName(d);
        if (name.StartsWith('.') || name.StartsWith('$') || SkipDirs.Contains(name)) return true;
        try
        {
            var a = File.GetAttributes(d);
            return a.HasFlag(FileAttributes.Hidden) || a.HasFlag(FileAttributes.System);
        }
        catch { return true; }
    }

    /// <summary>Desce pelas pastas até achar as pastas que são jogos (têm .exe ou estrutura de jogo).</summary>
    static void Walk(string dir, int depth, List<string> found)
    {
        string[] subs;
        try { subs = Directory.GetDirectories(dir); } catch { return; }
        foreach (var d in subs)
        {
            if (Skip(d)) continue;
            if (LooksLikeGame(d)) { found.Add(d); continue; }
            var before = found.Count;
            if (depth < 4) Walk(d, depth + 1, found);
            if (found.Count == before && HasExeDeep(d)) found.Add(d);
        }
    }

    static Game FromDir(string d, string source, string idPrefix, string? group = null) => new()
    {
        Id = idPrefix + d.ToLowerInvariant(),
        Name = CleanName(Path.GetFileName(d.TrimEnd('\\'))),
        Source = source,
        InstallDir = d,
        Group = group,
        LocalCover = FindCover(d),
        InstalledAt = Directory.GetCreationTime(d),
    };

    public static List<Game> Scan(AppConfig cfg)
    {
        var result = new List<Game>();
        foreach (var root in cfg.GameFolders.Where(Directory.Exists))
        {
            var found = new List<string>();
            // A própria pasta escolhida pode ser um jogo.
            if (LooksLikeGame(root)) found.Add(root);
            else Walk(root, 1, found);
            result.AddRange(found.Select(d => FromDir(d, "Pasta", "pasta:", root)));
        }

        foreach (var p in cfg.SingleGames)
        {
            try
            {
                if (File.Exists(p))
                {
                    var vi = FileVersionInfo.GetVersionInfo(p);
                    var dir = Path.GetDirectoryName(p)!;
                    var name = string.IsNullOrWhiteSpace(vi.ProductName) ? CleanName(Path.GetFileNameWithoutExtension(p)) : vi.ProductName.Trim();
                    result.Add(new Game
                    {
                        Id = "jogo:" + p.ToLowerInvariant(),
                        Name = name,
                        Source = "Avulso",
                        InstallDir = dir,
                        ExePath = p,
                        LocalCover = FindCover(dir),
                        InstalledAt = File.GetCreationTime(p),
                    });
                }
                else if (Directory.Exists(p)) result.Add(FromDir(p, "Avulso", "jogo:"));
            }
            catch { }
        }
        return result;
    }
}
