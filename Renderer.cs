using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace GameWall;

/// <summary>Guarda as capas já carregadas (reduzidas) para não reler do disco a cada desenho.</summary>
public sealed class CoverCache : IDisposable
{
    readonly Dictionary<string, Image?> items = new(StringComparer.OrdinalIgnoreCase);

    public Image? Get(string? path, int maxWidth = 400)
    {
        lock (items) return GetCore(path, maxWidth);
    }

    Image? GetCore(string? path, int maxWidth)
    {
        if (path == null) return null;
        var key = path + "|" + maxWidth;
        if (items.TryGetValue(key, out var img)) return img;
        try
        {
            using var ms = new MemoryStream(File.ReadAllBytes(path));
            using var src = Image.FromStream(ms);
            if (src.Width <= maxWidth) img = new Bitmap(src);
            else
            {
                var h = (int)Math.Round(src.Height * (maxWidth / (double)src.Width));
                var b = new Bitmap(maxWidth, Math.Max(1, h));
                using var g = Graphics.FromImage(b);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, 0, 0, b.Width, b.Height);
                img = b;
            }
        }
        catch { img = null; }
        items[key] = img;
        return img;
    }

    public void Forget(string? path)
    {
        if (path == null) return;
        lock (items) ForgetCore(path);
    }

    void ForgetCore(string path)
    {
        foreach (var k in items.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            items[k]?.Dispose();
            items.Remove(k);
        }
    }

    public void Dispose()
    {
        foreach (var i in items.Values) i?.Dispose();
        items.Clear();
    }
}


public record CardHit(Rectangle Bounds, Game Game);

/// <summary>Aba do modo completo ("Todos" ou uma pasta), desenhada no topo do mural.</summary>
public record TabHit(Rectangle Bounds, string Key, string Label, bool Active);

/// <summary>Mural montado: o fundo (com abas e engrenagem) e onde cada capa vai.</summary>
public sealed class WallLayout : IDisposable
{
    public required Bitmap Background { get; init; }
    public required List<CardHit> Cards { get; init; }
    public List<TabHit> Tabs { get; init; } = new();
    public Rectangle? Gear { get; init; }
    public int Total { get; init; }
    public float Scale { get; init; } = 1;
    public void Dispose() => Background.Dispose();
}

public sealed class RenderResult
{
    public required Bitmap Image { get; init; }
    public required List<CardHit> Cards { get; init; }
    public List<TabHit> Tabs { get; init; } = new();
    public int Total { get; init; }
    public Rectangle? Gear { get; set; }
}

public static class Renderer
{
    const float CoverRatio = 1.5f;      // capas da Steam: 600x900
    public const string AllTab = "";    // aba "Todos"

    static Color ParseColor(string? hex, Color fallback)
    {
        try { return string.IsNullOrWhiteSpace(hex) ? fallback : ColorTranslator.FromHtml(hex); }
        catch { return fallback; }
    }

    // Imagens do GDI+ não podem ser desenhadas por duas threads ao mesmo tempo: um desenho por vez.
    public static readonly object RenderLock = new();

    /// <summary>Abas do modo completo na ordem escolhida: as pastas, com "Todos" na posição definida.</summary>
    public static List<(string key, string label)> TabOrder(AppConfig cfg)
    {
        var list = cfg.Collections.Select(c => (c.Name, c.Name)).ToList();
        list.Insert(Math.Clamp(cfg.AllTabIndex, 0, list.Count), (AllTab, L.T("Todos")));
        return list;
    }

    /// <summary>Aba que o mural mostra ao abrir: a primeira da ordem.</summary>
    public static string DefaultTab(AppConfig cfg) =>
        cfg.Style == WallStyle.Completo && cfg.Collections.Count > 0 ? TabOrder(cfg)[0].key : AllTab;

    /// <summary>Jogos da aba escolhida (no modo completo); a ordem segue a lista recebida.</summary>
    public static List<Game> GamesForTab(IReadOnlyList<Game> visible, AppConfig cfg, string? tab)
    {
        if (cfg.Style != WallStyle.Completo || string.IsNullOrEmpty(tab)) return visible.ToList();
        var folder = cfg.Collections.FirstOrDefault(c => c.Name == tab);
        if (folder == null) return visible.ToList();
        var ids = folder.Games.ToHashSet();
        return visible.Where(g => ids.Contains(g.Id)).ToList();
    }

