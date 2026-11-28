using SkiaSharp;

namespace DungeonPainter.Core;

public sealed partial class FencePiece
{
    /// <summary>Barras no fundo da rocha: ficam no desenho (para dar para apagar), mas não são pintadas.</summary>
    internal bool HiddenInArt { get; init; }

    internal override void Paint(PaintContext context, PieceLayer layer)
    {
        if (HiddenInArt) return;
        if (context.Tileset is null || layer != Layer || !BarrierArt.TryPaint(context, this))
            base.Paint(context, layer);
    }
}

/// <summary>
/// As cercas com a arte. Barras com espinhos: uma faixa que se repete sem emenda em cada lado, com
/// um poste em cada barra pintada. Grades: um varão fino com o topo das barras de ferro ao longo
/// dele, como uma grade vista de cima. Barricadas: estacas apontando para um lado, presas num tronco
/// deitado. Tudo com uma sombra leve por baixo.
/// </summary>
internal static class BarrierArt
{
    private const string Spikes =
        "1|Decor/Restraints_and_Torture/Torture_Devices/Parts/Rack_Spikes_Metal_Gray_A1_1x1.png";
    private const string Railing =
        "2|Structures/Building/Railings_and_Fences/Railings/Metal/Paths/Railing_Metal_Gray_A_Path.png";
    private const string Log = "2|Structures/Building/Palisades/Palisade_Plank_Wood_Dark_B1_2x1.png";

    private static readonly string[] Stakes =
    [
        "1|Combat/Barricades/Spike_Wood_Dark_A1_1x2.png", "1|Combat/Barricades/Spike_Wood_Dark_A2_1x2.png",
        "1|Combat/Barricades/Spike_Wood_Dark_A3_1x2.png", "1|Combat/Barricades/Spike_Wood_Dark_A4_1x2.png",
    ];

    /// <summary>Um recorte da arte e como ele é desenhado.</summary>
    /// <param name="Source">O retângulo na arte original, em pixels a 200 por quadrado.</param>
    /// <param name="AnchorX">A coluna da arte que fica no poste.</param>
    /// <param name="AnchorY">A linha da arte que fica em cima do traçado.</param>
    /// <param name="Scale">O tamanho em relação à arte original.</param>
    private sealed record Cut(SKRectI Source, float AnchorX, float AnchorY, float Scale);

    // Um período da fileira de espinhos e a ponta da própria barra, que faz o poste.
    private static readonly Cut SpikeStrip = new(new SKRectI(41, 84, 71, 118), 41, 100.5f, 1.8f);
    private static readonly Cut SpikePost = new(new SKRectI(4, 84, 22, 118), 13, 100.5f, 1.94f);

    // A grade vista de cima: um varão fino (o do corrimão de ferro), com o topo redondo de cada
    // barra desenhado em cima, e um mais grosso em cada poste.
    private static readonly Cut GrateStrip = new(new SKRectI(0, 90, 400, 110), 0, 100, 0.9f);

    private const double BarStep = 0.24;      // as barras da grade, uma a cada tanto
    private const double BarRadius = 0.062;   // o topo de uma barra, em quadrados
    private const double PostRadius = 0.11;   // o de um poste

    private static readonly Cut LogStrip = new(new SKRectI(4, 74, 396, 126), 4, 100, 0.5f);
    private static readonly Cut Stake = new(new SKRectI(70, 30, 140, 380), 104, 285, 0.4f);

    private const double StakeStep = 0.3;  // uma estaca a cada tanto
    private const double StakeTip = 0.42;  // até onde a ponta vai, a partir do tronco

    private sealed record Sprite(SKImage Image, SKPoint Anchor) : IDisposable
    {
        public void Dispose() => Image.Dispose();
    }

    /// <summary>Pinta com a arte; falso se faltar algum arquivo (aí valem as cores chapadas).</summary>
    public static bool TryPaint(PaintContext context, FencePiece piece)
    {
        var loaded = new List<Sprite>();
        try
        {
            Sprite? Load(string path, Cut cut)
            {
                if (SpriteOf(context, path, cut) is not { } sprite) return null;
                loaded.Add(sprite);
                return sprite;
            }

            if (piece.Style == FenceStyle.Stakes)
            {
                var log = Load(Log, LogStrip);
                var stakes = Stakes.Select(s => Load(s, Stake)).ToList();
                if (log is null || stakes.Any(s => s is null)) return false;
                InShadow(context, piece, () => Palisade(context, piece, log, stakes!));
                return true;
            }

            if (piece.Style == FenceStyle.Grate)
            {
                if (Load(Railing, GrateStrip) is not { } rail) return false;
                InShadow(context, piece, () => Grating(context, piece, rail));
                return true;
            }

            var strip = Load(Spikes, SpikeStrip);
            var post = Load(Spikes, SpikePost);
            if (strip is null || post is null) return false;
            InShadow(context, piece, () => Rails(context, piece, strip, post));
            return true;
        }
        finally
        {
            foreach (var sprite in loaded) sprite.Dispose();
        }
    }

