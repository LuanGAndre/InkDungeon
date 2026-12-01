using SkiaSharp;

namespace InkDungeon.Core;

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

    /// <summary>A arte de cada terreno usado por área (<see cref="FreeSketch.Terrains"/>).</summary>
    public IReadOnlyDictionary<string, Tileset>? Terrains { get; init; }
}

public sealed record DrawingResult(byte[] Png, int CellSize, IReadOnlyList<string> Warnings);

/// <summary>O mapa pintado, ainda sem comprimir: é o que a prévia mostra. Quem recebe descarta.</summary>
public sealed record DrawingPixels(SKBitmap Pixels, int CellSize, IReadOnlyList<string> Warnings) : IDisposable
{
    public void Dispose() => Pixels.Dispose();
}

/// <summary>Uma porta num ponto do desenho, com a rotação da barra em graus.</summary>
public sealed record DoorSpot(double X, double Y, double Angle);

/// <summary>Pinta um <see cref="FreeSketch"/> como battlemap, com a arte do tileset ou em cores chapadas.</summary>
public static class DrawingRenderer
{
    private static readonly SKColor FlatWall = new(58, 54, 62);
    private static readonly SKColor FlatFloor = new(214, 203, 180);
    private static readonly SKColor FlatCorridor = new(190, 180, 160);
    private static readonly SKColor FlatWater = new(66, 62, 24);

    /// <summary>Uma área com terreno próprio, já com a arte dela.</summary>
    private sealed record Zone(TerrainArea Area, Tileset Art, SKPath Reach);

    /// <param name="tileset">Null desenha em cores chapadas.</param>
    public static DrawingResult Render(FreeSketch sketch, Tileset? tileset = null, DrawingOptions? options = null)
    {
        using var painted = Paint(sketch, tileset, options);
        return new DrawingResult(ToPng(painted.Pixels), painted.CellSize, painted.Warnings);
    }

    /// <summary>Como <see cref="Render"/>, sem o PNG: comprimir é a parte mais demorada.</summary>
    public static DrawingPixels Paint(FreeSketch sketch, Tileset? tileset = null, DrawingOptions? options = null)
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

        // Sem "using": o bitmap vai embora com o resultado.
        var bitmap = new SKBitmap(new SKImageInfo((int)width, (int)height, SKColorType.Rgba8888, SKAlphaType.Opaque));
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

            using (var streets = sketch.Streets())
                if (!streets.IsEmpty)
                {
                    using var paved = Scaled(streets, scale);
                    PaintGround(canvas, brush, paved, tileset?.StreetImage, FlatCorridor, all);
                }

            var zones = ZonesOf(sketch, tileset is null ? null : o.Terrains);
            foreach (var zone in zones)
            {
                using var ground = Scaled(zone.Area.Outline, scale);
                var tile = zone.Area.IsRoom ? Tile.Floor : Tile.Corridor;
                PaintGround(canvas, brush, ground, zone.Art.ImageFor(tile),
                    zone.Area.IsRoom ? FlatFloor : FlatCorridor, all);
            }
            PaintChannels(canvas, brush, geometry, tileset, zones, scale, all);

