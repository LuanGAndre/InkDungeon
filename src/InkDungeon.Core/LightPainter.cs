using SkiaSharp;

namespace InkDungeon.Core;

/// <summary>
/// A luz por cima do mapa pronto: a sombra que as paredes jogam no chão, a escuridão com os clarões das fontes de
/// luz, e os textos por cima de tudo.
/// </summary>
internal static class LightPainter
{
    private const byte ShadowAlpha = 120;
    private const double MaxShadow = 5;

    // O que acende sozinho: pedaço do id da peça, alcance em quadrados e cor.
    private static readonly (string Part, double Radius, string Color)[] Fires =
    [
        ("wall-torch", 4, "#FFB45A"), ("fireplace", 5, "#FF9440"), ("brazier", 4.5, "#FF9A48"),
        ("braseiro-apagado", 0, "#000000"), ("braseiro", 4.5, "#FF9A48"), ("camp-fire", 5, "#FF9440"),
        ("fogueira", 5, "#FF9440"), ("lareira", 5, "#FF9440"), ("candel", 2.8, "#FFD08A"), ("candle", 2.2, "#FFD08A"),
        ("velas", 2.2, "#FFD08A"), ("lamp-post", 4, "#FFDC96"), ("lampiao", 3.5, "#FFDC96"),
        ("arandela", 3.5, "#FFC878"), ("lantern", 3, "#FFD08A"), ("lanterna-caida", 1.5, "#FFD08A"),
    ];