    /// <summary>Imagem pronta do mural (prévia e papel de parede de reserva).</summary>
    public static RenderResult Render(IReadOnlyList<Game> visible, AppConfig cfg, Size size, Rectangle work, CoverCache cache, bool drawGear = true, string? tab = null)
    {
        lock (RenderLock)
        {
            var layout = BuildLayoutCore(visible, cfg, size, work, cache, drawGear, tab ?? cfg.ActiveTab);
            var bmp = layout.Background;
            using (var g = Graphics.FromImage(bmp))
            {
                Quality(g);
                foreach (var c in layout.Cards)
                {
                    using var card = CardBitmapCore(c.Game, c.Bounds.Size, cfg, cache);
                    DrawCard(g, card, c.Bounds, 0, layout.Scale, cfg);
                }
            }
            return new RenderResult { Image = bmp, Cards = layout.Cards, Tabs = layout.Tabs, Total = layout.Total, Gear = layout.Gear };
        }
    }

    public static WallLayout BuildLayout(IReadOnlyList<Game> visible, AppConfig cfg, Size size, Rectangle work, CoverCache cache, bool drawGear, string? tab)
    {
        lock (RenderLock) return BuildLayoutCore(visible, cfg, size, work, cache, drawGear, tab);
    }

    public static Bitmap CardBitmap(Game game, Size size, AppConfig cfg, CoverCache cache)
    {
        lock (RenderLock) return CardBitmapCore(game, size, cfg, cache);
    }

    static void Quality(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
    }

