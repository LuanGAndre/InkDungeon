using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>Como a arte de uma peça solta é posta.</summary>
internal enum FixtureArtMode
{
    /// <summary>Como o tipo manda (<see cref="ArtBrush.DrawTrap"/>), girada pelo ângulo da peça.</summary>
    AsBefore,

    /// <summary>A parte visível da arte no tamanho da peça, girada.</summary>
    Fitted,

    /// <summary>A imagem do usuário, sem girar nem mudar de tamanho.</summary>
    Native,

    /// <summary>O X do mestre.</summary>
    Marker,
}

public sealed partial class ObjectPiece
{
    internal FixtureArtMode ArtMode { get; init; }

    internal override void Paint(PaintContext context, PieceLayer layer)
    {
        if (context.Tileset is null)
        {
            base.Paint(context, layer);
            return;
        }
        if (Profile?.Art is not { } art)
        {
            FixtureArt.Mark(context, Center, 0.7);
            return;
        }

        var box = new OrientedBox(Center, Width, Height, AngleDeg);
        switch (ArtMode)
        {
            case FixtureArtMode.Fitted:
                FixtureArt.OnFloor(context, [box], () =>
                {
                    if (!FixtureArt.Draw(context, art.File, Center, Width, Height, AngleDeg, shadow: true))
                        FixtureArt.Mark(context, Center, 0.7);
                });
                break;

            default:
                FixtureArt.OnFloor(context, [box], () =>
                {
                    var at = context.Pixels(Center);
                    context.Canvas.Save();
                    context.Canvas.RotateDegrees((float)AngleDeg, at.X, at.Y);
                    context.Brush.DrawTrap(art, at.X, at.Y);
                    context.Canvas.Restore();
                });
                break;
        }
    }
}

public sealed partial class StairsPiece
{
    internal override void Paint(PaintContext context, PieceLayer layer)
    {
        if (context.Tileset is not { } tileset)
        {
            base.Paint(context, layer);
            return;
        }

        // A saída é uma escada clara que sobe para um vão de luz do dia, entre dois batentes de
        // pedra: nada que pareça um alçapão ou um fosso, e bem diferente da pedra escura da entrada.
        var exitStairs = Type == Tile.Exit ? context.ArtFile(FixtureArt.ExitStairs) : null;
        var file = exitStairs ?? tileset.ImageFor(Type);
        if (file is null)
        {
            base.Paint(context, layer);
            return;
        }

        var box = new OrientedBox(Center, Width, Height, AngleDeg);
        FixtureArt.OnFloor(context, [box], () =>
        {
            if (exitStairs is not null) PaintExit(context, exitStairs);
            else if (!FixtureArt.Draw(context, file, Center, Width, Height, AngleDeg, shadow: true))
                base.Paint(context, layer);
        });
    }

