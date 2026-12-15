using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace GameWall;

/// <summary>Gera a imagem de cada monitor e define como papel de parede.</summary>
public static class Wallpaper
{
    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    enum Position { Center = 0, Tile = 1, Stretch = 2, Fit = 3, Fill = 4, Span = 5 }

    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
        uint GetMonitorDevicePathCount();
        RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId);
        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(Position position);
    }

    [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
    class DesktopWallpaperClass { }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SystemParametersInfo(uint action, uint param, string value, uint flags);

    /// <summary>Aplica o mural em todos os monitores. Devolve os cartões em coordenadas de tela, para o clique.</summary>
    public static (List<CardHit> Cards, List<Rectangle> Gears) Apply(AppConfig cfg, IReadOnlyList<Game> games, CoverCache cache)
    {
        var gears = new List<Rectangle>();
        Directory.CreateDirectory(AppPaths.Wallpapers);
        // Nome novo a cada vez: o Windows não recarrega um arquivo com o mesmo caminho.
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
        var written = new List<string>();
        var hits = new List<CardHit>();
        var usedCom = false; // funcionou o jeito por monitor (mesmo que todos estejam sem mural)

        try
        {
            var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
            dw.SetPosition(Position.Fill);
            usedCom = true;
            var n = dw.GetMonitorDevicePathCount();
            for (uint i = 0; i < n; i++)
            {
                string id; RECT r;
                try { id = dw.GetMonitorDevicePathAt(i); r = dw.GetMonitorRECT(id); } catch { continue; }
                var bounds = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                if (bounds.Width <= 0 || bounds.Height <= 0) continue; // monitor desligado

                string current = "";
                try { current = dw.GetWallpaper(id) ?? ""; } catch { }
                // nosso: da pasta atual ou da antiga (de quando o programa se chamava Mural de Jogos)
                var ours = current.StartsWith(AppPaths.Wallpapers, StringComparison.OrdinalIgnoreCase)
                    || current.Contains(@"\" + Migration.OldName + @"\papeis\", StringComparison.OrdinalIgnoreCase);
                var screen = Screen.AllScreens.FirstOrDefault(s => s.Bounds == bounds);
                if (screen != null && !cfg.MonitorEnabled(screen))
                {
                    // Monitor sem mural: devolve o papel de parede que ele tinha antes.
                    if (ours)
                    {
                        var original = cfg.OriginalWallpapers.GetValueOrDefault(id, "");
                        try { dw.SetWallpaper(id, File.Exists(original) ? original : ""); } catch { }
                    }
                    continue;
                }
                if (!ours && current != "")
                    lock (cfg) cfg.OriginalWallpapers[id] = current; // guarda o papel de parede original

                var path = RenderMonitor(cfg, games, cache, bounds, $"mural-{i}-{stamp}.bmp", hits, gears);
                dw.SetWallpaper(id, path);
                written.Add(path);
            }
        }
        catch (Exception) { /* sem IDesktopWallpaper: usa o método antigo abaixo */ }

        if (written.Count == 0 && cfg.MonitorEnabled(Screen.PrimaryScreen!) && !usedCom)
        {
            hits.Clear();
            gears.Clear();
            var screen = Screen.PrimaryScreen!;
            var path = RenderMonitor(cfg, games, cache, screen.Bounds, $"mural-{stamp}.bmp", hits, gears);
            SystemParametersInfo(0x0014 /*SPI_SETDESKWALLPAPER*/, 0, path, 0x01 | 0x02);
            written.Add(path);
        }

        foreach (var old in Directory.EnumerateFiles(AppPaths.Wallpapers, "mural-*.*"))
            if (!written.Contains(old, StringComparer.OrdinalIgnoreCase))
                try { File.Delete(old); } catch { }

        return (hits, gears);
    }

    static string RenderMonitor(AppConfig cfg, IReadOnlyList<Game> games, CoverCache cache, Rectangle bounds, string file, List<CardHit> hits, List<Rectangle> gears)
    {
        var screen = Screen.AllScreens.FirstOrDefault(s => s.Bounds == bounds);
        var wa = screen?.WorkingArea ?? bounds;
        var work = new Rectangle(wa.X - bounds.X, wa.Y - bounds.Y, wa.Width, wa.Height);

        // A engrenagem aparece só num monitor: o principal, ou o primeiro com mural se o principal estiver sem.
        var gearScreen = Screen.PrimaryScreen is { } ps && cfg.MonitorEnabled(ps) ? ps : Screen.AllScreens.FirstOrDefault(cfg.MonitorEnabled);
        var primary = gearScreen != null && gearScreen.Bounds == bounds;
        var result = Renderer.Render(games, cfg, bounds.Size, work, cache, primary);
        if (result.Gear is { } gr) gears.Add(new Rectangle(gr.X + bounds.X, gr.Y + bounds.Y, gr.Width, gr.Height));
        var path = Path.Combine(AppPaths.Wallpapers, file);
        using (result.Image) result.Image.Save(path, ImageFormat.Bmp);

        foreach (var c in result.Cards)
            hits.Add(c with { Bounds = new Rectangle(c.Bounds.X + bounds.X, c.Bounds.Y + bounds.Y, c.Bounds.Width, c.Bounds.Height) });
        return path;
    }
}
