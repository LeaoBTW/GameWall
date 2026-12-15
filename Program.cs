namespace GameWall;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        var preview = args.Length >= 2 && args[0] == "--preview";
        Migration.Run(touchStartup: !preview); // nome antigo "Mural de Jogos" → GameWall

        // Modo de teste: gera só a imagem do monitor principal, sem mexer no papel de parede.
        if (preview)
        {
            Preview(args[1], args.Skip(2).ToArray());
            return;
        }

        using var mutex = new Mutex(true, "GameWall.Instancia", out var first);
        using var openSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "GameWall.AbrirConfig");
        if (!first)
        {
            openSignal.Set(); // já está rodando: só abre as configurações dele
            return;
        }

        var openSettings = !AppConfig.Exists || args.Contains("--settings");
        Application.Run(new TrayApp(openSignal, openSettings));
    }

    /// <summary>
    /// --preview saida.png [--theme Steam] [--card Xbox] [--stores] [--completo] [--hide "Nome"]... [pastas...]
    /// Nada disso é salvo: serve para testes e para as imagens de demonstração do README.
    /// </summary>
    static void Preview(string outPng, string[] rest)
    {
        var cfg = AppConfig.Load();
        var hide = new List<string>();
        var completo = false;
        for (var i = 0; i < rest.Length; i++)
        {
            switch (rest[i])
            {
                case "--theme" when i + 1 < rest.Length && Enum.TryParse<Theme>(rest[i + 1], out var t): cfg.ApplyTheme(t); i++; break;
                case "--card" when i + 1 < rest.Length && Enum.TryParse<CardStyle>(rest[i + 1], out var c): cfg.CardStyle = c; i++; break;
                case "--stores": cfg.GameFolders.Clear(); cfg.SingleGames.Clear(); break; // só Steam, Epic e Xbox
                case "--completo": completo = true; break;
                case "--hide" when i + 1 < rest.Length: hide.Add(rest[++i]); break;
                default: cfg.GameFolders.Add(rest[i]); break;
            }
        }
        cfg.BackgroundImage = null;
        var games = Library.LoadAsync(cfg, null, true).GetAwaiter().GetResult();
        foreach (var g in games.Where(g => hide.Contains(g.DisplayName, StringComparer.OrdinalIgnoreCase))) cfg.Hidden.Add(g.Id);
        var visible = Library.Visible(cfg, games);
        if (completo)
        {
            // pastas de exemplo para mostrar as abas
            cfg.Style = WallStyle.Completo;
            cfg.Collections = new()
            {
                new GameCollection { Name = "Favoritos", Games = visible.Take(9).Select(g => g.Id).ToList() },
                new GameCollection { Name = "Com amigos", Games = visible.Skip(3).Take(7).Select(g => g.Id).ToList() },
                new GameCollection { Name = "Para terminar", Games = visible.Skip(12).Take(5).Select(g => g.Id).ToList() },
            };
            cfg.AllTabIndex = 0;
            cfg.ActiveTab = "";
        }
        var screen = Screen.PrimaryScreen!;
        var work = new Rectangle(screen.WorkingArea.X - screen.Bounds.X, screen.WorkingArea.Y - screen.Bounds.Y,
                                 screen.WorkingArea.Width, screen.WorkingArea.Height);
        using var cache = new CoverCache();
        var r = Renderer.Render(visible, cfg, screen.Bounds.Size, work, cache);
        r.Image.Save(outPng, System.Drawing.Imaging.ImageFormat.Png);
        File.WriteAllLines(Path.ChangeExtension(outPng, ".txt"),
            new[] { $"tela {screen.Bounds.Size}, {r.Cards.Count} de {r.Total} na tela" }
            .Concat(visible.Select(g => $"{g.Source,-8} {g.CoverKind,-8} {g.DisplayName} | abre: {(g.LaunchTarget != null ? g.LaunchTarget + " " + g.LaunchArgs : g.SteamAppId ?? g.EpicLaunchUri ?? g.XboxAppId ?? g.ExePath ?? Launcher.FindExe(g.InstallDir))} | {g.InstallDir}"))
            .Concat(GameSuggestions.Find(cfg, games).Select(s => $"SUGESTÃO {s.Name} | {s.Exe}")));
    }
}