    // Uma camada só para a cerca toda, para a sombra não se somar onde as partes se sobrepõem.
    private static void InShadow(PaintContext context, FencePiece piece, Action paint)
    {
        var points = piece.Runs.SelectMany(r => r.Points).Select(context.Pixels).ToList();
        var margin = context.Pixels(0.8);
        var bounds = new SKRect(
            points.Min(p => p.X) - margin, points.Min(p => p.Y) - margin,
            points.Max(p => p.X) + margin, points.Max(p => p.Y) + margin);

        float cell = context.Cell;
        using var shadow = SKImageFilter.CreateDropShadow(
            cell * 0.03f, cell * 0.05f, cell * 0.035f, cell * 0.035f, new SKColor(0, 0, 0, 150));
        using var layer = new SKPaint { ImageFilter = shadow };
        context.Canvas.SaveLayer(bounds, layer);
        paint();
        context.Canvas.Restore();
    }

    private static IEnumerable<(Vec2 A, Vec2 B)> SidesOf(FenceRun run)
    {
        var count = run.Closed ? run.Points.Count : run.Points.Count - 1;
        for (var i = 0; i < count; i++) yield return (run.Points[i], run.Points[(i + 1) % run.Points.Count]);
    }

    // Meia largura, ao longo da barra, do que fecha a ponta: o poste de espinhos, o de uma grade e o
    // tronco de uma barricada (que não tem poste).
    private const double SpikePostHalf = 0.087;
    private const double LogEnd = 0;
    private const double PostPast = 0.05;     // o quanto um poste pode passar da face da parede

    /// <summary>
    /// Os trechos como são pintados. A ponta de um trecho presa na parede fica na linha dela, no meio
    /// da faixa pintada: um poste centrado ali atravessaria a parede para dentro da sala. Então, só na
    /// arte, a ponta recua ao longo da barra até o poste passar no máximo 0,05 da face de dentro.
    /// </summary>
    private static List<FenceRun> Seated(PaintContext context, FencePiece piece, double postHalf)
    {
        var map = context.Sketch.Map;
        var depth = context.Options.WallHalf - PostPast + postHalf;
        return piece.Runs.Select(run =>
        {
            if (run.Closed || run.Points.Count < 2) return run;
            var points = run.Points.ToList();
            foreach (var (end, inner) in new[] { (0, 1), (points.Count - 1, points.Count - 2) })
            {
                if (map.DistanceToWall(points[end], 0.05) >= 0.03 ||
                    map.NearestWall(points[end], 0.1) is not { } wall) continue;
                var into = points[inner] - points[end];
                var slant = Math.Max(0.5, Math.Abs(into.Unit.Dot(wall.Inward)));
                var pull = Math.Min(into.Length - 0.1, depth / slant);
                if (pull > 0) points[end] += into.Unit * pull;
            }
            return new FenceRun(points, false);
        }).ToList();
    }

    private static void Rails(PaintContext context, FencePiece piece, Sprite strip, Sprite post)
    {
        var runs = Seated(context, piece, SpikePostHalf);
        foreach (var run in runs)
            foreach (var (a, b) in SidesOf(run))
                Strip(context.Canvas, strip, context.Pixels(a), context.Pixels(b), 0.5f, 0.5f);

        foreach (var (run, i) in Posts(runs))
        {
            // O poste fica no meio da quina. A arte dele é a ponta esquerda de uma barra: nas duas
            // pontas soltas ela olha para dentro, para as duas saírem iguais.
            var (at, n) = (run.Points[i], run.Points.Count);
            var direction = Vec2.Zero;
            if (run.Closed || i > 0) direction += (at - run.Points[(i + n - 1) % n]).Unit;
            if (run.Closed || i < n - 1) direction += (run.Points[(i + 1) % n] - at).Unit;
            if (direction.Length < 0.2 && i > 0) direction = (at - run.Points[i - 1]).Unit;
            if (!run.Closed && i == n - 1) direction = -direction;
            Stamp(context.Canvas, post, context.Pixels(at), (float)direction.AngleDeg);
        }
    }