    /// <summary>A sombra das paredes, rente ao chão: vai por baixo das peças.</summary>
    public static void WallShadows(SKCanvas canvas, FreeSketch sketch, SKPath floor, int size)
    {
        var length = Math.Min(sketch.Lighting.ShadowLength, MaxShadow);
        if (length <= 0) return;

        // O chão que fica a menos de "length" da parede, do lado de onde vem a sombra: o chão menos ele mesmo
        // empurrado na direção em que a sombra cai.
        var fall = Vec2.FromAngle(sketch.Lighting.SunAngle) * (length * size);
        using var pushed = new SKPath();
        floor.Transform(SKMatrix.CreateTranslation((float)fall.X, (float)fall.Y), pushed);
        pushed.FillType = floor.FillType;
        using var shade = floor.Op(pushed, SKPathOp.Difference);
        if (shade is null || shade.IsEmpty) return;

        using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, size * 0.18f);
        using var paint = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, ShadowAlpha), MaskFilter = blur };
        canvas.Save();
        canvas.ClipPath(floor, SKClipOperation.Intersect, antialias: true);
        canvas.DrawPath(shade, paint);
        canvas.Restore();
    }

    private static IEnumerable<MapLight> Sources(FreeSketch sketch, MapLayout layout)
    {
        foreach (var light in sketch.Lights.Where(l => sketch.IsLayerShown(l.Layer))) yield return light;
        if (!sketch.Lighting.FiresShine) yield break;
        foreach (var piece in layout.Pieces.OfType<DecorPiece>())
        {
            if (piece.Buried || piece.Sources.Count == 0 || piece.Sources[0].Prop is not { } prop) continue;
            var fire = Fires.FirstOrDefault(f => prop.Contains(f.Part, StringComparison.Ordinal));
            if (fire.Radius <= 0) continue;
            var at = Inside(sketch.Map, piece);
            yield return new MapLight(at.X, at.Y, fire.Radius, fire.Color, 0.8);
        }
    }

    // Numa peça de parede, as costas dizem de que lado fica a sala: numa parede fina há chão dos dois.
    private static Vec2 Inside(FloorMap map, DecorPiece piece)
    {
        if (piece.Definition is not { Anchor: DecorAnchor.Wall or DecorAnchor.WallMount }) return piece.Center;
        var inward = Vec2.FromAngle(piece.FrameAngle + 90);
        for (var step = 0.0; step <= 0.8; step += 0.05)
            if (map.IsFloor(piece.Anchor + inward * step))
                return piece.Anchor + inward * (step + 0.2);
        return piece.Center;
    }

    /// <summary>A escuridão e os clarões, por cima das peças. Sem escuridão, as luzes postas à mão ainda tingem.</summary>
    public static void Light(SKCanvas canvas, FreeSketch sketch, MapLayout layout, int size)
    {
        var darkness = Math.Clamp(sketch.Lighting.Darkness, 0, 1);
        var sight = new LightSight(sketch, layout);
        var sources = new List<(MapLight Light, MapLight Shown, SKPath Reach)>();
        foreach (var light in Sources(sketch, layout))
        {
            if (sight.Source(new Vec2(light.X, light.Y)) is not { } at) continue;
            using var builder = new SKPathBuilder();
            builder.AddPoly(
                sight.From(at, light.Radius).Select(p => new SKPoint((float)(p.X * size), (float)(p.Y * size))).ToArray(),
                close: true);
            sources.Add((light, light with { X = at.X, Y = at.Y }, builder.Detach()));
        }
        var area = new SKRect(0, 0, sketch.Width * size, sketch.Height * size);

        if (darkness > 0)
        {
            canvas.SaveLayer();
            using (var night = new SKPaint { Color = Parse(sketch.Lighting.Shade).WithAlpha((byte)(235 * darkness)) })
                canvas.DrawRect(area, night);
            // Cada luz fura a escuridão.
            foreach (var (_, light, reach) in sources)
                Disc(canvas, light, reach, size,
                    SKColors.Black.WithAlpha((byte)(255 * Math.Clamp(light.Intensity, 0, 1))), SKBlendMode.DstOut);
            canvas.Restore();
        }

        // O tom quente de cada fonte. De dia, só as postas à mão aparecem: as do mapa sumiriam no claro.
        foreach (var (given, light, reach) in sources)
        {
            var strength = darkness > 0 ? 0.2 + 0.25 * darkness
                : sketch.Lights.Any(l => ReferenceEquals(l, given)) ? 0.28 : 0;
            if (strength > 0)
                Disc(canvas, light, reach, size,
                    Parse(light.Color).WithAlpha((byte)(255 * Math.Clamp(strength * light.Intensity, 0, 1))),
                    SKBlendMode.Screen);
        }
        foreach (var (_, _, reach) in sources) reach.Dispose();
    }

    private static void Disc(
        SKCanvas canvas, MapLight light, SKPath reach, int size, SKColor color, SKBlendMode blend)
    {
        var center = new SKPoint((float)(light.X * size), (float)(light.Y * size));
        var radius = (float)(light.Radius * size);
        using var glow = SKShader.CreateRadialGradient(
            center, radius, [color, color.WithAlpha((byte)(color.Alpha * 0.6)), color.WithAlpha(0)], [0f, 0.45f, 1f],
            SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = glow, BlendMode = blend, IsAntialias = true };
        canvas.Save();
        canvas.ClipPath(reach, SKClipOperation.Intersect, antialias: true);
        canvas.DrawCircle(center, radius, paint);
        canvas.Restore();
    }

    public static void Labels(SKCanvas canvas, FreeSketch sketch, int size)
    {
        foreach (var label in sketch.Labels.Where(l => sketch.IsLayerShown(l.Layer)))
        {
            using var face = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
            using var font = new SKFont(face, (float)(Math.Clamp(label.Size, 0.3, 12) * size));
            var lines = label.Text.Split('\n');
            var height = font.Size * 1.15f;
            var top = (float)(label.Y * size) - height * (lines.Length - 1) / 2 + font.Size * 0.35f;
            using var rim = new SKPaint
            {
                IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(2, font.Size * 0.14f),
                StrokeJoin = SKStrokeJoin.Round, Color = new SKColor(12, 8, 4, 220),
            };
            using var ink = new SKPaint { IsAntialias = true, Color = Parse(label.Color) };
            for (var i = 0; i < lines.Length; i++)
            {
                var (x, y) = ((float)(label.X * size), top + i * height);
                canvas.DrawText(lines[i], x, y, SKTextAlign.Center, font, rim);
                canvas.DrawText(lines[i], x, y, SKTextAlign.Center, font, ink);
            }
        }
    }

    private static SKColor Parse(string text) => SKColor.TryParse(text, out var color) ? color : SKColors.White;
}
