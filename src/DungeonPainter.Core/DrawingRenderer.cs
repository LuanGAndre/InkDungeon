using SkiaSharp;

namespace DungeonPainter.Core;

public sealed record DrawingOptions
{
    public int CellSize { get; init; } = PngRenderer.DefaultTokenCellSize;

    /// <summary>Decide a distribuição das armadilhas sorteadas.</summary>
    public int Seed { get; init; }

    /// <summary>Porta onde um corredor entra numa sala.</summary>
    public bool AutomaticDoors { get; init; } = true;

    /// <summary>False não desenha entrada, saída, portas, baús nem armadilhas.</summary>
    public bool Objects { get; init; } = true;

    /// <summary>
    /// As mesmas opções que a tela de desenho usa, para as duas mostrarem as mesmas peças. Null = as
    /// da aparência do tileset, com <see cref="Seed"/> e <see cref="AutomaticDoors"/>.
    /// </summary>
    public PlacementOptions? Placement { get; init; }

    /// <summary>Alinha o contorno (construções) ou o deixa irregular (cavernas); o desenho não muda.</summary>
    public OutlineStyle Outline { get; init; }
}

public sealed record DrawingResult(byte[] Png, int CellSize, IReadOnlyList<string> Warnings);

/// <summary>Uma porta num ponto do desenho, com a rotação da barra em graus.</summary>
public sealed record DoorSpot(double X, double Y, double Angle);

/// <summary>Pinta um <see cref="FreeSketch"/> como battlemap, com a arte do tileset ou em cores chapadas.</summary>
public static class DrawingRenderer
{
    private static readonly SKColor FlatWall = new(58, 54, 62);
    private static readonly SKColor FlatFloor = new(214, 203, 180);
    private static readonly SKColor FlatCorridor = new(190, 180, 160);

    /// <param name="tileset">Null desenha em cores chapadas.</param>
    public static DrawingResult Render(FreeSketch sketch, Tileset? tileset = null, DrawingOptions? options = null)
    {
        var o = options ?? new DrawingOptions();
        sketch = sketch.Styled(o.Outline);
        var size = o.CellSize;
        if (size < 8) throw new ArgumentOutOfRangeException(nameof(options), "Use pelo menos 8 pixels por célula.");
        long width = (long)sketch.Width * size, height = (long)sketch.Height * size;
        if (width * height > MapBuilder.MaxPixels)
            throw new ArgumentException(
                $"A imagem teria {width * height / 1_000_000} megapixels (o limite é {MapBuilder.MaxPixels / 1_000_000}). " +
                "Diminua o mapa ou os pixels por célula.");

        var placement = PlacementFor(tileset, o);
        var layout = o.Objects ? PlacementEngine.Arrange(sketch, placement) : MapLayout.Empty;
        var missing = new List<string>();

        using var bitmap = new SKBitmap(new SKImageInfo((int)width, (int)height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        using (var brush = new ArtBrush(canvas, size, tileset?.PixelsPerCell ?? 200))
        using (var pieces = new PaintContext(canvas, brush, sketch, tileset, size, placement))
        {
            var all = SKRect.Create(width, height);
            PaintRock(canvas, brush, tileset, all);

            var geometry = sketch.Geometry;
            var scale = SKMatrix.CreateScale(size, size);
            using var floor = Scaled(geometry.Floor, scale);
            // O piso só muda embaixo de porta que aparece.
            using var rooms = Scaled(geometry.RoomsUnder(layout.Pieces.OfType<DoorPiece>()), scale);

            // A parede de caverna é vazada perto da linha: o piso avança um pouco por baixo dela.
            if (CaveAnchor(tileset) is not null)
            {
                using var under = Outline(floor, size * 0.3f);
                PaintGround(canvas, brush, under, tileset!.ImageFor(Tile.Corridor), FlatCorridor, all);
            }

            // O piso de corredor vai por baixo de todo o chão e o de sala por cima: onde os dois se
            // encontram, a borda suavizada de um não deixa a rocha aparecer.
            PaintGround(canvas, brush, floor, tileset?.ImageFor(Tile.Corridor), FlatCorridor, all);
            PaintGround(canvas, brush, rooms, tileset?.ImageFor(Tile.Floor), FlatFloor, all);
            if (tileset?.ShowGrid ?? true) PaintGrid(canvas, floor, sketch, size, tileset is null);
            PaintPieces(layout, pieces, underWalls: true);
            PaintWalls(canvas, brush, sketch, tileset, size);
            PaintPieces(layout, pieces, underWalls: false);
            missing.AddRange(pieces.Missing);
        }

        using var data = EncodePng(bitmap) ?? throw new InvalidOperationException("Não foi possível codificar o PNG.");
        var warnings = (tileset?.MissingFiles ?? []).Concat(missing)
            .Select(f => $"Arte não encontrada, usando cor chapada: {f}")
            .Concat((tileset?.UnreadableFiles ?? []).Select(f => $"Não consegui abrir a imagem, usando um X: {f}"))
            .Concat(layout.Errors.Select(e => $"Parte das peças não pôde ser arrumada: {e.Message}"))
            .Concat(FloorWarnings(sketch.Geometry))
            .ToList();
        return new DrawingResult(data.ToArray(), size, warnings);
    }

    /// <summary>O que a montagem do chão não conseguiu fazer; nada no caso normal.</summary>
    private static IEnumerable<string> FloorWarnings(SketchGeometry geometry)
    {
        if (geometry.CleanupError is not null)
            yield return "Não deu para limpar o contorno deste desenho: as paredes podem ter dentes ou degraus, " +
                         "e portas podem ter mudado de lugar.";
        if (geometry.SkippedSteps.Count > 0)
            yield return "Uma conta do chão falhou neste desenho: confira o piso (pode ter sobrado um pedaço " +
                         "apagado, ou piso de corredor dentro de uma sala).";
    }

    // Acima disto, a compressão normal leva mais de dez segundos num mapa grande com arte.
    private const long QuickPngPixels = 40_000_000;

    private static SKData? EncodePng(SKBitmap bitmap)
    {
        if ((long)bitmap.Width * bitmap.Height <= QuickPngPixels)
            return bitmap.Encode(SKEncodedImageFormat.Png, 100);
        // Continua sem perdas: o arquivo fica um quarto maior e sai umas três vezes mais rápido.
        using var pixels = bitmap.PeekPixels();
        return pixels.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 1));
    }