    /// <summary>
    /// Do chão para cima: a claridade em volta, os degraus, o sol batendo neles, o vão de luz no
    /// fundo e os batentes. Os batentes afinam com a largura, para caber num corredor de 1.
    /// </summary>
    private void PaintExit(PaintContext context, string stairs)
    {
        var jamb = Math.Clamp(Width * 0.14, 0.1, 0.2);
        var inner = Width - 2 * jamb;
        var cell = context.Cell;
        Vec2 At(double x, double y) => FixtureShapes.Point(Center, AngleDeg, x, y);

        var glow = context.Pixels(At(0, -Height * 0.25));
        var radius = (float)(Math.Max(Width, Height) * 0.9 * cell);
        var canvas = context.Canvas;
        using (var light = new SKPaint
               {
                   IsAntialias = true,
                   Shader = SKShader.CreateRadialGradient(
                       glow, radius, new SKColor[] { new(255, 228, 150, 120), new(255, 228, 150, 0) },
                       new float[] { 0, 1 }, SKShaderTileMode.Clamp),
               })
        {
            // A claridade fica só no chão: a escada é pintada por cima das paredes, que a luz não tinge.
            canvas.Save();
            canvas.ClipPath(context.Floor, SKClipOperation.Intersect, antialias: true);
            using var pen = new SKPaint
            {
                Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round,
                StrokeWidth = (float)(2 * context.Options.WallHalf * cell),
            };
            using var band = pen.GetFillPath(context.Floor);
            if (band is not null) canvas.ClipPath(band, SKClipOperation.Difference, antialias: true);
            canvas.DrawCircle(glow, radius, light);
            canvas.Restore();
        }

        FixtureArt.Draw(context, stairs, Center, inner + 0.02, Height, AngleDeg, shadow: true);

        // Sem parede atrás (no meio da sala), um vão com batentes ficaria solto no chão: aí só os
        // degraus claros com o sol batendo.
        var backward = Vec2.FromAngle(AngleDeg - 90);
        var walled = !context.Sketch.Map.IsFloor(Center) ||
                     context.Sketch.Map.Raycast(
                         Center, backward, Height / 2 + context.Options.WallHalf + 0.2) is not null;

        var center = context.Pixels(Center);
        canvas.Save();
        canvas.Translate(center.X, center.Y);
        canvas.RotateDegrees((float)AngleDeg);
        float halfWidth = (float)(inner * cell / 2), halfDepth = (float)(Height * cell / 2);
        var door = (float)(Math.Min(0.24, Height * 0.22) * cell);

        // O sol nos degraus de cima.
        using (var shine = new SKPaint
               {
                   IsAntialias = true,
                   BlendMode = SKBlendMode.Screen,
                   Shader = SKShader.CreateLinearGradient(
                       new SKPoint(0, -halfDepth), new SKPoint(0, halfDepth * 0.5f),
                       new SKColor[] { new(255, 244, 205, 215), new(255, 244, 205, 0) }, new float[] { 0, 1 },
                       SKShaderTileMode.Clamp),
               })
            canvas.DrawRect(new SKRect(-halfWidth, -halfDepth, halfWidth, halfDepth), shine);
        if (!walled)
        {
            canvas.Restore();
            return;
        }

        // O vão no fundo, claro como o dia lá fora.
        using (var day = new SKPaint
               {
                   IsAntialias = true,
                   Shader = SKShader.CreateLinearGradient(
                       new SKPoint(0, -halfDepth), new SKPoint(0, -halfDepth + door),
                       new SKColor[] { new(255, 253, 242), new(255, 238, 178), new(255, 222, 136, 150) },
                       new float[] { 0, 0.55f, 1 }, SKShaderTileMode.Clamp),
               })
            canvas.DrawRect(new SKRect(-halfWidth, -halfDepth, halfWidth, -halfDepth + door), day);
        using (var sill = new SKPaint
               {
                   IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, cell * 0.035f),
                   Color = new SKColor(70, 50, 24, 210),
               })
            canvas.DrawLine(-halfWidth, -halfDepth + door, halfWidth, -halfDepth + door, sill);
        canvas.Restore();

        var postDepth = Math.Min(0.46, Height * 0.45);
        var posts = context.ArtFile(FixtureArt.ExitPosts);
        foreach (var (side, from, to) in ((int, float, float)[])[(-1, 0f, 0.162f), (1, 0.838f, 1f)])
        {
            var at = At(side * (Width - jamb) / 2, -(Height - postDepth) / 2);
            // A peça traz os dois batentes nas pontas; cada um vai para um canto do fundo.
            if (posts is not null &&
                FixtureArt.Draw(
                    context, posts, at, jamb, postDepth, AngleDeg, part: new SKRect(from, 0, to, 1), shadow: true))
                continue;
            using var stone = new SKPaint { IsAntialias = true, Color = new SKColor(196, 172, 122) };
            using var shape = context.ToPixels(new OrientedBox(at, jamb, postDepth, AngleDeg).Corners());
            canvas.DrawPath(shape, stone);
        }
    }
}

public sealed partial class PitPiece
{
    internal override void Paint(PaintContext context, PieceLayer layer)
    {
        if (context.Tileset is null || Profile.Art is not { } art)
        {
            base.Paint(context, layer);
            return;
        }
        FixtureArt.OnFloor(context, Footprint(), () =>
        {
            if (!PaintArt(context, art)) base.Paint(context, layer);
        });
    }

    private bool PaintArt(PaintContext context, TrapArt art)
    {
        switch (Look)
        {
            case PitLook.Stairwell:
                return context.ArtFile(FixtureArt.Stairwell) is { } well
                    ? FixtureArt.Draw(context, well, Center, Length, Width, AngleDeg, flipY: FlipLid)
                    : FixtureArt.Draw(context, art.File, Center, Length, Width, AngleDeg);

            case PitLook.StairBlock:
                return context.ArtFile(FixtureArt.StairBlock) is { } block
                    ? FixtureArt.Draw(context, block, Center, Length, Width, AngleDeg)
                    : FixtureArt.Draw(context, art.File, Center, Length, Width, AngleDeg);

            case PitLook.DoubleTrapdoor:
            {
                // Dobradiças para fora: a folha da esquerda é a arte espelhada.
                var along = Vec2.FromAngle(AngleDeg) * (Length / 4);
                var left = FixtureArt.Draw(
                    context, art.File, Center - along, Length / 2, Width, AngleDeg, flipX: true);
                var right = FixtureArt.Draw(context, art.File, Center + along, Length / 2, Width, AngleDeg);
                return left && right;
            }

            case PitLook.Hole when FrameProfile?.Art is { } frame:
                FixtureHolePainter.Paint(context, this, frame);
                return true;

            default:
                return FixtureArt.Draw(context, art.File, Center, Length, Width, AngleDeg);
        }
    }
}
