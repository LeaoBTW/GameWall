namespace GameWall;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // Modo de teste: gera só a imagem do monitor principal, sem mexer no papel de parede.
        if (args.Length >= 2 && args[0] == "--preview")
        {
            Preview(args[1], args.Skip(2).ToArray());
            return;
        }

        using var mutex = new Mutex(true, "MuralDeJogos.Instancia", out var first);
        using var openSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "MuralDeJogos.AbrirConfig");
        if (!first)
        {
            openSignal.Set(); // já está rodando: só abre as configurações dele
            return;
        }

        var openSettings = !AppConfig.Exists || args.Contains("--settings");
        Application.Run(new TrayApp(openSignal, openSettings));
    }

    static void Preview(string outPng, string[] extraFolders)
    {
        var cfg = AppConfig.Load();
        cfg.GameFolders.AddRange(extraFolders); // só para o teste, não é salvo
        var games = Library.LoadAsync(cfg, null, true).GetAwaiter().GetResult();
        var visible = Library.Visible(cfg, games);
        var screen = Screen.PrimaryScreen!;
        var work = new Rectangle(screen.WorkingArea.X - screen.Bounds.X, screen.WorkingArea.Y - screen.Bounds.Y,
                                 screen.WorkingArea.Width, screen.WorkingArea.Height);
        using var cache = new CoverCache();
        var r = Renderer.Render(visible, cfg, screen.Bounds.Size, work, cache);
        r.Image.Save(outPng, System.Drawing.Imaging.ImageFormat.Png);
        File.WriteAllLines(Path.ChangeExtension(outPng, ".txt"),
            new[] { $"tela {screen.Bounds.Size}, {r.Cards.Count} de {r.Total} na tela" }
            .Concat(visible.Select(g => $"{g.Source,-7} {g.CoverKind,-8} {g.DisplayName} | abre: {g.SteamAppId ?? g.EpicLaunchUri ?? g.XboxAppId ?? g.ExePath ?? Launcher.FindExe(g.InstallDir)} | {g.InstallDir}")));
    }
}
