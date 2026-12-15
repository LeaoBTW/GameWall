using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace GameWall;

/// <summary>Um só ambiente do WebView2 para o programa todo (mural e configurações).</summary>
static class AppWebView
{
    static Task<CoreWebView2Environment>? env;
    // O mural fica atrás da janela (transparente) da área de trabalho; sem isto o Chromium acha que está
    // coberto e para de atualizar a imagem (a animação não aparece).
    public static Task<CoreWebView2Environment> Environment =>
        env ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.DataDir, "webview"),
            new CoreWebView2EnvironmentOptions("--disable-features=CalculateNativeWinOcclusion --disable-backgrounding-occluded-windows"));
}

/// <summary>Coloca uma janela na camada do papel de parede: atrás dos ícones da área de trabalho.</summary>
static class DesktopHost
{
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string? cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? name);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr l);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref POINT p);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int idx);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int idx, IntPtr v);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);

    const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    const long WS_CHILD = 0x40000000, WS_POPUP = 0x80000000, WS_CLIPSIBLINGS = 0x04000000;
    const long WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOMOVE = 0x2, SWP_NOSIZE = 0x1;
    static readonly IntPtr HWND_BOTTOM = new(1);

    /// <summary>Ícones da área de trabalho escondidos (botão direito › Exibir › Mostrar ícones)?</summary>
    public static bool IconsHidden =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideIcons", 0) is int v && v != 0;

    /// <summary>
    /// Sem ícones na área de trabalho, o mural é uma janela comum que fica sempre embaixo de todas as outras.
    /// (Em algumas versões do Windows 11, a camada atrás dos ícones não é desenhada quando eles estão escondidos.)
    /// </summary>
    public static bool AttachBottom(IntPtr hwnd, Rectangle screenBounds)
    {
        var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)ex);
        SetWindowPos(hwnd, HWND_BOTTOM, screenBounds.X, screenBounds.Y, screenBounds.Width, screenBounds.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        ShowWindow(hwnd, 4 /*SW_SHOWNOACTIVATE*/);
        Log.Write($"AttachBottom hwnd={hwnd} {screenBounds}");
        return true;
    }

    /// <summary>Encaixa a janela no papel de parede, na posição do monitor. Falso se o Windows não permitir.</summary>
    public static bool Attach(IntPtr hwnd, Rectangle screenBounds)
    {
        var progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return false;

        var defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        var raised = defView != IntPtr.Zero;
        // Pede ao Explorer a camada WorkerW (uma vez só: pedir de novo com outros valores desfaz a camada).
        if (!raised || FindWindowEx(progman, IntPtr.Zero, "WorkerW", null) == IntPtr.Zero)
            SendMessageTimeout(progman, 0x052C, 0xD, 1, 0, 1000, out _);

        var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        IntPtr parent, insertAfter;
        if (raised)
        {
            // Windows 11 24H2 em diante: ícones (DefView) e papel de parede (WorkerW) são filhos do Progman.
            // A janela fica entre os dois; precisa ser "layered" e o conteúdo precisa vir do DirectX (WebView2).
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_LAYERED));
            SetLayeredWindowAttributes(hwnd, 0, 255, 2 /*LWA_ALPHA*/);
            parent = progman;
            insertAfter = defView;
        }
        else
        {
            // Windows 10 e 11 antigos: o WorkerW que vem depois do que tem os ícones.
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)ex);
            var worker = IntPtr.Zero;
            EnumWindows((h, _) =>
            {
                if (FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                    worker = FindWindowEx(IntPtr.Zero, h, "WorkerW", null);
                return worker == IntPtr.Zero;
            }, IntPtr.Zero);
            if (worker == IntPtr.Zero) return false;
            parent = worker;
            insertAfter = IntPtr.Zero;
        }

        var style = (long)GetWindowLongPtr(hwnd, GWL_STYLE);
        SetWindowLongPtr(hwnd, GWL_STYLE, (IntPtr)((style & ~WS_POPUP) | WS_CHILD | WS_CLIPSIBLINGS));
        SetParent(hwnd, parent);
        if (GetParent(hwnd) != parent) { Log.Write($"Attach falhou: pai={GetParent(hwnd)} esperado={parent}"); return false; }

        var p = new POINT { X = screenBounds.X, Y = screenBounds.Y };
        ScreenToClient(parent, ref p);
        SetWindowPos(hwnd, insertAfter, p.X, p.Y, screenBounds.Width, screenBounds.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        if (raised)
        {
            // O papel de parede do sistema fica sempre por último.
            var worker = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            if (worker != IntPtr.Zero) SetWindowPos(worker, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        ShowWindow(hwnd, 5 /*SW_SHOW*/);
        Log.Write($"Attach hwnd={hwnd} pai={parent} raised={raised} pos=({p.X},{p.Y}) {screenBounds.Size}");
        return true;
    }
}

/// <summary>Mural vivo de um monitor: um WebView2 mostra o fundo e as capas; o mouse em cima faz a capa subir.</summary>
sealed class WallWindow : Form
{
    const string Host = "https://mural.wall/";
    static readonly bool Debug = System.Environment.GetEnvironmentVariable("MURAL_DEBUG") == "1";

    public Rectangle ScreenBounds { get; }
    public Rectangle Work { get; }
    public bool Primary { get; }
    public bool Attached { get; private set; }

    readonly WebView2 web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Black };
    CoreWebView2? core;
    bool pageReady;

    WallLayout? layout;
    byte[] bgPng = Array.Empty<byte>();
    List<byte[]> cardPngs = new();
    int version;
    int hovered = -1;
    Theme theme;
    CardStyle card;
    int opacity = 100;

    public WallWindow(Screen screen)
    {
        ScreenBounds = screen.Bounds;
        var wa = screen.WorkingArea;
        Work = new Rectangle(wa.X - ScreenBounds.X, wa.Y - ScreenBounds.Y, wa.Width, wa.Height);
        Primary = screen.Primary;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Bounds = ScreenBounds;
        BackColor = Color.Black;
        Controls.Add(web);
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>Modo "embaixo de tudo" (ícones escondidos) em vez da camada atrás dos ícones.</summary>
    public bool BottomMode { get; } = DesktopHost.IconsHidden;

    const int WM_WINDOWPOSCHANGING = 0x46, WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
    [StructLayout(LayoutKind.Sequential)]
    struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }

    protected override void WndProc(ref Message m)
    {
        if (BottomMode && Attached)
        {
            if (m.Msg == WM_MOUSEACTIVATE) { m.Result = MA_NOACTIVATE; return; } // clicar não traz para frente
            if (m.Msg == WM_WINDOWPOSCHANGING)
            {
                // sempre a última janela da pilha, atrás de todos os programas
                var wp = Marshal.PtrToStructure<WINDOWPOS>(m.LParam);
                wp.hwndInsertAfter = new IntPtr(1);
                wp.flags &= ~0x0004u; // tira SWP_NOZORDER
                Marshal.StructureToPtr(wp, m.LParam, false);
            }
        }
        base.WndProc(ref m);
    }

    public async Task<bool> AttachAsync()
    {
        _ = Handle;
        Attached = BottomMode ? DesktopHost.AttachBottom(Handle, ScreenBounds) : DesktopHost.Attach(Handle, ScreenBounds);
        if (!Attached) return false;
        // O WebView2 só desenha se o formulário estiver "visível" para o WinForms.
        Show();
        Bounds = BottomMode ? ScreenBounds : Bounds;
        try
        {
            await web.EnsureCoreWebView2Async(await AppWebView.Environment);
        }
        catch (Exception ex)
        {
            Log.Write("WebView2 do mural falhou: " + ex.Message);
            Attached = false;
            return false;
        }
        core = web.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.AddWebResourceRequestedFilter(Host + "*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += OnResource;
        core.WebMessageReceived += (_, e) =>
        {
            if (e.WebMessageAsJson.Contains("\"ready\"")) { pageReady = true; PostContent(); }
        };
        core.Navigate(Host + "wall.html");
        return true;
    }

    void OnResource(object? s, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var path = new Uri(e.Request.Uri).AbsolutePath;
        byte[]? body = null;
        var type = "image/png";
        if (path == "/wall.html")
        {
            using var rs = typeof(WallWindow).Assembly.GetManifestResourceStream("wall.html")!;
            using var ms = new MemoryStream();
            rs.CopyTo(ms);
            body = ms.ToArray();
            type = "text/html; charset=utf-8";
        }
        else if (path == "/fundo.png") body = bgPng;
        else if (path.StartsWith("/capa/") && int.TryParse(path[6..], out var i) && i >= 0 && i < cardPngs.Count) body = cardPngs[i];

        e.Response = body == null
            ? core!.Environment.CreateWebResourceResponse(null, 404, "Not Found", "")
            : core!.Environment.CreateWebResourceResponse(new MemoryStream(body), 200, "OK", $"Content-Type: {type}\nCache-Control: no-store");
    }

    /// <summary>Troca o conteúdo (já desenhado e codificado em segundo plano).</summary>
    public void SetContent(WallLayout newLayout, byte[] background, List<byte[]> cards, Theme newTheme, CardStyle newCard, int newOpacity)
    {
        var old = layout;
        layout = newLayout;
        bgPng = background;
        cardPngs = cards;
        theme = newTheme;
        card = newCard;
        opacity = newOpacity;
        hovered = -1;
        version++;
        old?.Dispose();
        PostContent();
    }

    void PostContent()
    {
        if (!pageReady || core == null || layout == null) return;
        var spec = CardSpec.Of(card);
        float radius(int w) => Math.Max(1.5f, w * spec.Radius);
        var msg = new
        {
            type = "content",
            bg = $"{Host}fundo.png?v={version}",
            scale = layout.Scale,
            debug = Debug,
            theme = theme.ToString(),
            card = card.ToString(),
            opacity = Math.Clamp(opacity, 10, 100) / 100.0,
            cards = layout.Cards.Select((c, i) => new
            {
                x = c.Bounds.X, y = c.Bounds.Y, w = c.Bounds.Width, h = c.Bounds.Height,
                ch = Renderer.CoverHeight(c.Bounds.Width), rad = radius(c.Bounds.Width),
                src = $"{Host}capa/{i}?v={version}",
            }),
        };
        core.PostWebMessageAsJson(JsonSerializer.Serialize(msg));
        Log.Write($"Mural {Handle}: {layout.Cards.Count} capas enviadas");
    }

    public WallLayout? Layout => layout;

    Point ToClient(Point screen) => new(screen.X - ScreenBounds.X, screen.Y - ScreenBounds.Y);

    public object? HitTest(Point screen)
    {
        if (layout == null || !ScreenBounds.Contains(screen)) return null;
        var p = ToClient(screen);
        if (layout.Gear is { } gr && gr.Contains(p)) return "gear";
        foreach (var t in layout.Tabs) if (t.Bounds.Contains(p)) return t;
        foreach (var c in layout.Cards) if (c.Bounds.Contains(p)) return c;
        return null;
    }

    /// <summary>Mouse em cima (ou null quando saiu da área de trabalho).</summary>
    public void SetHover(Point? screen)
    {
        var now = -1;
        if (screen is { } s && layout != null && ScreenBounds.Contains(s))
        {
            var p = ToClient(s);
            now = layout.Cards.FindIndex(c => c.Bounds.Contains(p));
        }
        if (now == hovered) return;
        hovered = now;
        if (pageReady && core != null) core.PostWebMessageAsJson($"{{\"type\":\"hover\",\"index\":{now}}}");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            layout?.Dispose();
            layout = null;
        }
        base.Dispose(disposing);
    }
}