    private static void Grating(PaintContext context, FencePiece piece, Sprite rail)
    {
        var runs = Seated(context, piece, PostRadius);
        foreach (var run in runs)
        {
            foreach (var (a, b) in SidesOf(run))
            {
                Strip(context.Canvas, rail, context.Pixels(a), context.Pixels(b), 0, 0);
                // Os topos das barras, repartidos por igual entre os postes das pontas.
                var count = Math.Max(1, (int)Math.Round(Vec2.Distance(a, b) / BarStep));
                for (var k = 1; k < count; k++)
                    IronTop(context.Canvas, context.Pixels(Vec2.Lerp(a, b, (double)k / count)),
                        context.Pixels(BarRadius));
            }
        }

        foreach (var (run, i) in Posts(runs))
        {
            var at = context.Pixels(run.Points[i]);
            IronTop(context.Canvas, at, context.Pixels(PostRadius));
            IronTop(context.Canvas, at, context.Pixels(PostRadius * 0.5));
        }
    }

    // O topo de uma barra de ferro visto de cima: um disco escuro com um brilho no alto à esquerda.
    private static void IronTop(SKCanvas canvas, SKPoint at, float radius)
    {
        using var shine = SKShader.CreateRadialGradient(
            new SKPoint(at.X - radius * 0.35f, at.Y - radius * 0.4f), radius * 1.4f,
            [new SKColor(142, 142, 148), new SKColor(66, 67, 72), new SKColor(32, 32, 36)], [0f, 0.5f, 1f],
            SKShaderTileMode.Clamp);
        using var fill = new SKPaint { IsAntialias = true, Shader = shine };
        canvas.DrawCircle(at, radius, fill);
        using var edge = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, radius * 0.3f),
            Color = new SKColor(12, 12, 14),
        };
        canvas.DrawCircle(at, radius, edge);
    }

    // Cada poste uma vez só (onde dois trechos se encontram, o primeiro).
    private static IEnumerable<(FenceRun Run, int Index)> Posts(IReadOnlyList<FenceRun> runs)
    {
        var placed = new List<Vec2>();
        var spots = new BarrierGrid(1);
        foreach (var run in runs)
        {
            for (var i = 0; i < run.Points.Count; i++)
            {
                var at = run.Points[i];
                if (spots.Near(at, 0.1).Any(j => Vec2.DistanceSquared(placed[j], at) < 0.01)) continue;
                spots.Add(placed.Count, at);
                placed.Add(at);
                yield return (run, i);
            }
        }
    }

    private static void Palisade(PaintContext context, FencePiece piece, Sprite log, IReadOnlyList<Sprite?> stakes)
    {
        var seed = context.Options.Seed;
        foreach (var (foot, outward) in StakeSpots(context.Sketch.Map, piece))
        {
            var roll = PlacementContext.StableHash(seed, foot, "estaca");
            var tilt = (int)(roll % 15) - 7;
            Stamp(
                context.Canvas, stakes[(int)((roll >> 8) % (ulong)stakes.Count)]!, context.Pixels(foot),
                (float)(outward.AngleDeg + 90 + tilt));
        }

        // O tronco por cima do pé das estacas; nas emendas passa um pouco, para não abrir fresta.
        var overlap = context.Pixels(0.05);
        foreach (var run in Seated(context, piece, LogEnd))
        {
            var sides = SidesOf(run).ToList();
            for (var i = 0; i < sides.Count; i++)
            {
                var joinsBefore = run.Closed || i > 0;
                var joinsAfter = run.Closed || i < sides.Count - 1;
                Strip(
                    context.Canvas, log, context.Pixels(sides[i].A), context.Pixels(sides[i].B),
                    joinsBefore ? overlap : 0, joinsAfter ? overlap : 0);
            }
        }
    }

    /// <summary>
    /// Onde vai cada estaca (o pé no tronco) e para onde aponta. Nenhuma entra na rocha, atravessa um
    /// tronco da própria barricada nem cruza outra estaca (por dentro de uma quina ou de um T).
    /// </summary>
    internal static List<(Vec2 Foot, Vec2 Outward)> StakeSpots(FloorMap map, FencePiece piece)
    {
        var rails = piece.Runs.SelectMany(SidesOf).ToList();
        var railGrid = new BarrierGrid(2);
        for (var i = 0; i < rails.Count; i++) railGrid.Add(i, rails[i].A, rails[i].B);
        var spots = new List<(Vec2 Foot, Vec2 Outward)>();
        var stakeGrid = new BarrierGrid(1);
        foreach (var (a, b) in rails)
        {
            var length = Vec2.Distance(a, b);
            if (length < 0.05) continue;
            var outward = BarrierFacing.Left(a, b);
            var count = Math.Max(1, (int)Math.Round(length / StakeStep));
            for (var k = 0; k < count; k++)
            {
                var foot = Vec2.Lerp(a, b, (k + 0.5) / count);
                var tip = foot + outward * StakeTip;
                if (!map.IsFloor(tip) || map.DistanceToWall(foot, 0.1) < 0.09) continue;
                // O pé fica no próprio tronco: só a ponta, mais adiante, não pode cruzar nada.
                var start = foot + outward * 0.08;
                if (railGrid.Near(start, tip, 0.05)
                        .Any(i => Geo.SegmentsCross(start, tip, rails[i].A, rails[i].B)) ||
                    stakeGrid.Near(foot, tip, 0.1).Any(i => Geo.SegmentDistance(
                        start, tip, spots[i].Foot + spots[i].Outward * 0.08,
                        spots[i].Foot + spots[i].Outward * StakeTip) < 0.07))
                    continue;
                stakeGrid.Add(spots.Count, foot, tip);
                spots.Add((foot, outward));
            }
        }
        return spots;
    }

    /// <summary>A faixa repetida de a até b, num número inteiro de períodos.</summary>
    private static void Strip(SKCanvas canvas, Sprite strip, SKPoint a, SKPoint b, float before, float after)
    {
        var length = SKPoint.Distance(a, b);
        if (length < 0.5f) return;
        var tile = strip.Image;
        var periods = Math.Max(1, (int)Math.Round(length / tile.Width));
        var stretch = length / (periods * tile.Width);
        var up = strip.Anchor.Y;

        using var shader = SKShader.CreateImage(
            tile, SKShaderTileMode.Repeat, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear),
            SKMatrix.CreateScaleTranslation(stretch, 1, 0, -up));
        using var paint = new SKPaint { IsAntialias = true, Shader = shader };
        canvas.Save();
        canvas.Translate(a);
        canvas.RotateDegrees(MathF.Atan2(b.Y - a.Y, b.X - a.X) * (180 / MathF.PI));
        canvas.DrawRect(new SKRect(-before, -up, length + after, tile.Height - up), paint);
        canvas.Restore();
    }

    private static void Stamp(SKCanvas canvas, Sprite sprite, SKPoint at, float degrees)
    {
        canvas.Save();
        canvas.Translate(at);
        canvas.RotateDegrees(degrees);
        canvas.DrawImage(sprite.Image, -sprite.Anchor.X, -sprite.Anchor.Y, new SKSamplingOptions(SKFilterMode.Linear));
        canvas.Restore();
    }

    private static Sprite? SpriteOf(PaintContext context, string catalogPath, Cut cut)
    {
        if (context.ArtFile(catalogPath) is not { } file) return null;
        var source = context.Brush.Source(file);
        var unit = Math.Min(source.Width, source.Height) / 200f; // arte de outra resolução também vale
        var area = new SKRect(
            cut.Source.Left * unit, cut.Source.Top * unit, cut.Source.Right * unit, cut.Source.Bottom * unit);

        var pixels = cut.Scale * context.Cell / 200f;
        var width = Math.Max(1, (int)MathF.Round(cut.Source.Width * pixels));
        var height = Math.Max(1, (int)MathF.Round(cut.Source.Height * pixels));
        var anchor = new SKPoint(
            (cut.AnchorX - cut.Source.Left) * width / cut.Source.Width,
            (cut.AnchorY - cut.Source.Top) * height / cut.Source.Height);
        return new Sprite(Crop(source, area, width, height), anchor);
    }

    // Recorta na resolução do arquivo e reduz por metades antes do filtro final, para não serrilhar.
    private static SKImage Crop(SKImage source, SKRect area, int width, int height)
    {
        var info = new SKImageInfo(
            Math.Max(1, (int)MathF.Round(area.Width)), Math.Max(1, (int)MathF.Round(area.Height)),
            SKColorType.Rgba8888, SKAlphaType.Premul);
        var current = new SKBitmap(info);
        try
        {
            using (var canvas = new SKCanvas(current))
            {
                canvas.Clear(SKColors.Transparent);
                canvas.DrawImage(
                    source, area, SKRect.Create(info.Width, info.Height), new SKSamplingOptions(SKFilterMode.Nearest));
            }
            while (current.Width / 2 >= width && current.Height / 2 >= height)
                Replace(ref current, current.Width / 2, current.Height / 2, new SKSamplingOptions(SKFilterMode.Linear));
            if (current.Width != width || current.Height != height)
                Replace(ref current, width, height, new SKSamplingOptions(SKCubicResampler.Mitchell));
            return SKImage.FromBitmap(current)
                   ?? throw new InvalidOperationException("Não consegui preparar a arte da cerca.");
        }
        finally
        {
            current.Dispose();
        }
    }

    private static void Replace(ref SKBitmap bitmap, int width, int height, SKSamplingOptions sampling)
    {
        var resized = bitmap.Resize(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul), sampling)
            ?? throw new InvalidOperationException("Não consegui redimensionar a arte da cerca.");
        bitmap.Dispose();
        bitmap = resized;
    }
}