    private static SKPath Scaled(SKPath path, SKMatrix scale)
    {
        var copy = new SKPath();
        path.Transform(scale, copy);
        return copy;
    }

    private static void PaintRock(SKCanvas canvas, ArtBrush brush, Tileset? tileset, SKRect all)
    {
        if (tileset?.ImageFor(Tile.Wall) is { } rock)
        {
            canvas.DrawRect(all, brush.Texture(rock));
            using var shade = new SKPaint { Color = new SKColor(0, 0, 0, (byte)Math.Round(tileset.BackgroundShade * 255)) };
            canvas.DrawRect(all, shade);
        }
        else canvas.Clear(PngRenderer.Void);
    }

    private static void PaintGround(
        SKCanvas canvas, ArtBrush brush, SKPath area, string? texture, SKColor flat, SKRect all)
    {
        if (area.IsEmpty) return;
        canvas.Save();
        canvas.ClipPath(area, SKClipOperation.Intersect, antialias: true);
        if (texture is not null) canvas.DrawRect(all, brush.Texture(texture));
        else
        {
            using var paint = new SKPaint { Color = flat };
            canvas.DrawRect(all, paint);
        }
        canvas.Restore();
    }

    /// <summary>A grade de jogo, só sobre o chão.</summary>
    private static void PaintGrid(SKCanvas canvas, SKPath floor, FreeSketch sketch, int size, bool flat)
    {
        canvas.Save();
        canvas.ClipPath(floor, SKClipOperation.Intersect, antialias: false);
        using var paint = new SKPaint { Color = flat ? new SKColor(168, 157, 136) : new SKColor(0, 0, 0, 70) };
        for (var x = 1; x < sketch.Width; x++)
            canvas.DrawRect(SKRect.Create(x * size - 1, 0, 1, sketch.Height * size), paint);
        for (var y = 1; y < sketch.Height; y++)
            canvas.DrawRect(SKRect.Create(0, y * size - 1, sketch.Width * size, 1), paint);
        canvas.Restore();
    }