/// <summary>Os murais vivos de todos os monitores.</summary>
sealed class LiveWall : IDisposable
{
    readonly List<WallWindow> windows = new();
    readonly Dictionary<string, byte[]> cardCache = new(); // capas prontas (PNG), reaproveitadas entre atualizações
    bool creating;
    public bool Active => windows.Count > 0 && windows.All(w => w.Attached && !w.IsDisposed);

    static string CardKey(Game g, Size s, AppConfig cfg) =>
        $"{g.Id}|{s.Width}x{s.Height}|{g.CoverPath}|{g.DisplayName}|{g.Installing}|{(g.Progress is { } p ? (int)(p * 100) : -1)}|{cfg.LabelColor}|{cfg.TextColor}|{cfg.ShowNames}|{cfg.Theme}|{cfg.CardStyle}|{L.Lang}";

    async Task EnsureWindowsAsync(AppConfig cfg)
    {
        var screens = Screen.AllScreens.Where(cfg.MonitorEnabled).ToArray();
        var bottom = DesktopHost.IconsHidden;
        var same = windows.Count == screens.Length && windows.All(w => !w.IsDisposed && w.Attached && w.BottomMode == bottom && screens.Any(s => s.Bounds == w.ScreenBounds && s.WorkingArea.Size == w.Work.Size));
        if (same || creating) return;
        creating = true;
        try
        {
            Reset();
            foreach (var s in screens)
            {
                var w = new WallWindow(s);
                if (!await w.AttachAsync()) { w.Dispose(); continue; }
                windows.Add(w);
            }
        }
        finally { creating = false; }
    }

