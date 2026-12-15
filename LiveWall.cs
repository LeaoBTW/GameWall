using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace GameWall;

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
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref POINT p);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int idx);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int idx, IntPtr v);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);

    const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    const long WS_CHILD = 0x40000000, WS_POPUP = 0x80000000, WS_CLIPSIBLINGS = 0x04000000;
    const long WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;

    /// <summary>Encaixa a janela no papel de parede, na posição do monitor. Falso se o Windows não permitir.</summary>
    public static bool Attach(IntPtr hwnd, Rectangle screenBounds)
    {
        var progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return false;
        // Pede ao Explorer para criar a camada WorkerW (atrás dos ícones).
        SendMessageTimeout(progman, 0x052C, 0xD, 1, 0, 1000, out _);

        var style = (long)GetWindowLongPtr(hwnd, GWL_STYLE);
        SetWindowLongPtr(hwnd, GWL_STYLE, (IntPtr)((style & ~WS_POPUP) | WS_CHILD | WS_CLIPSIBLINGS));
        var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));

        IntPtr parent, insertAfter;
        var defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView != IntPtr.Zero)
        {
            // Windows 11 24H2 em diante: ícones (DefView) e papel de parede (WorkerW) são filhos do Progman.
            // A janela fica entre os dois. Precisa ser "layered" para aparecer nessa camada.
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)((long)GetWindowLongPtr(hwnd, GWL_EXSTYLE) | WS_EX_LAYERED));
            SetLayeredWindowAttributes(hwnd, 0, 255, 2 /*LWA_ALPHA*/);
            parent = progman;
            insertAfter = defView; // logo abaixo dos ícones
        }
        else
        {
            // Windows 10 e 11 antigos: o WorkerW que vem depois do que tem os ícones.
            var worker = IntPtr.Zero;
            EnumWindows((h, _) =>
            {
                if (FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                    worker = FindWindowEx(IntPtr.Zero, h, "WorkerW", null);
                return worker == IntPtr.Zero;
            }, IntPtr.Zero);
            if (worker == IntPtr.Zero) return false;
            parent = worker;
            insertAfter = IntPtr.Zero; // HWND_TOP dentro do WorkerW
        }

        if (SetParent(hwnd, parent) == IntPtr.Zero && Marshal.GetLastWin32Error() != 0) { }
        var p = new POINT { X = screenBounds.X, Y = screenBounds.Y };
        ScreenToClient(parent, ref p);
        SetWindowPos(hwnd, insertAfter, p.X, p.Y, screenBounds.Width, screenBounds.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        ShowWindow(hwnd, 8 /*SW_SHOWNA*/);
        return true;
    }
}

/// <summary>Mural vivo de um monitor: desenha o fundo e as capas, e anima a capa sob o mouse.</summary>
sealed class WallWindow : Form
{
    public Rectangle ScreenBounds { get; }
    public Rectangle Work { get; }
    public bool Primary { get; }
    public bool Attached { get; private set; }