    /// <summary>A linha-âncora da parede de caverna escolhida, quando a arte dela existe.</summary>
    private static double? CaveAnchor(Tileset? tileset) =>
        tileset?.WallStrip is not null ? tileset.WallKind?.RockAnchor : null;

    /// <summary>A faixa de largura <paramref name="width"/> sobre a borda de uma área.</summary>
    private static SKPath Outline(SKPath area, float width)
    {
        using var pen = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeJoin = SKStrokeJoin.Round };
        return pen.GetFillPath(area) ?? new SKPath();
    }

    private static void PaintWalls(SKCanvas canvas, ArtBrush brush, FreeSketch sketch, Tileset? tileset, int size)
    {
        var strip = tileset?.WallStrip is { } file ? brush.Image(file) : null;

        // A parede de caverna tem um lado só: a borda nítida fica no chão e a rocha vai para fora.
        var cave = CaveAnchor(tileset) is { } anchor
            ? new StripOptions
            {
                Anchor = anchor, FloorEdge = StripEdge.Bottom,
                IsFloor = p => sketch.Map.IsFloor(new Vec2(p.X, p.Y)),
            }
            : null;
        canvas.Save();
        if (cave is not null)
        {
            // A rocha de um contorno não cobre o chão vizinho. Um recorte só para todos: recortar um a
            // um pelo mapa inteiro é lento num mapa grande.
            using var band = WallStrip.RockAndBand(sketch.Geometry.Floor);
            using var clip = Scaled(band, SKMatrix.CreateScale(size, size));
            canvas.ClipPath(clip, SKClipOperation.Intersect, antialias: true);
        }

        foreach (var loop in sketch.Map.Loops)
        {
            var contour = loop.Select(v => v.ToSKPoint()).ToList();
            if (strip is not null)
            {
                WallStrip.Draw(canvas, contour, strip, size, cave);
                continue;
            }

            using var builder = new SKPathBuilder();
            builder.AddPoly(contour.Select(p => new SKPoint(p.X * size, p.Y * size)).ToArray(), close: true);
            using var path = builder.Detach();
            using var pen = new SKPaint
            {
                IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(2, size * 0.28f),
                Color = FlatWall, StrokeJoin = SKStrokeJoin.Miter,
            };
            canvas.DrawPath(path, pen);
        }
        canvas.Restore();
    }

    // ---------- Peças ----------

    /// <summary>
    /// As opções do motor para pintar: as pedidas (ou as da aparência do tileset), com a arte do
    /// tileset valendo para os nomes que ele conhece.
    /// </summary>
    internal static PlacementOptions PlacementFor(Tileset? tileset, DrawingOptions o)
    {
        var options = o.Placement
            ?? (tileset?.Style is { } style
                ? PlacementOptions.For(style, o.Seed, o.AutomaticDoors)
                : new PlacementOptions { Seed = o.Seed, AutomaticDoors = o.AutomaticDoors });
        if (tileset is null) return options;

        var named = options.Profiles;
        return options with
        {
            RandomPool = o.Placement is null
                ? tileset.RandomPool()
                : options.RandomPool.Select(p => tileset.ProfileFor(p.Name) ?? p).ToList(),
            Profiles = name => tileset.ProfileFor(name) ?? named?.Invoke(name),
        };
    }

    private static void PaintPieces(MapLayout layout, PaintContext context, bool underWalls)
    {
        foreach (var layer in Enum.GetValues<PieceLayer>().Where(l => (l < PieceLayer.Barrier) == underWalls))
        {
            // Em cores simples o recorte (e a transparência de teia e gás) vale para a camada inteira.
            int? whole = null;
            foreach (var piece in layout.Pieces)
            {
                if (!piece.PaintLayers.Contains(layer)) continue;
                if (context.Tileset is null) whole ??= context.BeginFlatLayer(layer);
                piece.Paint(context, layer);
            }
            if (whole is { } saved) context.EndFlatLayer(saved);
        }
    }

    /// <summary>
    /// Onde os corredores riscados atravessam a parede de uma sala: um ponto em cada vão estreito de
    /// <see cref="FloorMap.Openings"/>, com a barra da porta atravessada na passagem.
    /// </summary>
    public static IReadOnlyList<DoorSpot> AutomaticDoorSpots(FreeSketch sketch) =>
        DoorArranger.AutomaticSpots(sketch).ToList();
}
