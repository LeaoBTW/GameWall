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

    public async Task RefreshAsync(bool retryMissingCovers)
    {
        if (loading) return;
        loading = true;
        try
        {
            var progress = new Progress<string>(m => Status?.Invoke(m));
            Games = await Task.Run(() => Library.LoadAsync(Config, progress, retryMissingCovers));
            GamesChanged?.Invoke();
            ApplyWallpaper();
        }
        finally { loading = false; }
    }

    public void ApplyWallpaper()
    {
        try
        {
            clicks.DoubleClick = Config.DoubleClickToLaunch;
            var (cards, gears) = Wallpaper.Apply(Config, Library.Visible(Config, Games), Cache);
            clicks.SetTargets(cards, gears);
            Status?.Invoke("Papel de parede atualizado.");
        }
        catch (Exception ex) { Status?.Invoke("Erro ao aplicar: " + ex.Message); }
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
        clicks.Dispose();
        tray.Visible = false;
        tray.Dispose();
        form?.Close();
        Cache.Dispose();
        base.ExitThreadCore();
    }
}