    public void Reset()
    {
        foreach (var w in windows) w.Dispose();
        windows.Clear();
    }

    static byte[] Png(Bitmap b)
    {
        using var ms = new MemoryStream();
        b.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    /// <summary>Redesenha tudo. O trabalho pesado roda em segundo plano.</summary>
    public async Task UpdateAsync(AppConfig cfg, IReadOnlyList<Game> visible, CoverCache cache)
    {
        await EnsureWindowsAsync(cfg);
        if (windows.Count == 0) return;

        // A engrenagem vai no monitor principal; se ele estiver sem mural, no primeiro que tiver.
        var gearWindow = windows.FirstOrDefault(w => w.Primary) ?? windows[0];
        var jobs = windows.Select(w => (w, bounds: w.ScreenBounds, work: w.Work, primary: w == gearWindow)).ToList();
        var tab = cfg.ActiveTab;
        var results = await Task.Run(() =>
        {
            var list = new List<(WallWindow w, WallLayout layout, byte[] bg, List<byte[]> cards)>();
            var used = new HashSet<string>();
            foreach (var (w, bounds, work, primary) in jobs)
            {
                var layout = Renderer.BuildLayout(visible, cfg, bounds.Size, work, cache, primary, tab);
                var bg = Png(layout.Background);
                var pngs = new List<byte[]>();
                foreach (var c in layout.Cards)
                {
                    var key = CardKey(c.Game, c.Bounds.Size, cfg);
                    used.Add(key);
                    byte[]? png;
                    lock (cardCache) cardCache.TryGetValue(key, out png);
                    if (png == null)
                    {
                        using var bmp = Renderer.CardBitmap(c.Game, c.Bounds.Size, cfg, cache);
                        png = Png(bmp);
                        lock (cardCache) cardCache[key] = png;
                    }
                    pngs.Add(png);
                }
                list.Add((w, layout, bg, pngs));
            }
            return (list, used);
        });

        foreach (var (w, layout, bg, cards) in results.list)
            if (!w.IsDisposed) w.SetContent(layout, bg, cards, cfg.Theme, cfg.CardStyle, cfg.IconOpacity); else layout.Dispose();

        lock (cardCache)
            foreach (var k in cardCache.Keys.Where(k => !results.used.Contains(k)).ToList())
                cardCache.Remove(k);
    }

    public object? HitTest(Point screen)
    {
        foreach (var w in windows)
            if (!w.IsDisposed && w.HitTest(screen) is { } hit) return hit;
        return null;
    }

    public void Hover(Point? screen)
    {
        foreach (var w in windows) if (!w.IsDisposed) w.SetHover(screen);
    }

    [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent, IntPtr child);

    public bool IsOwnWindow(IntPtr h) => windows.Any(w => !w.IsDisposed && w.IsHandleCreated && (w.Handle == h || IsChild(w.Handle, h)));

    public void Dispose()
    {
        Reset();
        lock (cardCache) cardCache.Clear();
    }
}