            if (sketch.HexGrid) PaintHexes(canvas, floor, sketch, size, tileset is null);
            else if (tileset?.ShowGrid ?? true) PaintGrid(canvas, floor, sketch, size, tileset is null);
            LightPainter.WallShadows(canvas, sketch, floor, size);
            PaintPieces(layout, pieces, underWalls: true);
            PaintZonedWalls(
                canvas, brush, sketch, tileset, zones.Where(z => !MapCatalog.IsFloorOnly(z.Area.Terrain)).ToList(), size);
            foreach (var zone in zones)
            {
                zone.Area.Outline.Dispose();
                zone.Reach.Dispose();
            }
            PaintPieces(layout, pieces, underWalls: false);
            LightPainter.Light(canvas, sketch, layout, size);
            LightPainter.Labels(canvas, sketch, size);
            missing.AddRange(pieces.Missing);
        }

        var warnings = (tileset?.MissingFiles ?? []).Concat(missing)
            .Select(f => $"Arte não encontrada, usando cor chapada: {f}")
            .Concat((tileset?.UnreadableFiles ?? []).Select(f => $"Não consegui abrir a imagem, usando um X: {f}"))
            .Concat(layout.Errors.Select(e => $"Parte das peças não pôde ser arrumada: {e.Message}"))
            .Concat(FloorWarnings(sketch.Geometry))
            .ToList();
        return new DrawingPixels(bitmap, size, warnings);
    }

    /// <summary>O PNG sem perdas dos pixels pintados.</summary>
    public static byte[] ToPng(SKBitmap bitmap)
    {
        using var data = EncodePng(bitmap) ?? throw new InvalidOperationException("Não foi possível codificar o PNG.");
        return data.ToArray();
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

    private static void PaintHexes(SKCanvas canvas, SKPath floor, FreeSketch sketch, int size, bool flat)
    {
        using var builder = new SKPathBuilder();
        foreach (var hex in HexGridShape.Cells(sketch.Width, sketch.Height))
        {
            builder.MoveTo((float)(hex[0].X * size), (float)(hex[0].Y * size));
            foreach (var corner in hex.Skip(1)) builder.LineTo((float)(corner.X * size), (float)(corner.Y * size));
            builder.Close();
        }
        using var path = builder.Detach();

        canvas.Save();
        canvas.ClipPath(floor, SKClipOperation.Intersect, antialias: false);
        using var paint = new SKPaint
        {
            Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = true,
            Color = flat ? new SKColor(168, 157, 136) : new SKColor(0, 0, 0, 90),
        };
        canvas.DrawPath(path, paint);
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

    private static List<Zone> ZonesOf(FreeSketch sketch, IReadOnlyDictionary<string, Tileset>? art)
    {
        var zones = new List<Zone>();
        if (art is null) return zones;
        foreach (var area in sketch.TerrainAreas())
        {
            if (!art.TryGetValue(area.Terrain, out var own))
            {
                area.Outline.Dispose();
                continue;
            }
            // Até onde a parede dela vai: a de caverna avança bem mais rocha adentro.
            using var rim = Outline(area.Outline, CaveAnchor(own) is null ? 0.9f : 2f);
            zones.Add(new Zone(area, own, area.Outline.Op(rim, SKPathOp.Union) ?? new SKPath(area.Outline)));
        }
        return zones;
    }

    /// <summary>
    /// A água do canal: no chão do mapa, se o terreno dele tiver canal (fora das áreas com terreno
    /// próprio), e em cada área cujo terreno tenha.
    /// </summary>
    private static void PaintChannels(
        SKCanvas canvas, ArtBrush brush, SketchGeometry geometry, Tileset? tileset, List<Zone> zones,
        SKMatrix scale, SKRect all)
    {
        void Water(SKPath area, bool room, string? texture)
        {
            using var inner = FreeSketch.Inset(area, FreeSketch.ChannelMargin(room));
            using var water = Scaled(inner, scale);
            water.FillType = inner.FillType;
            if (water.IsEmpty) return;
            PaintGround(canvas, brush, water, texture, FlatWater, all);
            using var edge = new SKPaint
            {
                IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, scale.ScaleX * 0.08f),
                Color = new SKColor(18, 16, 8, 220), StrokeJoin = SKStrokeJoin.Round,
            };
            canvas.DrawPath(water, edge);
        }

        if (tileset?.Style?.Channel == true)
        {
            canvas.Save();
            foreach (var zone in zones)
            {
                using var taken = Scaled(zone.Area.Outline, scale);
                taken.FillType = zone.Area.Outline.FillType;
                canvas.ClipPath(taken, SKClipOperation.Difference, antialias: true);
            }
            Water(geometry.Rooms, room: true, tileset.ChannelImage);
            Water(geometry.Corridors, room: false, tileset.ChannelImage);
            canvas.Restore();
        }
        foreach (var zone in zones.Where(z => z.Art.Style?.Channel == true))
            Water(zone.Area.Outline, zone.Area.IsRoom, zone.Art.ChannelImage);
    }

    /// <summary>A parede do mapa fora das áreas com terreno próprio e, em cada uma, a parede dela.</summary>
    private static void PaintZonedWalls(
        SKCanvas canvas, ArtBrush brush, FreeSketch sketch, Tileset? tileset, List<Zone> zones, int size)
    {
        var scale = SKMatrix.CreateScale(size, size);
        canvas.Save();
        foreach (var zone in zones)
        {
            using var reach = Scaled(zone.Reach, scale);
            canvas.ClipPath(reach, SKClipOperation.Difference, antialias: true);
        }
        PaintWalls(canvas, brush, sketch, tileset, size);
        canvas.Restore();

        foreach (var zone in zones)
        {
            canvas.Save();
            using var reach = Scaled(zone.Reach, scale);
            canvas.ClipPath(reach, SKClipOperation.Intersect, antialias: true);
            PaintWalls(canvas, brush, sketch, zone.Art, size);
            canvas.Restore();
        }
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
            if (sketch.IsOpenEdge(loop)) continue;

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
