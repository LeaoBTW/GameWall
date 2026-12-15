using Microsoft.Win32;

namespace GameWall;

/// <summary>Fica no canto do relógio: mantém o mural atualizado e abre os jogos quando você clica nas capas.</summary>
public sealed class TrayApp : ApplicationContext
{
    public AppConfig Config { get; } = AppConfig.Load();
    public List<Game> Games { get; private set; } = new();
    public CoverCache Cache { get; } = new();
    public event Action<string>? Status;
    public event Action? GamesChanged;

    readonly Control ui = new();
    readonly NotifyIcon tray;
    readonly DesktopClicks clicks;
    readonly System.Windows.Forms.Timer displayTimer = new() { Interval = 1500 };
    SettingsForm? form;
    bool loading;

    public TrayApp(EventWaitHandle openSignal, bool openSettings)
    {
        _ = ui.Handle; // cria a janela invisível usada para voltar à thread da interface

        var menu = new ContextMenuStrip();
        menu.Items.Add("Configurações", null, (_, _) => OpenSettings());
        menu.Items.Add("Atualizar jogos", null, async (_, _) => await RefreshAsync(true));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => ExitThread());

        tray = new NotifyIcon
        {
            Icon = AppIcon.Small,
            Text = "Mural de Jogos",
            ContextMenuStrip = menu,
            Visible = true,
        };
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenSettings(); };

        clicks = new DesktopClicks(ui, g => Launcher.Launch(g, Config)) { DoubleClick = Config.DoubleClickToLaunch, OpenSettings = OpenSettings };
        clicks.Start();

        // Resolução ou monitores mudaram: refaz o mural.
        displayTimer.Tick += (_, _) => { displayTimer.Stop(); ApplyWallpaper(); };
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;

        ThreadPool.RegisterWaitForSingleObject(openSignal, (_, _) => ui.BeginInvoke(OpenSettings), null, -1, false);

        if (openSettings) OpenSettings();
        _ = RefreshAsync(false);
    }

    void OnDisplayChanged(object? s, EventArgs e) => ui.BeginInvoke(() => { displayTimer.Stop(); displayTimer.Start(); });

    /// <summary>Resumo do que aparece no mural; se não mudou, não precisa redesenhar.</summary>
    static string Signature(IEnumerable<Game> games) => string.Join("|", games.Select(g =>
        $"{g.Id};{g.DisplayName};{g.CoverPath};{g.Installing};{(g.Progress is { } p ? (int)(p * 20) : -1)};{g.LastPlayed:O}"));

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
                WatchLibraries();
                if (sig != lastSignature || userAsked)
                {
                    lastSignature = sig;
                    GamesChanged?.Invoke();
                    ApplyWallpaper();
                }
                else Status?.Invoke($"{games.Count} jogos encontrados.");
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
                var (cards, gears) = await Task.Run(() => Wallpaper.Apply(Config, visible, Cache));
                clicks.SetTargets(cards, gears);
            } while (applyAgain);
            Status?.Invoke("Papel de parede atualizado.");
        }
        catch (Exception ex) { Status?.Invoke("Erro ao aplicar: " + ex.Message); }
        finally { applying = false; }
    }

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
        tray.Visible = false;
        tray.Dispose();
        form?.Close();
        Cache.Dispose();
        base.ExitThreadCore();
    }
}