    /// <param name="size">Tamanho do monitor em pixels.</param>
    /// <param name="work">Área útil (sem a barra de tarefas), relativa ao monitor.</param>
    static WallLayout BuildLayoutCore(IReadOnlyList<Game> visible, AppConfig cfg, Size size, Rectangle work, CoverCache cache, bool drawGear, string? tab)
    {
        var bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        Quality(g);

        var theme = ThemeSpec.Of(cfg.Theme);
        var bg = ParseColor(cfg.BackgroundColor, Color.FromArgb(27, 33, 48));
        g.Clear(bg);
        if (theme.Gradient)
        {
            // mais claro (ou com a cor do tema) no alto, mais escuro embaixo
            var top = theme.Tint != null ? Mix(bg, ParseColor(theme.Tint, bg), 0.7f) : Mix(bg, Color.White, 0.08f);
            using var lg = new LinearGradientBrush(new Rectangle(Point.Empty, size), top, Mix(bg, Color.Black, 0.45f), LinearGradientMode.Vertical);
            g.FillRectangle(lg, 0, 0, size.Width, size.Height);
        }
        if (!string.IsNullOrEmpty(cfg.BackgroundImage) && File.Exists(cfg.BackgroundImage))
        {
            var img = cache.Get(cfg.BackgroundImage, Math.Max(size.Width, 1920));
            if (img != null)
            {
                DrawFill(g, img, new Rectangle(Point.Empty, size));
                var alpha = Math.Clamp(cfg.BackgroundDim, 0, 100) * 255 / 100;
                using var dim = new SolidBrush(Color.FromArgb(alpha, bg));
                g.FillRectangle(dim, 0, 0, size.Width, size.Height);
            }
        }

        // Tamanhos configurados valem para 1080p e crescem junto com a tela.
        var scale = size.Height / 1080f;
        var area = Rectangle.FromLTRB(
            work.Left + (int)(cfg.MarginLeft * scale), work.Top + (int)(cfg.MarginTop * scale),
            work.Right - (int)(cfg.MarginRight * scale), work.Bottom - (int)(cfg.MarginBottom * scale));

        // Engrenagem: fica no canto da área útil e reserva uma faixa para não cobrir capas.
        Rectangle? gearRect = null;
        var gearCorner = drawGear ? cfg.Gear : GearCorner.Nenhum;
        if (gearCorner != GearCorner.Nenhum)
        {
            var gs = (int)(34 * scale);
            var off = (int)(14 * scale);
            var left = gearCorner is GearCorner.SuperiorEsquerdo or GearCorner.InferiorEsquerdo;
            var top = gearCorner is GearCorner.SuperiorEsquerdo or GearCorner.SuperiorDireito;
            var gx = left ? work.Left + off : work.Right - off - gs;
            var gy = top ? work.Top + off : work.Bottom - off - gs;
            gearRect = new Rectangle(gx, gy, gs, gs);
            var band = gs + off + (int)(10 * scale);
            if (top) area = Rectangle.FromLTRB(area.Left, Math.Max(area.Top, work.Top + band), area.Right, area.Bottom);
            else area = Rectangle.FromLTRB(area.Left, area.Top, area.Right, Math.Min(area.Bottom, work.Bottom - band));
            DrawGear(g, gearRect.Value);
        }

        // Modo completo: faixa de abas no topo ("Todos" + pastas criadas).
        var showTabs = cfg.Style == WallStyle.Completo && cfg.Collections.Count > 0;
        var activeTab = showTabs && cfg.Collections.Any(c => c.Name == tab) ? tab! : AllTab;
        var tabH = (int)(36 * scale);
        if (showTabs) area = Rectangle.FromLTRB(area.Left, area.Top + tabH + (int)(22 * scale), area.Right, area.Bottom);

        var games = GamesForTab(visible, cfg, activeTab);
        var cards = new List<CardHit>();
        var tabs = new List<TabHit>();
        var x0 = area.Left;
        var gridTop = area.Top;

        // No modo completo, o tamanho e a posição da grade seguem a aba "Todos": trocar de aba não mexe nas capas.
        var sizingCount = showTabs ? visible.Count : games.Count;
        if (sizingCount > 0 && area.Width >= 50 && area.Height >= 50)
        {
            var gap = Math.Max(0, (int)(cfg.Spacing * scale));
            var maxW = Math.Max(20, (int)(cfg.MaxCoverWidth * scale));
            var minW = Math.Clamp((int)(cfg.MinCoverWidth * scale), 20, maxW);

            // Maior capa em que todos os jogos cabem; se nem na mínima couber, mostra os primeiros.
            int w = minW, cols = 1, rows = 1;
            for (var cw = maxW; cw >= minW; cw--)
            {
                var ch = CardHeight(cw, cfg);
                var c = Math.Max(1, (area.Width + gap) / (cw + gap));
                var r = Math.Max(1, (area.Height + gap) / (ch + gap));
                w = cw; cols = c; rows = r;
                if (c * r >= sizingCount) break;
            }
            var cardH = CardHeight(w, cfg);
            var shown = Math.Min(games.Count, cols * rows);
            // No modo completo a grade não muda de lugar ao trocar de aba: usa a largura total.
            var usedCols = showTabs ? cols : Math.Min(cols, shown);
            var gridW = usedCols * w + (usedCols - 1) * gap;
            x0 = area.Left + (area.Width - gridW) / 2;

            // Posição na vertical: em cima, no meio ou embaixo da área livre.
            var blockRows = (Math.Min(sizingCount, cols * rows) + cols - 1) / cols;
            var blockH = blockRows * cardH + (blockRows - 1) * gap;
            var free = Math.Max(0, area.Height - blockH);
            gridTop = area.Top + cfg.VerticalAlign switch
            {
                VerticalAlign.Meio => free / 2,
                VerticalAlign.Embaixo => free,
                _ => 0,
            };

            for (var i = 0; i < shown; i++)
                cards.Add(new CardHit(new Rectangle(x0 + (i % cols) * (w + gap), gridTop + (i / cols) * (cardH + gap), w, cardH), games[i]));
        }
        if (games.Count == 0 && showTabs)
        {
            using var f = new Font("Segoe UI", 15 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            using var b = new SolidBrush(theme.Light ? Color.FromArgb(150, 0, 0, 0) : Color.FromArgb(150, 255, 255, 255));
            g.DrawString(L.T("Nenhum jogo nesta pasta."), f, b, Math.Max(area.Left, x0), gridTop);
        }

        if (showTabs)
        {
            var labels = TabOrder(cfg);
            using var font = new Font("Segoe UI Semibold", 15 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            var x = Math.Max(area.Left, x0);
            var y = gridTop - tabH - (int)(22 * scale); // as abas acompanham a grade
            var padX = (int)(18 * scale);
            foreach (var (key, label) in labels)
            {
                var tw = (int)Math.Ceiling(g.MeasureString(label, font).Width) + 2 * padX;
                if (x + tw > area.Right) break;
                var r = new Rectangle(x, y, tw, tabH);
                var active = key == activeTab;
                using (var path = Rounded(r, tabH / 2f))
                using (var fill = new SolidBrush(active ? theme.TabActive : theme.TabIdle))
                    g.FillPath(fill, path);
                if (!active)
                    using (var path = Rounded(r, tabH / 2f))
                    using (var pen = new Pen(theme.Light ? Color.FromArgb(30, 0, 0, 0) : Color.FromArgb(40, 255, 255, 255), Math.Max(1, scale)))
                        g.DrawPath(pen, path);
                using var tb = new SolidBrush(active ? theme.TabActiveText : theme.TabIdleText);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(label, font, tb, r, sf);
                tabs.Add(new TabHit(r, key, label, active));
                x += tw + (int)(8 * scale);
            }
        }

        return new WallLayout { Background = bmp, Cards = cards, Tabs = tabs, Gear = gearRect, Total = games.Count, Scale = scale };
    }

    /// <summary>Engrenagem branca com furo, sobre um círculo escuro discreto (aparece em fundo claro ou escuro).</summary>
    static void DrawGear(Graphics g, Rectangle r)
    {
        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, size = r.Width;
        using (var back = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
            g.FillEllipse(back, r);

        const int teeth = 8;
        float outer = size * 0.36f, inner = size * 0.27f;
        var pts = new List<PointF>();
        for (var i = 0; i < teeth; i++)
        {
            double a = i * 2 * Math.PI / teeth, step = 2 * Math.PI / teeth;
            // cada dente: sobe, topo reto, desce, vale
            double[] angles = { a - step * 0.30, a - step * 0.18, a + step * 0.18, a + step * 0.30 };
            float[] radii = { inner, outer, outer, inner };
            for (var k = 0; k < 4; k++)
                pts.Add(new PointF(cx + (float)Math.Cos(angles[k]) * radii[k], cy + (float)Math.Sin(angles[k]) * radii[k]));
        }
        using var path = new GraphicsPath(FillMode.Alternate);
        path.AddPolygon(pts.ToArray());
        var hole = size * 0.12f;
        path.AddEllipse(cx - hole, cy - hole, hole * 2, hole * 2);
        using var white = new SolidBrush(Color.FromArgb(235, 255, 255, 255));
        g.FillPath(white, path);
    }

    static int CardHeight(int w, AppConfig cfg) =>
        (int)Math.Round(w * CoverRatio) + (int)Math.Round(w * CardSpec.Of(cfg.CardStyle).LabelRatio(cfg.ShowNames));

    /// <summary>Altura da capa dentro do cartão (a sombra e os cantos valem só para ela quando o nome fica solto).</summary>
    public static int CoverHeight(int w) => (int)Math.Round(w * CoverRatio);

    /// <summary>Raio dos cantos do cartão, pelo tema.</summary>
    public static float CornerRadius(int w, AppConfig cfg) => Math.Max(1.5f, w * CardSpec.Of(cfg.CardStyle).Radius);

    /// <summary>O nome fica solto embaixo (sem faixa): só a capa tem cantos e sombra.</summary>
    public static bool CoverOnlyShape(AppConfig cfg) =>
        CardSpec.Of(cfg.CardStyle).LabelStyle is LabelStyle.Abaixo or LabelStyle.AbaixoComLoja;

    static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    /// <summary>
    /// Desenha a capa num cartão do tamanho exato, com cantos arredondados transparentes.
    /// A redução é feita em duas etapas (metade do caminho, depois o tamanho final) para a capa ficar nítida.
    /// </summary>
    static Bitmap CardBitmapCore(Game game, Size size, AppConfig cfg, CoverCache cache)
    {
        int w = size.Width, h = size.Height;
        var labelColor = ParseColor(cfg.LabelColor, Color.FromArgb(58, 64, 76));
        var textColor = ParseColor(cfg.TextColor, Color.White);

        using var flat = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var cg = Graphics.FromImage(flat))
        {
            Quality(cg);
            var coverH = (int)Math.Round(w * CoverRatio);
            var coverRect = new Rectangle(0, 0, w, coverH);
            var cover = cache.Get(game.CoverPath, 1200);
            if (cover != null)
            {
                using var sharp = Downscale(cover, Math.Min(cover.Width, w * 2));
                DrawFill(cg, sharp, coverRect, game.Installing);
            }
            else DrawPlaceholder(cg, game.DisplayName, coverRect);
            if (game.Installing) DrawInstalling(cg, game, coverRect);

            if (cfg.ShowNames) DrawLabel(cg, game, w, h, coverH, cfg, labelColor, textColor);
        }

        var card = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(card))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var coverOnly = CoverOnlyShape(cfg);
            using var path = Rounded(new RectangleF(0, 0, w, coverOnly ? CoverHeight(w) : h), CornerRadius(w, cfg));
            using var brush = new TextureBrush(flat, WrapMode.Clamp);
            g.FillPath(brush, path);
            if (coverOnly && h > CoverHeight(w))
            {
                // o nome fica fora do recorte arredondado
                var lr = new Rectangle(0, CoverHeight(w), w, h - CoverHeight(w));
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(flat, lr, lr, GraphicsUnit.Pixel);
            }
        }
        return card;
    }

