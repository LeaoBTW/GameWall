using System.Drawing.Imaging;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace GameWall;

/// <summary>Janela de configurações: a interface é uma página HTML (ui/index.html) dentro de um WebView2.</summary>
public sealed class SettingsForm : Form
{
    const string Host = "https://mural.app/";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "GameWall";

    readonly TrayApp app;
    readonly WebView2 web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(17, 19, 26) };
    readonly System.Windows.Forms.Timer previewTimer = new() { Interval = 120 };
    readonly System.Windows.Forms.Timer applyTimer = new() { Interval = 900 };
    readonly Dictionary<string, byte[]> thumbs = new();
    byte[] previewJpg = Array.Empty<byte>();
    int previewVersion;
    CoreWebView2? core;

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    AppConfig Cfg => app.Config;

    public SettingsForm(TrayApp app)
    {
        this.app = app;
        Text = "GameWall";
        Icon = AppIcon.Large;
        BackColor = Color.FromArgb(17, 19, 26);
        Size = new Size(1360, 880);
        MinimumSize = new Size(1040, 680);
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(web);

        previewTimer.Tick += (_, _) => { previewTimer.Stop(); RenderPreview(); };
        applyTimer.Tick += (_, _) => { applyTimer.Stop(); app.ApplyWallpaper(); };
        app.Status += OnStatus;
        app.GamesChanged += OnGamesChanged;
        app.SettingsChanged += OnSettingsChanged;
        FormClosed += (_, _) =>
        {
            app.Status -= OnStatus;
            app.GamesChanged -= OnGamesChanged;
            app.SettingsChanged -= OnSettingsChanged;
            if (applyTimer.Enabled) { applyTimer.Stop(); app.ApplyWallpaper(); }
        };
        Load += async (_, _) => await InitWebAsync();
    }

    async Task InitWebAsync()
    {
        try
        {
            await web.EnsureCoreWebView2Async(await AppWebView.Environment);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L.T("Não consegui abrir a interface (WebView2).\n") + ex.Message, "GameWall", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
            return;
        }
        core = web.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.AddWebResourceRequestedFilter(Host + "*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += OnResource;
        core.WebMessageReceived += OnMessage;
        core.Navigate(Host + "index.html");
    }

    // ---------- arquivos servidos para a página ----------

    void OnResource(object? s, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var uri = new Uri(e.Request.Uri);
        byte[]? body = null;
        var type = "application/octet-stream";
        switch (uri.AbsolutePath)
        {
            case "/index.html":
                using (var rs = typeof(SettingsForm).Assembly.GetManifestResourceStream("index.html")!)
                using (var ms = new MemoryStream()) { rs.CopyTo(ms); body = ms.ToArray(); }
                type = "text/html; charset=utf-8";
                break;
            case "/previa.jpg":
                body = previewJpg;
                type = "image/jpeg";
                break;
            case "/capa":
                var id = System.Web.HttpUtility.ParseQueryString(uri.Query)["id"];
                var g = app.Games.FirstOrDefault(x => x.Id == id);
                if (g?.CoverPath != null) { body = Thumb(g.CoverPath); type = "image/jpeg"; }
                break;
        }
        e.Response = body == null
            ? core!.Environment.CreateWebResourceResponse(null, 404, "Not Found", "")
            : core!.Environment.CreateWebResourceResponse(new MemoryStream(body), 200, "OK", $"Content-Type: {type}\nCache-Control: no-store");
    }

    byte[]? Thumb(string path)
    {
        if (thumbs.TryGetValue(path, out var b)) return b;
        var img = app.Cache.Get(path, 300);
        if (img == null) return null;
        using var ms = new MemoryStream();
        img.Save(ms, ImageFormat.Jpeg);
        return thumbs[path] = ms.ToArray();
    }

    // ---------- estado enviado para a página ----------

    void Post(object msg)
    {
        if (core != null && !IsDisposed) core.PostWebMessageAsJson(JsonSerializer.Serialize(msg, Json));
    }

    void OnStatus(string m) => Post(new { type = "status", text = m });

    void OnSettingsChanged() { SendState(); RenderPreview(); }

    void OnGamesChanged()
    {
        thumbs.Clear();
        SendState();
        RenderPreview();
    }

    static string CoverLabel(CoverKind k) => k switch
    {
        CoverKind.Propria => "própria", CoverKind.Local => "local", CoverKind.Baixada => "baixada", CoverKind.Icone => "ícone", _ => "sem capa",
    };

    string LaunchLabel(Game g)
    {
        if (Cfg.CustomExes.TryGetValue(g.Id, out var e)) return e;
        if (g.SteamAppId != null) return "Steam";
        if (g.EpicLaunchUri != null) return "Epic Games";
        if (g.XboxAppId != null) return "App Xbox";
        return g.ExePath ?? Launcher.FindExe(g.InstallDir) ?? "";
    }

    void SendState()
    {
        Post(new
        {
            type = "state",
            // Dicionário: as chaves ficam com o mesmo nome das opções (a página usa esses nomes).
            config = new Dictionary<string, object?>
            {
                ["UseSteam"] = Cfg.UseSteam, ["UseEpic"] = Cfg.UseEpic, ["UseXbox"] = Cfg.UseXbox, ["UseLaunchers"] = Cfg.UseLaunchers, ["OnlineCovers"] = Cfg.OnlineCovers,
                ["BackgroundColor"] = Cfg.BackgroundColor, ["BackgroundImage"] = Cfg.BackgroundImage, ["BackgroundDim"] = Cfg.BackgroundDim,
                ["LabelColor"] = Cfg.LabelColor, ["TextColor"] = Cfg.TextColor, ["ShowNames"] = Cfg.ShowNames,
                ["MaxCoverWidth"] = Cfg.MaxCoverWidth, ["MinCoverWidth"] = Cfg.MinCoverWidth, ["Spacing"] = Cfg.Spacing,
                ["MarginLeft"] = Cfg.MarginLeft, ["MarginTop"] = Cfg.MarginTop, ["MarginRight"] = Cfg.MarginRight, ["MarginBottom"] = Cfg.MarginBottom,
                ["Sort"] = Cfg.Sort.ToString(), ["Gear"] = Cfg.Gear.ToString(), ["DoubleClickToLaunch"] = Cfg.DoubleClickToLaunch,
                ["Startup"] = IsStartupEnabled(),
                ["Style"] = Cfg.Style.ToString(), ["ActiveTab"] = Cfg.ActiveTab, ["Theme"] = Cfg.Theme.ToString(), ["CardStyle"] = Cfg.CardStyle.ToString(), ["AllTabIndex"] = Cfg.AllTabIndex, ["Language"] = L.Lang, ["IconOpacity"] = Cfg.IconOpacity, ["VerticalAlign"] = Cfg.VerticalAlign.ToString(),
            },
            collections = Cfg.Collections.Select(c => new { c.Name, Games = c.Games }),
            themes = ThemeSpec.All.Select(t => new { id = t.Id.ToString(), t.Name, t.Description, t.Background, t.Label, t.Text, style = CardSpec.Of(t.Card).LabelStyle.ToString(), CardSpec.Of(t.Card).Radius, t.Gradient, t.Tint }),
            cards = CardSpec.All.Select(c => new { id = c.Id.ToString(), c.Name, c.Description, style = c.LabelStyle.ToString(), c.Radius }),
            screens = Screen.AllScreens.Select((s, i) => new { id = s.DeviceName, n = i + 1, x = s.Bounds.X, y = s.Bounds.Y, w = s.Bounds.Width, h = s.Bounds.Height, primary = s.Primary, on = Cfg.MonitorEnabled(s) }),
            folders = Cfg.GameFolders,
            singles = Cfg.SingleGames,
            suggestions = app.Suggestions.Select(s => new { s.Exe, s.Name }),
            games = app.Games.OrderBy(g => g.DisplayName, StringComparer.CurrentCultureIgnoreCase).Select(g => new
            {
                g.Id,
                Name = g.DisplayName,
                Original = g.Name,
                g.Source,
                Hidden = Cfg.Hidden.Contains(g.Id),
                Cover = g.CoverPath == null ? null : $"{Host}capa?id={Uri.EscapeDataString(g.Id)}&v={g.CoverPath.GetHashCode():x}",
                CoverKind = CoverLabel(g.CoverKind),
                Launch = LaunchLabel(g),
                CustomExe = Cfg.CustomExes.ContainsKey(g.Id),
                CustomCover = Cfg.CustomCovers.ContainsKey(g.Id),
                Group = g.Group ?? (g.Source == "Avulso" ? "avulso" : null),
                g.Installing,
                g.Progress,
            }),
        });
    }

    bool previewBusy, previewAgain;

    /// <summary>Desenha a prévia em segundo plano, para a janela não travar.</summary>
    async void RenderPreview()
    {
        if (previewBusy) { previewAgain = true; return; }
        previewBusy = true;
        try
        {
            do
            {
                previewAgain = false;
                var screen = Screen.PrimaryScreen is { } ps && Cfg.MonitorEnabled(ps) ? ps : Screen.AllScreens.FirstOrDefault(Cfg.MonitorEnabled) ?? Screen.PrimaryScreen!;
                var b = screen.Bounds;
                var work = new Rectangle(screen.WorkingArea.X - b.X, screen.WorkingArea.Y - b.Y, screen.WorkingArea.Width, screen.WorkingArea.Height);
                var visible = Library.Visible(Cfg, app.Games);
                var (jpg, shown, total) = await Task.Run(() =>
                {
                    var r = Renderer.Render(visible, Cfg, b.Size, work, app.Cache);
                    using (r.Image)
                    using (var ms = new MemoryStream())
                    {
                        r.Image.Save(ms, ImageFormat.Jpeg);
                        return (ms.ToArray(), r.Cards.Count, r.Total);
                    }
                });
                if (IsDisposed) return;
                previewJpg = jpg;
                Post(new
                {
                    type = "preview",
                    url = $"{Host}previa.jpg?v={++previewVersion}",
                    shown,
                    total,
                    width = b.Width,
                    height = b.Height,
                });
            } while (previewAgain);
        }
        catch { }
        finally { previewBusy = false; }
    }

    void Changed(bool apply = true)
    {
        Cfg.Save();
        previewTimer.Stop(); previewTimer.Start();
        if (apply) { applyTimer.Stop(); applyTimer.Start(); }
    }

    // ---------- mensagens da página ----------

    async void OnMessage(object? s, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonElement m;
        try { m = JsonDocument.Parse(e.WebMessageAsJson).RootElement; } catch { return; }
        string Str(string k) => m.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        var game = app.Games.FirstOrDefault(g => g.Id == Str("id"));

        switch (Str("type"))
        {
            case "ready": SendState(); RenderPreview(); break;
            case "set": await SetValue(Str("key"), m.GetProperty("value")); break;
            case "refresh": await app.RefreshAsync(true); break;
            case "apply": applyTimer.Stop(); app.ApplyWallpaper(); break;

            case "addFolder":
                using (var d = new FolderBrowserDialog { Description = L.T("Pasta com jogos (pode ter subpastas de categorias)"), UseDescriptionForTitle = true })
                    if (d.ShowDialog(this) == DialogResult.OK && !Cfg.GameFolders.Contains(d.SelectedPath, StringComparer.OrdinalIgnoreCase))
                    { Cfg.GameFolders.Add(d.SelectedPath); Cfg.Save(); await app.RefreshAsync(false); }
                break;
            case "addExe":
                using (var d = new OpenFileDialog { Title = L.T("Executável do jogo"), Filter = L.T("Programas (*.exe)|*.exe") })
                    if (d.ShowDialog(this) == DialogResult.OK && !Cfg.SingleGames.Contains(d.FileName, StringComparer.OrdinalIgnoreCase))
                    { Cfg.SingleGames.Add(d.FileName); Cfg.Save(); await app.RefreshAsync(false); }
                break;
            case "addSuggestion":
            {
                var exe = Str("exe");
                if (File.Exists(exe) && !Cfg.SingleGames.Contains(exe, StringComparer.OrdinalIgnoreCase)) { Cfg.SingleGames.Add(exe); Cfg.Save(); await app.RefreshAsync(false); }
                break;
            }
            case "ignoreSuggestion":
                app.DismissSuggestion(Str("exe"));
                SendState();
                break;
            case "removeSource":
                var p = Str("path");
                Cfg.GameFolders.RemoveAll(x => x.Equals(p, StringComparison.OrdinalIgnoreCase));
                Cfg.SingleGames.RemoveAll(x => x.Equals(p, StringComparison.OrdinalIgnoreCase));
                Cfg.Save();
                await app.RefreshAsync(false);
                break;

            case "pickBg":
                using (var d = new OpenFileDialog { Title = L.T("Imagem de fundo"), Filter = L.T("Imagens|*.jpg;*.jpeg;*.png;*.bmp") })
                    if (d.ShowDialog(this) == DialogResult.OK)
                    { app.Cache.Forget(d.FileName); Cfg.BackgroundImage = d.FileName; Changed(); SendState(); }
                break;
            case "clearBg": Cfg.BackgroundImage = null; Changed(); SendState(); break;

            case "toggle" when game != null:
                if (!Cfg.Hidden.Remove(game.Id)) Cfg.Hidden.Add(game.Id);
                Changed(); SendState();
                break;
            case "showAll": Cfg.Hidden.Clear(); Changed(); SendState(); break;
            case "hideAll": foreach (var g in app.Games) Cfg.Hidden.Add(g.Id); Changed(); SendState(); break;
            case "rename" when game != null:
                var name = Str("value").Trim();
                if (name == "" || name == game.Name) Cfg.CustomNames.Remove(game.Id); else Cfg.CustomNames[game.Id] = name;
                Library.ApplyNames(app.Games, Cfg);
                Changed(); SendState();
                break;
            case "cover" when game != null:
                using (var d = new OpenFileDialog { Title = L.CoverFor(game.DisplayName), Filter = L.T("Imagens|*.jpg;*.jpeg;*.png;*.bmp") })
                    if (d.ShowDialog(this) == DialogResult.OK)
                    {
                        app.Cache.Forget(d.FileName); thumbs.Remove(d.FileName);
                        Cfg.CustomCovers[game.Id] = d.FileName;
                        CoverService.ResolveLocal(game, Cfg);
                        Changed(); SendState();
                    }
                break;
            case "resetCover" when game != null:
                Cfg.CustomCovers.Remove(game.Id);
                CoverService.ResolveLocal(game, Cfg);
                Changed(); SendState();
                break;
            case "exe" when game != null:
                using (var d = new OpenFileDialog { Title = L.HowToOpen(game.DisplayName), Filter = L.T("Programas e atalhos|*.exe;*.lnk;*.url;*.bat|Todos|*.*") })
                {
                    if (game.InstallDir != null && Directory.Exists(game.InstallDir)) d.InitialDirectory = game.InstallDir;
                    if (d.ShowDialog(this) == DialogResult.OK) { Cfg.CustomExes[game.Id] = d.FileName; Cfg.Save(); SendState(); }
                }
                break;
            case "resetExe" when game != null: Cfg.CustomExes.Remove(game.Id); Cfg.Save(); SendState(); break;
            case "launch" when game != null: Launcher.Launch(game, Cfg); break;
            case "theme":
                if (Enum.TryParse<Theme>(Str("id"), out var th)) { Cfg.ApplyTheme(th); Changed(); SendState(); }
                break;
            case "toggleMonitor":
            {
                var id = Str("id");
                if (!Cfg.DisabledMonitors.Remove(id)) Cfg.DisabledMonitors.Add(id);
                Changed(); SendState();
                break;
            }

            // pastas criadas pelo usuário (abas do modo completo)
            case "newFolder":
            {
                var n = Str("name").Trim();
                if (n != "" && !Cfg.Collections.Any(c => c.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)))
                { Cfg.Collections.Add(new GameCollection { Name = n }); Changed(); SendState(); }
                break;
            }
            case "renameFolder":
            {
                var c = Cfg.Collections.FirstOrDefault(x => x.Name == Str("name"));
                var n = Str("value").Trim();
                if (c != null && n != "" && !Cfg.Collections.Any(x => x != c && x.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)))
                {
                    if (Cfg.ActiveTab == c.Name) Cfg.ActiveTab = n;
                    c.Name = n; Changed(); SendState();
                }
                break;
            }
            case "deleteFolder":
            {
                var idx = Cfg.Collections.FindIndex(x => x.Name == Str("name"));
                if (idx >= 0)
                {
                    Cfg.Collections.RemoveAt(idx);
                    if (idx < Cfg.AllTabIndex) Cfg.AllTabIndex--;
                    Cfg.AllTabIndex = Math.Clamp(Cfg.AllTabIndex, 0, Cfg.Collections.Count);
                }
                if (!Cfg.Collections.Any(x => x.Name == Cfg.ActiveTab)) Cfg.ActiveTab = Renderer.DefaultTab(Cfg);
                Changed(); SendState();
                break;
            }
            case "orderTabs":
            {
                // ordem completa das abas, com "" no lugar de "Todos"; a primeira vira a aba padrão
                if (!m.TryGetProperty("order", out var arr) || arr.ValueKind != JsonValueKind.Array) break;
                var order = arr.EnumerateArray().Select(v => v.GetString() ?? "").ToList();
                var byName = Cfg.Collections.ToDictionary(c => c.Name);
                var newList = order.Where(byName.ContainsKey).Select(n => byName[n]).ToList();
                newList.AddRange(Cfg.Collections.Where(c => !newList.Contains(c))); // nenhuma pasta se perde
                Cfg.Collections = newList;
                var all = order.Where(n => n == "" || byName.ContainsKey(n)).ToList().IndexOf("");
                Cfg.AllTabIndex = all < 0 ? 0 : all;
                Cfg.ActiveTab = Renderer.DefaultTab(Cfg);
                Changed(); SendState();
                break;
            }
            case "moveFolder":
            {
                var i = Cfg.Collections.FindIndex(x => x.Name == Str("name"));
                var j = i + (Str("dir") == "up" ? -1 : 1);
                if (i >= 0 && j >= 0 && j < Cfg.Collections.Count)
                { (Cfg.Collections[i], Cfg.Collections[j]) = (Cfg.Collections[j], Cfg.Collections[i]); Changed(); SendState(); }
                break;
            }
            case "toggleInFolder" when game != null:
            {
                var c = Cfg.Collections.FirstOrDefault(x => x.Name == Str("name"));
                if (c != null) { if (!c.Games.Remove(game.Id)) c.Games.Add(game.Id); Changed(); SendState(); }
                break;
            }
        }
    }

    async Task SetValue(string key, JsonElement v)
    {
        int I() => v.ValueKind == JsonValueKind.Number ? v.GetInt32() : int.TryParse(v.GetString(), out var n) ? n : 0;
        bool B() => v.ValueKind == JsonValueKind.True;
        string S() => v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString();

        var rescan = false;
        switch (key)
        {
            case "UseSteam": Cfg.UseSteam = B(); rescan = true; break;
            case "UseEpic": Cfg.UseEpic = B(); rescan = true; break;
            case "UseXbox": Cfg.UseXbox = B(); rescan = true; break;
            case "UseLaunchers": Cfg.UseLaunchers = B(); rescan = true; break;
            case "OnlineCovers": Cfg.OnlineCovers = B(); rescan = true; break;
            case "BackgroundColor": Cfg.BackgroundColor = S(); break;
            case "LabelColor": Cfg.LabelColor = S(); break;
            case "TextColor": Cfg.TextColor = S(); break;
            case "BackgroundDim": Cfg.BackgroundDim = Math.Clamp(I(), 0, 100); break;
            case "ShowNames": Cfg.ShowNames = B(); break;
            case "IconOpacity": Cfg.IconOpacity = Math.Clamp(I(), 10, 100); break;
            case "VerticalAlign": if (Enum.TryParse<VerticalAlign>(S(), out var va)) Cfg.VerticalAlign = va; break;
            case "MaxCoverWidth": Cfg.MaxCoverWidth = Math.Clamp(I(), 40, 500); break;
            case "MinCoverWidth": Cfg.MinCoverWidth = Math.Clamp(I(), 30, 400); break;
            case "Spacing": Cfg.Spacing = Math.Clamp(I(), 0, 150); break;
            case "MarginLeft": Cfg.MarginLeft = Math.Clamp(I(), 0, 3000); break;
            case "MarginTop": Cfg.MarginTop = Math.Clamp(I(), 0, 3000); break;
            case "MarginRight": Cfg.MarginRight = Math.Clamp(I(), 0, 3000); break;
            case "MarginBottom": Cfg.MarginBottom = Math.Clamp(I(), 0, 3000); break;
            case "Sort": if (Enum.TryParse<SortMode>(S(), out var so)) Cfg.Sort = so; break;
            case "Gear": if (Enum.TryParse<GearCorner>(S(), out var gc)) Cfg.Gear = gc; break;
            case "Style": if (Enum.TryParse<WallStyle>(S(), out var st)) { Cfg.Style = st; Cfg.ActiveTab = Renderer.DefaultTab(Cfg); } break;
            case "Language": Cfg.Language = S() is "pt" or "en" ? S() : ""; Cfg.Save(); app.LanguageChanged(); SendState(); return;
            case "CardStyle": if (Enum.TryParse<CardStyle>(S(), out var cs)) Cfg.CardStyle = cs; SendState(); break;
            case "ActiveTab": Cfg.ActiveTab = S(); break;
            case "DoubleClickToLaunch": Cfg.DoubleClickToLaunch = B(); break;
            case "Startup": SetStartup(B()); SendState(); return;
            default: return;
        }
        if (rescan) { Cfg.Save(); await app.RefreshAsync(key == "OnlineCovers"); }
        else Changed();
    }

    static bool IsStartupEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(RunName) != null;
    }

    static void SetStartup(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
        else k.DeleteValue(RunName, false);
    }
}
