using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>
/// O buraco grande (vários fossos juntos): o escuro, a parede de dentro sumindo nele, as escadas, a
/// moldura do próprio fosso em volta e as tampas abertas de um lado.
/// </summary>
internal static class FixtureHolePainter
{
    // Recortes da arte do fosso aberto de 1x1, em frações: a barra esquerda da moldura e a tampa.
    private static readonly SKRect FrameBand = new(0f, 0.16f, 0.115f, 0.84f);
    private static readonly SKRect Lid = new(0.715f, 0.04f, 0.96f, 0.96f);

    /// <summary>Só os degraus, do miolo da porta de porão aberta.</summary>
    private static readonly SKRect CellarSteps = new(0.05f, 0.15f, 0.93f, 0.9f);

    private const double FrameWidth = 0.115;
    private const double FrameTile = 0.68;

    public static void Paint(PaintContext context, PitPiece pit, TrapArt frame)
    {
        var cell = context.Cell;
        using var union = Union(pit.Cells);
        using var pixels = new SKPath();
        union.Transform(SKMatrix.CreateScale(cell, cell), pixels);
        var canvas = context.Canvas;

        using (var dark = new SKPaint { IsAntialias = true, Color = new SKColor(9, 7, 6) })
            canvas.DrawPath(pixels, dark);

        canvas.Save();
        canvas.ClipPath(pixels, SKClipOperation.Intersect, antialias: true);
        using (var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, cell * 0.09f))
        using (var ledge = new SKPaint
               {
                   IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = cell * 0.5f,
                   Color = new SKColor(58, 44, 32), MaskFilter = blur,
               })
            canvas.DrawPath(pixels, ledge);

        foreach (var ladder in pit.Ladders) PaintLadder(context, ladder);

        foreach (var loop in Contours.Oriented(Contours.Tidied(union)))
            for (var i = 0; i < loop.Count; i++)
                PaintFrameEdge(context, frame, loop[i], loop[(i + 1) % loop.Count]);

        canvas.Restore();

        using (var outline = new SKPaint
               {
                   IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round,
                   StrokeWidth = Math.Max(1f, cell * 0.04f), Color = new SKColor(16, 11, 8),
               })
            canvas.DrawPath(pixels, outline);

        if (pit.LidDeg is { } side) PaintLids(context, pit, frame, side, union);
    }

    private static SKPath Union(IReadOnlyList<OrientedBox> boxes)
    {
        using var builder = new SKPath.OpBuilder();
        foreach (var box in boxes)
        {
            // Um tiquinho maiores, para os quadrados encostados virarem um contorno só.
            var corners = (box with { Width = box.Width + 0.008, Height = box.Height + 0.008 }).Corners();
            using var shape = new SKPathBuilder();
            shape.AddPoly(corners.Select(c => c.ToSKPoint()).ToArray(), close: true);
            using var path = shape.Detach();
            builder.Add(path, SKPathOp.Union);
        }
        var result = new SKPath();
        if (!builder.Resolve(result)) throw new InvalidOperationException("Não foi possível juntar os fossos.");
        return result;
    }

    private static void PaintLadder(PaintContext context, OrientedBox ladder)
    {
        double width = ladder.Width - 2 * FrameWidth, height = ladder.Height - 2 * FrameWidth;
        if (context.ArtFile(FixtureArt.Stairwell) is { } cellar &&
            FixtureArt.Draw(context, cellar, ladder.Center, width, height, ladder.AngleDeg, part: CellarSteps))
            return;

        // Sem a arte: degraus que escurecem no sentido da descida.
        for (var step = 0; step < 6; step++)
        {
            var shade = (byte)(120 - 18 * step);
            using var paint = new SKPaint { IsAntialias = true, Color = new SKColor(shade, (byte)(shade * 3 / 4), (byte)(shade / 2)) };
            var at = ladder.Center + ladder.Along * (-width / 2 + width * (step + 0.5) / 6);
            using var tread = context.ToPixels(new OrientedBox(at, width / 6 * 0.7, height, ladder.AngleDeg).Corners());
            context.Canvas.DrawPath(tread, paint);
        }
    }

    /// <summary>A moldura ao longo de uma aresta, para dentro do buraco (o chão do contorno fica ao lado).</summary>
    private static void PaintFrameEdge(PaintContext context, TrapArt frame, Vec2 a, Vec2 b)
    {
        var length = Vec2.Distance(a, b);
        if (length < 0.02) return;
        var along = (b - a) / length;
        var inward = along.Perp;
        var start = -FrameWidth * 0.5;
        var end = length + FrameWidth * 0.5;
        for (var from = start; from < end - 0.005; from += FrameTile)
        {
            var piece = Math.Min(FrameTile, end - from);
            var part = new SKRect(
                FrameBand.Left, FrameBand.Top, FrameBand.Right,
                FrameBand.Top + (float)(FrameBand.Height * piece / FrameTile));
            FixtureArt.Draw(
                context, frame.File, a + along * (from + piece / 2) + inward * (FrameWidth / 2), FrameWidth, piece,
                along.AngleDeg - 90, flipX: true, part: part);
        }
        using var line = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, context.Cell * 0.025f),
            Color = new SKColor(14, 10, 8, 220),
        };
        var p = context.Pixels(a + inward * FrameWidth);
        var q = context.Pixels(b + inward * FrameWidth);
        context.Canvas.DrawLine(p, q, line);
    }

    /// <summary>As tampas abertas, em pé na beirada do lado escolhido.</summary>
    private static void PaintLids(PaintContext context, PitPiece pit, TrapArt frame, double side, SKPath union)
    {
        var direction = Vec2.FromAngle(side);
        foreach (var box in pit.Cells.Where(b => b.Width > 0.94 && b.Height > 0.94))
        {
            var alongSide = Math.Abs(box.Along.Dot(direction)) > 0.7;
            double deep = alongSide ? box.Width : box.Height, broad = alongSide ? box.Height : box.Width;
            var outside = box.Center + direction * (deep / 2 + 0.08);
            var free = new[] { 0.0, -0.3, 0.3 }.All(offset =>
            {
                var probe = outside + direction.Perp * (offset * broad);
                return !union.Contains((float)probe.X, (float)probe.Y);
            });
            if (!free) continue;
            FixtureArt.Draw(
                context, frame.File, box.Center + direction * (deep / 2 - 0.14), 0.245, broad * 0.92, side,
                part: Lid, shadow: true);
        }
    }
}