    static string SourceLabel(Game g) => g.Installing ? L.T("Baixando…") : g.Source switch
    {
        "Steam" => "Steam",
        "Epic" => "Epic Games",
        "Xbox" => "Xbox",
        "HoYoPlay" or "Riot" or "GOG" or "Ubisoft" => g.Source,
        _ => L.T("No PC"),
    };

    /// <summary>Nome do jogo no cartão, do jeito do tema.</summary>
    static void DrawLabel(Graphics cg, Game game, int w, int h, int coverH, AppConfig cfg, Color labelColor, Color textColor)
    {
        var pad = w * 0.05f;
        using var trim = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.LineLimit,
        };
        using var tb = new SolidBrush(textColor);
        switch (CardSpec.Of(cfg.CardStyle).LabelStyle)
        {
            case LabelStyle.Faixa:
            {
                var label = new Rectangle(0, coverH, w, h - coverH);
                using (var lb = new SolidBrush(labelColor)) cg.FillRectangle(lb, label);
                using var font = new Font("Segoe UI", Math.Max(9f, w * 0.082f), FontStyle.Bold, GraphicsUnit.Pixel);
                cg.DrawString(game.DisplayName, font, tb, new RectangleF(pad, label.Y + 1, w - 2 * pad, label.Height - 2), trim);
                break;
            }
            case LabelStyle.Abaixo:
            {
                cg.TextRenderingHint = TextRenderingHint.AntiAlias; // fundo transparente
                using var font = new Font("Segoe UI", Math.Max(9f, w * 0.078f), FontStyle.Regular, GraphicsUnit.Pixel);
                trim.LineAlignment = StringAlignment.Near;
                var top = coverH + w * 0.035f;
                cg.DrawString(game.DisplayName, font, tb, new RectangleF(pad * 0.5f, top, w - pad, h - top), trim);
                break;
            }
            case LabelStyle.AbaixoComLoja:
            {
                cg.TextRenderingHint = TextRenderingHint.AntiAlias;
                using var font = new Font("Segoe UI Semibold", Math.Max(9f, w * 0.082f), FontStyle.Regular, GraphicsUnit.Pixel);
                using var small = new Font("Segoe UI", Math.Max(8f, w * 0.068f), FontStyle.Regular, GraphicsUnit.Pixel);
                trim.Alignment = StringAlignment.Near;
                trim.LineAlignment = StringAlignment.Near;
                var y = coverH + w * 0.05f;
                var smallH = small.Height * 1.3f;
                cg.DrawString(game.DisplayName, font, tb, new RectangleF(0, y, w, h - y - smallH), trim);
                using var sb = new SolidBrush(Color.FromArgb(150, textColor));
                trim.FormatFlags |= StringFormatFlags.NoWrap;
                cg.DrawString(SourceLabel(game), small, sb, new RectangleF(0, h - smallH, w, smallH), trim);
                break;
            }
            case LabelStyle.SobreCapa:
            {
                var fade = new RectangleF(0, coverH * 0.55f, w, coverH * 0.45f + 1);
                using (var lg = new LinearGradientBrush(fade, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(215, 0, 0, 0), LinearGradientMode.Vertical))
                    cg.FillRectangle(lg, fade);
                using var font = new Font("Segoe UI Semibold", Math.Max(9f, w * 0.085f), FontStyle.Regular, GraphicsUnit.Pixel);
                trim.Alignment = StringAlignment.Near;
                trim.LineAlignment = StringAlignment.Far;
                // baixando: a barra de progresso ocupa o rodapé da capa
                var bottom = game.Installing ? coverH * 0.72f : coverH - pad;
                cg.DrawString(game.DisplayName, font, tb, new RectangleF(pad * 1.4f, coverH * 0.55f, w - pad * 2.8f, bottom - coverH * 0.55f), trim);
                break;
            }
        }
    }

    static Bitmap Downscale(Image src, int width)
    {
        var height = Math.Max(1, (int)Math.Round(src.Height * (width / (double)src.Width)));
        var b = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(b);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var attr = new ImageAttributes();
        attr.SetWrapMode(WrapMode.TileFlipXY);
        g.DrawImage(src, new Rectangle(0, 0, width, height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attr);
        return b;
    }

    /// <summary>Quanto o cartão pode crescer ao levantar (para saber que área redesenhar).</summary>
    public static int HoverMargin(Rectangle r, float scale) => (int)Math.Ceiling(r.Width * 0.05f + 16 * scale);

    /// <summary>
    /// Desenha o cartão com sombra. <paramref name="t"/> vai de 0 (parado) a 1 (mouse em cima):
    /// o cartão sobe, cresce um pouco e a sombra fica maior, como na biblioteca da Steam.
    /// </summary>
    public static void DrawCard(Graphics g, Bitmap card, Rectangle r, float t, float scale, AppConfig cfg)
    {
        var shadowH = CoverOnlyShape(cfg) ? CoverHeight(r.Width) : r.Height;
        var light = ThemeSpec.Of(cfg.Theme).Light;
        var opacity = Math.Clamp(cfg.IconOpacity, 10, 100) / 100f;
        var e = 1 - (1 - t) * (1 - t) * (1 - t); // desaceleração suave
        var lift = 7 * scale * e;
        var grow = 1 + 0.04f * e;
        var w = r.Width * grow;
        var h = r.Height * grow;
        var x = r.X + (r.Width - w) / 2;
        var y = r.Y + (r.Height - h) / 2 - lift;
        var radius = CornerRadius(r.Width, cfg) * grow;
        var sh = shadowH * grow;

        var layers = 6;
        for (var i = 1; i <= layers; i++)
        {
            var spread = i * (0.6f + 1.2f * e) * scale;
            var drop = (1.2f + 2.5f * e) * i * scale;
            using var sp = Rounded(new RectangleF(x - spread, y + drop * 0.6f, w + 2 * spread, sh + spread), radius + spread);
            using var sb = new SolidBrush(Color.FromArgb((int)(((light ? 7 : 14) + 6 * e) * opacity), 0, 0, 0));
            g.FillPath(sb, sp);
        }

        if (t <= 0.001f && opacity < 1)
        {
            // capa translúcida (opção "Opacidade dos ícones")
            using var attr = new ImageAttributes();
            attr.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
            g.DrawImage(card, new Rectangle(r.X, r.Y, card.Width, card.Height), 0, 0, card.Width, card.Height, GraphicsUnit.Pixel, attr);
        }
        else if (t <= 0.001f)
            g.DrawImageUnscaled(card, r.X, r.Y);
        else
        {
            var old = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(card, new RectangleF(x, y, w, h));
            g.InterpolationMode = old;
            // brilho leve por cima, como na Steam
            using var path = Rounded(new RectangleF(x, y, w, sh), radius);
            using var glow = new LinearGradientBrush(new RectangleF(x, y, w, h), Color.FromArgb((int)(40 * e), 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.ForwardDiagonal);
            g.FillPath(glow, path);
        }
    }

    static void DrawPlaceholder(Graphics g, string name, Rectangle r)
    {
        var hue = (uint)name.GetHashCode() % 360;
        var c1 = FromHsl(hue, 0.45, 0.38);
        var c2 = FromHsl((hue + 40) % 360, 0.50, 0.18);
        using (var lg = new LinearGradientBrush(r, c1, c2, LinearGradientMode.ForwardDiagonal)) g.FillRectangle(lg, r);
        using var font = new Font("Segoe UI", Math.Max(10f, r.Width * 0.12f), FontStyle.Bold, GraphicsUnit.Pixel);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisWord };
        var pad = r.Width * 0.08f;
        g.DrawString(name, font, Brushes.White, new RectangleF(r.X + pad, r.Y + pad, r.Width - 2 * pad, r.Height - 2 * pad), sf);
    }

    /// <summary>Jogo ainda baixando: escurece a capa e mostra "Baixando" com a barra de progresso.</summary>
    static void DrawInstalling(Graphics g, Game game, Rectangle r)
    {
        using (var dark = new SolidBrush(Color.FromArgb(110, 0, 0, 0))) g.FillRectangle(dark, r);

        var pad = r.Width * 0.08f;
        var barH = Math.Max(3f, r.Width * 0.035f);
        var barY = r.Bottom - pad - barH;
        var text = game.Progress is { } p ? L.Downloading(p) : L.T("Baixando…");
        using var font = new Font("Segoe UI", Math.Max(9f, r.Width * 0.085f), FontStyle.Bold, GraphicsUnit.Pixel);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Far };
        g.DrawString(text, font, Brushes.White, new RectangleF(r.X, r.Y, r.Width, barY - barH), sf);

        using (var track = new SolidBrush(Color.FromArgb(90, 255, 255, 255)))
            g.FillRectangle(track, r.X + pad, barY, r.Width - 2 * pad, barH);
        if (game.Progress is { } prog)
            using (var fill = new SolidBrush(Color.White))
                g.FillRectangle(fill, r.X + pad, barY, (float)((r.Width - 2 * pad) * prog), barH);
    }

    static readonly ColorMatrix Gray = new(new[]
    {
        new[] { .30f, .30f, .30f, 0, 0 },
        new[] { .59f, .59f, .59f, 0, 0 },
        new[] { .11f, .11f, .11f, 0, 0 },
        new[] { 0f, 0, 0, 1, 0 },
        new[] { 0f, 0, 0, 0, 1 },
    });

    /// <summary>Desenha a imagem preenchendo o retângulo, cortando as sobras do centro.</summary>
    public static void DrawFill(Graphics g, Image img, Rectangle dest, bool grayscale = false)
    {
        float srcA = img.Width / (float)img.Height, dstA = dest.Width / (float)dest.Height;
        float sx = 0, sy = 0, sw = img.Width, sh = img.Height;
        if (srcA > dstA) { sw = img.Height * dstA; sx = (img.Width - sw) / 2; }
        else { sh = img.Width / dstA; sy = (img.Height - sh) / 2; }
        using var attr = new ImageAttributes();
        attr.SetWrapMode(WrapMode.TileFlipXY);
        if (grayscale) attr.SetColorMatrix(Gray);
        g.DrawImage(img, dest, sx, sy, sw, sh, GraphicsUnit.Pixel, attr);
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        var d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static Color FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0d), < 120 => (x, c, 0d), < 180 => (0d, c, x),
            < 240 => (0d, x, c), < 300 => (x, 0d, c), _ => (c, 0d, x),
        };
        return Color.FromArgb((int)((r + m) * 255), (int)((g + m) * 255), (int)((b + m) * 255));
    }
}