    WallLayout? layout;
    Dictionary<CardHit, Bitmap> cardBitmaps = new();
    readonly Dictionary<CardHit, float> anim = new();
    CardHit? hovered;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 15 };
    readonly Stopwatch clock = Stopwatch.StartNew();
    long lastTick;
    const float AnimMs = 140;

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
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Opaque, true);
        timer.Tick += (_, _) => Animate();
    }

    protected override bool ShowWithoutActivation => true;

    public bool AttachToDesktop()
    {
        _ = Handle;
        Attached = DesktopHost.Attach(Handle, ScreenBounds);
        return Attached;
    }

    /// <summary>Troca o conteúdo (já desenhado em segundo plano).</summary>
    public void SetContent(WallLayout newLayout, Dictionary<CardHit, Bitmap> bitmaps)
    {
        var old = layout;
        layout = newLayout;
        cardBitmaps = bitmaps;
        anim.Clear();
        hovered = null;
        old?.Dispose();
        Invalidate();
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
        CardHit? now = null;
        if (screen is { } s && layout != null && ScreenBounds.Contains(s))
        {
            var p = ToClient(s);
            now = layout.Cards.FirstOrDefault(c => c.Bounds.Contains(p));
        }
        if (now == hovered) return;
        hovered = now;
        if (now != null && !anim.ContainsKey(now)) anim[now] = 0;
        if (!timer.Enabled) { lastTick = clock.ElapsedMilliseconds; timer.Start(); }
    }

    void Animate()
    {
        var nowMs = clock.ElapsedMilliseconds;
        var step = (nowMs - lastTick) / AnimMs;
        lastTick = nowMs;
        foreach (var c in anim.Keys.ToList())
        {
            var target = c == hovered ? 1f : 0f;
            var v = anim[c];
            var nv = target > v ? Math.Min(1, v + step) : Math.Max(0, v - step);
            if (nv != v) InvalidateCard(c);
            if (nv <= 0 && target == 0) anim.Remove(c); else anim[c] = nv;
        }
        if (anim.Count == 0 || anim.All(kv => kv.Value == (kv.Key == hovered ? 1f : 0f))) timer.Stop();
    }

    void InvalidateCard(CardHit c)
    {
        var m = Renderer.HoverMargin(c.Bounds, layout?.Scale ?? 1);
        var r = c.Bounds;
        r.Inflate(m, m);
        Invalidate(r);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var clip = e.ClipRectangle;
        if (layout == null) { g.Clear(Color.Black); return; }

        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(layout.Background, clip, clip, GraphicsUnit.Pixel);
        g.CompositingMode = CompositingMode.SourceOver;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        // Primeiro as capas paradas; as que estão levantadas por cima.
        foreach (var c in layout.Cards)
        {
            if (anim.ContainsKey(c)) continue;
            var m = Renderer.HoverMargin(c.Bounds, layout.Scale);
            var r = c.Bounds; r.Inflate(m, m);
            if (!r.IntersectsWith(clip) || !cardBitmaps.TryGetValue(c, out var bmp)) continue;
            Renderer.DrawCard(g, bmp, c.Bounds, 0, layout.Scale);
        }
        foreach (var (c, t) in anim.OrderBy(kv => kv.Value))
            if (cardBitmaps.TryGetValue(c, out var bmp))
                Renderer.DrawCard(g, bmp, c.Bounds, t, layout.Scale);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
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
    readonly Dictionary<string, Bitmap> cardCache = new(); // capas prontas, reaproveitadas entre atualizações
    public bool Active => windows.Count > 0 && windows.All(w => w.Attached && !w.IsDisposed);

    static string CardKey(Game g, Size s, AppConfig cfg) =>
        $"{g.Id}|{s.Width}x{s.Height}|{g.CoverPath}|{g.DisplayName}|{g.Installing}|{(g.Progress is { } p ? (int)(p * 100) : -1)}|{cfg.LabelColor}|{cfg.TextColor}|{cfg.ShowNames}";

    void EnsureWindows()
    {
        var screens = Screen.AllScreens;
        var same = windows.Count == screens.Length && windows.All(w => !w.IsDisposed && w.Attached && screens.Any(s => s.Bounds == w.ScreenBounds && s.WorkingArea.Size == w.Work.Size));
        if (same) return;
        foreach (var w in windows) w.Dispose();
        windows.Clear();
        foreach (var s in screens)
        {
            var w = new WallWindow(s);
            if (!w.AttachToDesktop()) { w.Dispose(); continue; }
            windows.Add(w);
        }
    }

    public void Reset()
    {
        foreach (var w in windows) w.Dispose();
        windows.Clear();
    }

    /// <summary>Redesenha tudo. O trabalho pesado roda em segundo plano.</summary>
    public async Task UpdateAsync(AppConfig cfg, IReadOnlyList<Game> visible, CoverCache cache)
    {
        EnsureWindows();
        if (windows.Count == 0) return;

        var jobs = windows.Select(w => (w, bounds: w.ScreenBounds, work: w.Work, primary: w.Primary)).ToList();
        var tab = cfg.ActiveTab;
        var results = await Task.Run(() =>
        {
            var list = new List<(WallWindow w, WallLayout layout, Dictionary<CardHit, Bitmap> bmps)>();
            var used = new HashSet<string>();
            foreach (var (w, bounds, work, primary) in jobs)
            {
                var layout = Renderer.BuildLayout(visible, cfg, bounds.Size, work, cache, primary, tab);
                var bmps = new Dictionary<CardHit, Bitmap>();
                foreach (var c in layout.Cards)
                {
                    var key = CardKey(c.Game, c.Bounds.Size, cfg);
                    used.Add(key);
                    Bitmap? bmp;
                    lock (cardCache)
                        if (!cardCache.TryGetValue(key, out bmp)) bmp = null;
                    if (bmp == null)
                    {
                        bmp = Renderer.CardBitmap(c.Game, c.Bounds.Size, cfg, cache);
                        lock (cardCache) cardCache[key] = bmp;
                    }
                    bmps[c] = bmp;
                }
                list.Add((w, layout, bmps));
            }
            return (list, used);
        });

        foreach (var (w, layout, bmps) in results.list)
            if (!w.IsDisposed) w.SetContent(layout, bmps); else layout.Dispose();

        // Libera capas que não aparecem mais.
        lock (cardCache)
            foreach (var k in cardCache.Keys.Where(k => !results.used.Contains(k)).ToList())
            {
                cardCache[k].Dispose();
                cardCache.Remove(k);
            }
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

    public bool IsOwnWindow(IntPtr h) => windows.Any(w => !w.IsDisposed && w.IsHandleCreated && w.Handle == h);

    public void Dispose()
    {
        Reset();
        lock (cardCache)
        {
            foreach (var b in cardCache.Values) b.Dispose();
            cardCache.Clear();
        }
    }
}
