using Microsoft.Win32;

namespace GameWall;

/// <summary>Fica no canto do relógio: mantém o mural atualizado e abre os jogos quando você clica nas capas.</summary>
public sealed class TrayApp : ApplicationContext
{
    public AppConfig Config { get; } = AppConfig.Load();
    public List<Game> Games { get; private set; } = new();
    /// <summary>Jogos da lista do Windows que ainda não estão no mural.</summary>
    public List<Suggestion> Suggestions { get; private set; } = new();

    public void DismissSuggestion(string exe)
    {
        Config.IgnoredSuggestions.Add(exe);
        Config.Save();
        Suggestions = Suggestions.Where(s => !s.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)).ToList();
    }
    public CoverCache Cache { get; } = new();
    public event Action<string>? Status;
    public event Action? GamesChanged;

    readonly Control ui = new();
    readonly NotifyIcon tray;
    readonly DesktopClicks clicks;
    readonly LiveWall live = new();
    readonly TaskbarCreatedWatcher taskbarWatcher;
    List<CardHit> staticCards = new();
    List<Rectangle> staticGears = new();
    readonly System.Windows.Forms.Timer displayTimer = new() { Interval = 1500 };
    SettingsForm? form;
    bool loading;

    public TrayApp(EventWaitHandle openSignal, bool openSettings)
    {
        _ = ui.Handle; // cria a janela invisível usada para voltar à thread da interface

        L.Set(Config.Language);
        tray = new NotifyIcon
        {
            Icon = AppIcon.Small,
            Text = "GameWall",
            ContextMenuStrip = BuildMenu(),
            Visible = true,
        };
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenSettings(); };

        clicks = new DesktopClicks(ui)
        {
            DoubleClick = Config.DoubleClickToLaunch,
            HitTest = HitTest,
            Activate = Activate,
            Hover = p => live.Hover(p),
            IsOwnWindow = h => live.IsOwnWindow(h),
        };
        clicks.Start();

        // Explorer reiniciou (a camada do papel de parede some junto): recria o mural vivo.
        taskbarWatcher = new TaskbarCreatedWatcher(() => { live.Reset(); ApplyWallpaper(); });

        // Resolução ou monitores mudaram: refaz o mural.
        displayTimer.Tick += (_, _) => { displayTimer.Stop(); ApplyWallpaper(); };
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;

        ThreadPool.RegisterWaitForSingleObject(openSignal, (_, _) => ui.BeginInvoke(OpenSettings), null, -1, false);

        // Downloads da Steam: o progresso não dispara nenhum aviso de arquivo, então confere de tempos em tempos.
        progressTimer.Tick += async (_, _) => await UpdateDownloadsAsync();
        progressTimer.Start();

        // Ao abrir, o mural começa na primeira aba (Todos ou a primeira pasta, conforme a ordem escolhida).
        Config.ActiveTab = Renderer.DefaultTab(Config);

        if (openSettings) OpenSettings();
        _ = RefreshAsync(false);
    }

    ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(L.T("Configurações"), null, (_, _) => OpenSettings());
        menu.Items.Add(L.T("Atualizar jogos"), null, async (_, _) => await RefreshAsync(true));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.T("Sair"), null, (_, _) => ExitThread());
        return menu;
    }

    /// <summary>Idioma trocado nas configurações: refaz o menu da bandeja e o mural (abas e textos desenhados).</summary>
    public void LanguageChanged()
    {
        L.Set(Config.Language);
        var old = tray.ContextMenuStrip;
        tray.ContextMenuStrip = BuildMenu();
        old?.Dispose();
        ApplyWallpaper();
    }

    readonly System.Windows.Forms.Timer progressTimer = new() { Interval = 10000 };

    async Task UpdateDownloadsAsync()
    {
        var downloading = Games.Where(g => g.Installing && g.SteamAppId != null && g.InstallDir != null).ToList();
        if (downloading.Count == 0 || loading) return;
        var steam = SteamScanner.FindSteamPath();
        if (steam == null) return;
        var changed = await Task.Run(() =>
        {
            var any = false;
            foreach (var g in downloading)
            {
                var apps = Path.GetDirectoryName(Path.GetDirectoryName(g.InstallDir))!; // ...\steamapps\common\X → ...\steamapps
                var p = SteamDownload.Progress(steam, apps, g.SteamAppId!);
                if (p == null) continue;
                if (g.Progress is not { } old || (int)(old * 100) != (int)(p.Value * 100)) any = true;
                g.Progress = p;
            }
            return any;
        });
        if (!changed) return;
        lastSignature = Signature(Games);
        GamesChanged?.Invoke();
        ApplyWallpaper();
    }

    void OnDisplayChanged(object? s, EventArgs e) => ui.BeginInvoke(() => { displayTimer.Stop(); displayTimer.Start(); });

    /// <summary>Resumo do que aparece no mural; se não mudou, não precisa redesenhar.</summary>
    static string Signature(IEnumerable<Game> games) => string.Join("|", games.Select(g =>
        $"{g.Id};{g.DisplayName};{g.CoverPath};{g.Installing};{(g.Progress is { } p ? (int)(p * 100) : -1)};{g.LastPlayed:O}"));

    string lastSignature = "";
    bool refreshAgain;

    /// <param name="userAsked">Clique em "Atualizar jogos": tenta de novo as capas que faltam e sempre redesenha.</param>
    public async Task RefreshAsync(bool userAsked)
    {
        if (loading) { refreshAgain = true; return; }
        loading = true;
        try
        {
            do
            {
                refreshAgain = false;
                var progress = new Progress<string>(m => Status?.Invoke(m));
                var games = await Task.Run(() => Library.LoadAsync(Config, progress, userAsked));
                var sig = Signature(games);
                Games = games;
                try { Suggestions = await Task.Run(() => GameSuggestions.Find(Config, games)); } catch { Suggestions = new(); }
                WatchLibraries();
                if (sig != lastSignature || userAsked)
                {
                    lastSignature = sig;
                    GamesChanged?.Invoke();
                    ApplyWallpaper();
                }
                else Status?.Invoke(L.GamesFound(games.Count));
                userAsked = false;
            } while (refreshAgain);
        }
        finally { loading = false; }
    }

    bool applying, applyAgain;

    /// <summary>Redesenha o mural em segundo plano (a interface não trava). Pedidos durante o desenho viram um só.</summary>
    public async void ApplyWallpaper()
    {
        if (applying) { applyAgain = true; return; }
        applying = true;
        try
        {
            do
            {
                applyAgain = false;
                clicks.DoubleClick = Config.DoubleClickToLaunch;
                var visible = Library.Visible(Config, Games);
                // Mural vivo (nítido, com animação e abas) por cima do papel de parede.
                try { await live.UpdateAsync(Config, visible, Cache); Log.Write($"Mural vivo ativo={live.Active}"); }
                catch (Exception ex) { Log.Write("Erro no mural vivo: " + ex); live.Reset(); }
                // Imagem de reserva: aparece quando o programa está fechado.
                var (cards, gears) = await Task.Run(() => Wallpaper.Apply(Config, visible, Cache));
                staticCards = cards;
                staticGears = gears;
                Config.Save(); // pode ter guardado o papel de parede original de algum monitor
            } while (applyAgain);
            Status?.Invoke(L.T("Papel de parede atualizado."));
        }
        catch (Exception ex) { Status?.Invoke(L.T("Erro ao aplicar: ") + ex.Message); }
        finally { applying = false; }
    }

    object? HitTest(Point p)
    {
        if (live.Active) return live.HitTest(p);
        if (staticGears.Any(r => r.Contains(p))) return "gear";
        return staticCards.FirstOrDefault(c => c.Bounds.Contains(p));
    }

    void Activate(object target)
    {
        switch (target)
        {
            case CardHit c: Launcher.Launch(c.Game, Config); break;
            case TabHit t when t.Key != Config.ActiveTab:
                Config.ActiveTab = t.Key;
                Config.Save();
                ApplyWallpaper();
                SettingsChanged?.Invoke();
                break;
            case "gear": OpenSettings(); break;
        }
    }

    /// <summary>Algo mudou fora da janela de configurações (ex.: aba trocada no mural).</summary>
    public event Action? SettingsChanged;

    // ---------- vigia as lojas e pastas: jogo novo, removido ou baixando atualiza sozinho ----------

    readonly List<FileSystemWatcher> watchers = new();
    readonly System.Windows.Forms.Timer watchTimer = new() { Interval = 4000 };
    string watchedKey = "";

    void WatchLibraries()
    {
        var targets = new List<(string dir, string filter)>();
        if (Config.UseSteam) targets.AddRange(SteamScanner.LibraryAppsDirs().Select(d => (d, "appmanifest_*.acf")));
        if (Config.UseEpic && Directory.Exists(EpicScanner.NewLauncherDir)) targets.Add((EpicScanner.NewLauncherDir, "installations.jsonl"));
        targets.AddRange(Config.GameFolders.Where(Directory.Exists).Select(d => (d, "*")));

        var key = string.Join("|", targets);
        if (key == watchedKey) return;
        watchedKey = key;

        foreach (var w in watchers) w.Dispose();
        watchers.Clear();
        if (watchTimer.Tag == null)
        {
            watchTimer.Tag = true;
            watchTimer.Tick += async (_, _) => { watchTimer.Stop(); await RefreshAsync(false); };
        }
        foreach (var (dir, filter) in targets)
        {
            try
            {
                var w = new FileSystemWatcher(dir, filter)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    IncludeSubdirectories = false,
                };
                FileSystemEventHandler h = (_, _) => ui.BeginInvoke(() => { watchTimer.Stop(); watchTimer.Start(); });
                w.Changed += h; w.Created += h; w.Deleted += h;
                w.Renamed += (_, _) => h(null!, null!);
                w.EnableRaisingEvents = true;
                watchers.Add(w);
            }
            catch { }
        }
    }

    void OpenSettings()
    {
        if (form == null || form.IsDisposed)
        {
            form = new SettingsForm(this);
            form.FormClosed += (_, _) => form = null;
            form.Show();
        }
        if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
        form.Activate();
    }

    protected override void ExitThreadCore()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        foreach (var w in watchers) w.Dispose();
        clicks.Dispose();
        taskbarWatcher.Dispose();
        live.Dispose();
        tray.Visible = false;
        tray.Dispose();
        form?.Close();
        Cache.Dispose();
        base.ExitThreadCore();
    }
}
