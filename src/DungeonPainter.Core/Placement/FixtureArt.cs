using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>
/// A arte das peças orientadas. Cada imagem é desenhada pela parte visível dela, no tamanho pedido
/// (e não encolhendo a tela inteira de 2x2 ou 3x3, que deixava tudo pela metade).
/// </summary>
internal static class FixtureArt
{
    // Artes além da que o tipo traz (caminhos do catálogo).
    private const string Building = "2|Structures/Building/";
    public const string ExitStairs = Building + "Stairs_and_Ladders/Stairs_Stone/Stairs_Stone_Sandstone_C_1x1.png";
    public const string ExitPosts = Building + "Doors/Door_Frames/Door_Frame_Stone_Sandstone_B_3x1.png";
    public const string Stairwell = Building + "Doors/Cellar_Doors/Cellar_Door_Metal_Rusty_A4_Open_2x2.png";
    public const string StairBlock = Building + "Doors/Cellar_Doors/Cellar_Door_Metal_Rusty_B4_Open_2x2.png";

    private sealed record Measured(int Width, int Height, SKRectI Visible);

    private static readonly ConcurrentDictionary<(string File, long Stamp), Measured> Sizes = new();

    // Numa mesma renderização o arquivo não muda: nem a data dele é consultada de novo.
    private static readonly ConditionalWeakTable<ArtBrush, Dictionary<string, Measured>> PerRender = [];

    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    private static Measured Measure(PaintContext context, string file)
    {
        var known = PerRender.GetValue(context.Brush, _ => new Dictionary<string, Measured>(StringComparer.Ordinal));
        if (!known.TryGetValue(file, out var size))
            known[file] = size = Sizes.GetOrAdd(
                (file, File.GetLastWriteTimeUtc(file).Ticks), _ => Scan(context.Brush.Source(file)));
        return size;
    }

    /// <summary>O tamanho da imagem e o retângulo do que se vê nela.</summary>
    private static Measured Scan(SKImage image)
    {
        using var bitmap = SKBitmap.FromImage(image);
        var pixels = bitmap.Pixels;
        int left = bitmap.Width, top = bitmap.Height, right = -1, bottom = -1;
        for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (pixels[y * bitmap.Width + x].Alpha <= 16) continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }
        return new Measured(bitmap.Width, bitmap.Height,
            right < 0 ? SKRectI.Empty : new SKRectI(left, top, right + 1, bottom + 1));
    }

    /// <summary>
    /// Desenha a arte com a parte visível (ou um pedaço dela) medindo <paramref name="width"/> x
    /// <paramref name="height"/> células, centrada no ponto e girada.
    /// </summary>
    /// <param name="part">Um pedaço da parte visível, em frações dela; null = ela toda.</param>
    /// <returns>False se não deu para desenhar nada.</returns>
    public static bool Draw(
        PaintContext context, string file, Vec2 center, double width, double height, double angleDeg,
        bool flipX = false, bool flipY = false, SKRect? part = null, bool shadow = false)
    {
        if (context.Tileset is null || width < 0.01 || height < 0.01) return false;
        var art = Measure(context, file);
        if (art.Visible.IsEmpty) return false;
        var perCell = context.Tileset.PixelsPerCell;
        var visible = SKRect.Create(art.Visible.Left, art.Visible.Top, art.Visible.Width, art.Visible.Height);
        var source = part is { } p
            ? new SKRect(
                visible.Left + p.Left * visible.Width, visible.Top + p.Top * visible.Height,
                visible.Left + p.Right * visible.Width, visible.Top + p.Bottom * visible.Height)
            : visible;

        // A imagem é reduzida já perto do tamanho final (em passos de 2%, para reaproveitar).
        var grow = Math.Max(width * perCell / source.Width, height * perCell / source.Height);
        grow = Math.Max(0.02, Math.Ceiling(grow * 50) / 50);
        var image = context.Brush.Sized(file, (float)(Math.Max(art.Width, art.Height) * grow / perCell));
        var scale = image.Width / (float)art.Width;
        var from = new SKRect(source.Left * scale, source.Top * scale, source.Right * scale, source.Bottom * scale);

        var cell = context.Cell;
        var to = SKRect.Create(
            (float)(-width * cell / 2), (float)(-height * cell / 2), (float)(width * cell), (float)(height * cell));
        var at = context.Pixels(center);
        var canvas = context.Canvas;

        if (shadow)
        {
            canvas.Save();
            canvas.Translate(at.X + cell * 0.035f, at.Y + cell * 0.05f); // a luz vem de cima e da esquerda
            canvas.RotateDegrees((float)angleDeg);
            canvas.Scale(flipX ? -1 : 1, flipY ? -1 : 1);
            using var blur = SKImageFilter.CreateDropShadowOnly(
                0, 0, cell * 0.035f, cell * 0.035f, new SKColor(0, 0, 0, 140));
            using var soft = new SKPaint { ImageFilter = blur };
            canvas.DrawImage(image, from, to, Smooth, soft);
            canvas.Restore();
        }

        canvas.Save();
        canvas.Translate(at.X, at.Y);
        canvas.RotateDegrees((float)angleDeg);
        canvas.Scale(flipX ? -1 : 1, flipY ? -1 : 1);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawImage(image, from, to, Smooth, paint);
        canvas.Restore();
        return true;
    }

    /// <summary>
    /// Roda a pintura recortada no chão quando algum dos retângulos passa do contorno. O recorte pelo
    /// chão inteiro é caro, então só vale para quem precisa dele (o embutido na parede não precisa: o
    /// contorno passa no meio da faixa da parede).
    /// </summary>
    public static void OnFloor(PaintContext context, IEnumerable<OrientedBox> boxes, Action paint)
    {
        var map = context.Sketch.Map;
        var inside = boxes.All(b => map.RectOnFloor(b.Center, b.Width, b.Height, b.AngleDeg, 0));
        if (inside)
        {
            paint();
            return;
        }
        context.Canvas.Save();
        context.Canvas.ClipPath(context.Floor, SKClipOperation.Intersect, antialias: true);
        paint();
        context.Canvas.Restore();
    }

    /// <summary>O X do mestre: vermelho, grosso e com contorno escuro, para ver de longe.</summary>
    public static void Mark(PaintContext context, Vec2 center, double size)
    {
        var at = context.Pixels(center);
        var arm = (float)((size / 2 - 0.09) * context.Cell);
        using var edge = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round,
            StrokeWidth = context.Cell * 0.22f, Color = new SKColor(34, 8, 6),
        };
        using var red = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round,
            StrokeWidth = context.Cell * 0.13f, Color = new SKColor(214, 20, 20),
        };
        foreach (var pen in (SKPaint[])[edge, red])
        {
            context.Canvas.DrawLine(at.X - arm, at.Y - arm, at.X + arm, at.Y + arm, pen);
            context.Canvas.DrawLine(at.X + arm, at.Y - arm, at.X - arm, at.Y + arm, pen);
        }
    }
}
