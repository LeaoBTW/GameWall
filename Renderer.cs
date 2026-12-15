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

public sealed class RenderResult
{
    public required Bitmap Image { get; init; }
    public required List<CardHit> Cards { get; init; }
    public int Total { get; init; }
    public Rectangle? Gear { get; set; }
}

public static class Renderer
{
    const float CoverRatio = 1.5f;      // capas da Steam: 600x900
    const float LabelRatio = 0.30f;     // altura da faixa do nome em relação à largura

    static Color ParseColor(string? hex, Color fallback)
    {
        try { return string.IsNullOrWhiteSpace(hex) ? fallback : ColorTranslator.FromHtml(hex); }
        catch { return fallback; }
    }

    /// <param name="size">Tamanho do monitor em pixels.</param>
    /// <param name="work">Área útil (sem a barra de tarefas), relativa ao monitor.</param>
    // Imagens do GDI+ não podem ser desenhadas por duas threads ao mesmo tempo: um desenho por vez.
    static readonly object RenderLock = new();

    public static RenderResult Render(IReadOnlyList<Game> games, AppConfig cfg, Size size, Rectangle work, CoverCache cache, bool drawGear = true)
    {
        lock (RenderLock)
            return RenderCore(games, cfg, size, work, cache, drawGear ? cfg.Gear : GearCorner.Nenhum);
    }

    static RenderResult RenderCore(IReadOnlyList<Game> games, AppConfig cfg, Size size, Rectangle work, CoverCache cache, GearCorner gearCorner)
    {
        var bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;

        var bg = ParseColor(cfg.BackgroundColor, Color.FromArgb(27, 33, 48));
        g.Clear(bg);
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

        var cards = new List<CardHit>();
        if (games.Count == 0 || area.Width < 50 || area.Height < 50)
            return new RenderResult { Image = bmp, Cards = cards, Total = games.Count, Gear = gearRect };

        var gap = Math.Max(0, (int)(cfg.Spacing * scale));
        var maxW = Math.Max(20, (int)(cfg.MaxCoverWidth * scale));
        var minW = Math.Clamp((int)(cfg.MinCoverWidth * scale), 20, maxW);

        // Maior capa em que todos os jogos cabem; se nem na mínima couber, mostra os primeiros.
        int w = minW, cols = 1, rows = 1;
        for (var cw = maxW; cw >= minW; cw--)
        {
            var ch = CardHeight(cw, cfg.ShowNames);
            var c = Math.Max(1, (area.Width + gap) / (cw + gap));
            var r = Math.Max(1, (area.Height + gap) / (ch + gap));
            w = cw; cols = c; rows = r;
            if (c * r >= games.Count) break;
        }
        var cardH = CardHeight(w, cfg.ShowNames);
        var shown = Math.Min(games.Count, cols * rows);
        var usedCols = Math.Min(cols, shown);
        var gridW = usedCols * w + (usedCols - 1) * gap;
        var x0 = area.Left + (area.Width - gridW) / 2;

        var labelColor = ParseColor(cfg.LabelColor, Color.FromArgb(58, 64, 76));
        var textColor = ParseColor(cfg.TextColor, Color.White);

        for (var i = 0; i < shown; i++)
        {
            var rect = new Rectangle(x0 + (i % cols) * (w + gap), area.Top + (i / cols) * (cardH + gap), w, cardH);
            DrawCard(g, games[i], rect, cfg.ShowNames, labelColor, textColor, cache);
            cards.Add(new CardHit(rect, games[i]));
        }
        return new RenderResult { Image = bmp, Cards = cards, Total = games.Count, Gear = gearRect };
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

    static int CardHeight(int w, bool names) =>
        (int)Math.Round(w * CoverRatio) + (names ? (int)Math.Round(w * LabelRatio) : 0);

    static void DrawCard(Graphics g, Game game, Rectangle r, bool names, Color labelColor, Color textColor, CoverCache cache)
    {
        var radius = Math.Max(2f, r.Width * 0.03f);

        // sombra suave
        for (var i = 1; i <= 5; i++)
        {
            using var sp = Rounded(new RectangleF(r.X - i * 0.5f, r.Y + i * 1.2f, r.Width + i, r.Height + i * 0.5f), radius + i);
            using var sb = new SolidBrush(Color.FromArgb(16, 0, 0, 0));
            g.FillPath(sb, sp);
        }

        // Desenha o cartão numa imagem à parte e "recorta" com cantos arredondados suaves.
        using var card = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
        using (var cg = Graphics.FromImage(card))
        {
            cg.InterpolationMode = InterpolationMode.HighQualityBicubic;
            cg.PixelOffsetMode = PixelOffsetMode.HighQuality;
            cg.SmoothingMode = SmoothingMode.AntiAlias;
            cg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            var coverH = (int)Math.Round(r.Width * CoverRatio);
            var coverRect = new Rectangle(0, 0, r.Width, coverH);
            var cover = cache.Get(game.CoverPath);
            if (cover != null) DrawFill(cg, cover, coverRect, game.Installing);
            else DrawPlaceholder(cg, game.DisplayName, coverRect);
            if (game.Installing) DrawInstalling(cg, game, coverRect);

            if (names)
            {
                var label = new Rectangle(0, coverH, r.Width, r.Height - coverH);
                using (var lb = new SolidBrush(labelColor)) cg.FillRectangle(lb, label);
                using var font = new Font("Segoe UI", Math.Max(9f, r.Width * 0.082f), FontStyle.Bold, GraphicsUnit.Pixel);
                using var tb = new SolidBrush(textColor);
                using var sf = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center,
                    Trimming = StringTrimming.EllipsisCharacter,
                    FormatFlags = StringFormatFlags.LineLimit,
                };
                var pad = r.Width * 0.05f;
                cg.DrawString(game.DisplayName, font, tb, new RectangleF(pad, label.Y + 1, r.Width - 2 * pad, label.Height - 2), sf);
            }
        }

        using var path = Rounded(r, radius);
        using var brush = new TextureBrush(card, WrapMode.Clamp);
        brush.TranslateTransform(r.X, r.Y);
        g.FillPath(brush, path);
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
        var text = game.Progress is { } p ? $"Baixando {p * 100:0}%" : "Baixando…";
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
