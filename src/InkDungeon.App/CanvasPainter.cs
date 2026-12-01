using System.Runtime.CompilerServices;
using InkDungeon.Core;
using SkiaSharp;

namespace InkDungeon.App;

/// <summary>Onde o desenho aparece: pixels por quadrado e onde fica o canto de cima do papel.</summary>
internal readonly record struct CanvasView(float Scale, float OriginX, float OriginY);

/// <summary>
/// Pinta a tela de desenho, só com cores: as mesmas peças da prévia (<see cref="Piece.Flat"/>) na
/// mesma ordem (chão, o que fica rente a ele, paredes, o resto). Sem nada de janela: os testes
/// compilam este arquivo direto.
/// </summary>
internal static class CanvasPainter
{
    public static readonly SKColor Paper = new(250, 248, 241);
    public static readonly SKColor Room = new(219, 202, 168);
    public static readonly SKColor Corridor = new(188, 195, 201);
    public static readonly SKColor Wall = new(70, 58, 46);
    public static readonly SKColor Ink = new(40, 90, 190);
    public static readonly SKColor Danger = new(214, 40, 24);
    private static readonly SKColor GridLine = new(0, 0, 0, 34);

    private static readonly SKColor Water = new(92, 120, 96);
    public static readonly SKColor Street = new(176, 170, 158);

    /// <summary>A cor de cada terreno marcado numa área.</summary>
    public static SKColor TerrainColor(string terrain) => terrain switch
    {
        "Vila" => new(184, 196, 140),
        "Masmorra de pedra" => new(190, 182, 166),
        "Cripta de ardósia" => new(166, 176, 200),
        "Ruínas com musgo" => new(182, 196, 146),
        "Templo de arenito" => new(232, 202, 124),
        "Fortaleza vulcânica" => new(204, 142, 128),
        "Porão de tijolos" => new(212, 160, 132),
        "Taverna de madeira" => new(202, 164, 112),
        "Caverna natural" => new(168, 146, 124),
        "Esgoto" => new(146, 174, 140),
        "Cidade" => new(196, 188, 172),
        "Jardim" => new(168, 192, 124),
        _ when terrain.Contains("Assoalho escuro", StringComparison.Ordinal) => new(166, 126, 88),
        _ when terrain.Contains("Assoalho", StringComparison.Ordinal) => new(212, 178, 128),
        _ when terrain.Contains("Espinha", StringComparison.Ordinal) => new(190, 140, 112),
        _ when terrain.Contains("Ladrilhos", StringComparison.Ordinal) => new(172, 180, 192),
        _ when terrain.Contains("Pedrinhas", StringComparison.Ordinal) => new(182, 176, 150),
        _ => new(190, 190, 190),
    };

    private const byte FadedAlpha = 150; // as peças de agora que o clique refaria
    private const byte GhostAlpha = 115; // uns 45%

    private static readonly PieceLayer[] Layers = Enum.GetValues<PieceLayer>();

    /// <summary>Papel, chão, grade de referência, peças e paredes.</summary>
    /// <param name="faded">
    /// Peças que o fantasma mostra refeitas: ficam esmaecidas embaixo dele. O que não muda parece quase
    /// igual, o que é novo parece fantasma e o que vai mudar fica claro.
    /// </param>
    public static void PaintMap(
        SKCanvas canvas, FreeSketch sketch, MapLayout layout, CanvasView view, bool grid,
        IReadOnlySet<Piece>? faded = null)
    {
        using var floor = PathOf(sketch.Map.Loops);
        // Como na prévia: o piso só muda embaixo de porta que aparece.
        using var rooms = PathOf(sketch.Geometry.RoomLoopsUnder(layout.Pieces.OfType<DoorPiece>()));
        var pieces = layout.Pieces;

        var saved = canvas.Save();
        Apply(canvas, view);
        using var fill = new SKPaint { IsAntialias = true, Color = Paper };
        canvas.DrawRect(SKRect.Create(sketch.Width, sketch.Height), fill);
        if (!floor.IsEmpty)
        {
            fill.Color = Corridor;
            canvas.DrawPath(floor, fill);
            if (!rooms.IsEmpty)
            {
                fill.Color = Room;
                canvas.DrawPath(rooms, fill);
            }
        }
        using (var streets = sketch.Streets())
            if (!streets.IsEmpty)
            {
                using var paving = new SKPaint { IsAntialias = true, Color = Street };
                canvas.DrawPath(streets, paving);
            }
        PaintTerrains(canvas, sketch);
        if (grid) PaintGrid(canvas, sketch, view.Scale);

        PaintPieces(canvas, sketch.Map, pieces, floor, view.Scale, underWalls: true, faded);
        var walled = canvas.Save();
        if (sketch.Shapes.Any(s => s.Kind == ShapeKind.Street)) // como na prévia: a vila é aberta na beirada
            canvas.ClipRect(new SKRect(1.2f, 1.2f, sketch.Width - 1.2f, sketch.Height - 1.2f));
        PaintWalls(canvas, floor, view.Scale);
        canvas.RestoreToCount(walled);
        PaintPieces(canvas, sketch.Map, pieces, floor, view.Scale, underWalls: false, faded);
        canvas.RestoreToCount(saved);
    }

    private static void PaintTerrains(SKCanvas canvas, FreeSketch sketch)
    {
        using var fill = new SKPaint { IsAntialias = true };
        foreach (var area in sketch.TerrainAreas())
        {
            using (area.Outline)
            {
                fill.Color = TerrainColor(area.Terrain);
                canvas.DrawPath(area.Outline, fill);
                if (MapCatalog.Presets.FirstOrDefault(p => p.Name == area.Terrain)?.Style.Channel != true) continue;
                using var water = FreeSketch.Inset(area.Outline, FreeSketch.ChannelMargin(area.IsRoom));
                fill.Color = Water;
                canvas.DrawPath(water, fill);
            }
        }
    }

    private static float WallWidth(float scale) => Math.Max(2f / scale, 0.28f);

    // A parede é o contorno do chão todo.
    private static void PaintWalls(SKCanvas canvas, SKPath floor, float scale)
    {
        if (floor.IsEmpty) return;
        using var wall = Line(Wall, WallWidth(scale));
        canvas.DrawPath(floor, wall);
    }

    /// <summary>
    /// As camadas de um lado das paredes, de baixo para cima. As rentes ao chão são recortadas por
    /// ele, e teia e gás saem translúcidos. As coordenadas já estão em células.
    /// </summary>
    private static void PaintPieces(
        SKCanvas canvas, FloorMap map, IReadOnlyList<Piece> pieces, SKPath floor, float scale, bool underWalls,
        IReadOnlySet<Piece>? faded = null)
    {
        // Como no modo sem arte da prévia: linha escura de 0,12 de quadrado (2 px no mínimo).
        using var edge = Line(FlatPalette.Edge, Math.Max(2f / scale, 0.12f));
        // Com quadrados miúdos (um mapa enorme inteiro na tela) a quina redonda não aparece e custa o
        // dobro para desenhar.
        if (scale < 8) edge.StrokeJoin = SKStrokeJoin.Miter;
        using var fill = new SKPaint { IsAntialias = true };
        foreach (var layer in Layers)
        {
            if (layer < PieceLayer.Barrier != underWalls) continue;
            var saved = -1;
            List<Piece>? later = null;
            List<Piece>? stranded = null;
            foreach (var piece in pieces)
            {
                if (!piece.PaintLayers.Contains(layer)) continue;
                if (saved < 0) saved = BeginLayer(canvas, layer, floor);
                if (CanvasRules.Stranded(piece, map)) (stranded ??= []).Add(piece);
                else if (faded is not null && faded.Contains(piece)) (later ??= []).Add(piece);
                else PaintParts(canvas, piece, layer, edge, fill);
            }
            if (later is not null)
            {
                using var dim = new SKPaint { Color = SKColors.Black.WithAlpha(FadedAlpha) };
                var dimmed = canvas.SaveLayer(dim);
                foreach (var piece in later) PaintParts(canvas, piece, layer, edge, fill);
                canvas.RestoreToCount(dimmed);
            }
            if (saved >= 0) canvas.RestoreToCount(saved);
            // As que ficaram no fundo da rocha, sem o recorte do chão.
            if (stranded is not null)
                foreach (var piece in stranded) PaintParts(canvas, piece, layer, edge, fill);
        }
    }

    private static int BeginLayer(SKCanvas canvas, PieceLayer layer, SKPath floor)
    {
        var saved = canvas.Save();
        if (CanvasRules.ClippedToFloor(layer)) canvas.ClipPath(floor, SKClipOperation.Intersect, antialias: true);
        if (layer == PieceLayer.Veil)
        {
            // A camada inteira fica translúcida de uma vez: sobreposições não escurecem.
            using var veil = new SKPaint { Color = SKColors.Black.WithAlpha(FlatPalette.VeilAlpha) };
            canvas.SaveLayer(veil);
        }
        return saved;
    }

    private static void PaintParts(SKCanvas canvas, Piece piece, PieceLayer layer, SKPaint edge, SKPaint fill)
    {
        foreach (var part in piece.Flat)
        {
            if ((part.Layer ?? piece.Layer) != layer) continue;
            var paths = new List<SKPath>(part.Contours.Count);
            foreach (var contour in part.Contours)
                if (contour.Count >= 3) paths.Add(PathOf(contour));
            // O contorno vai primeiro e a cor, opaca, por cima: das linhas sobra só a de fora.
            if (part.Outlined)
                foreach (var path in paths) canvas.DrawPath(path, edge);
            fill.Color = FlatPalette.Of(part.Role, part.Kind);
            foreach (var path in paths) canvas.DrawPath(path, fill);
            foreach (var path in paths) path.Dispose();
        }
    }

    private static void PaintGrid(SKCanvas canvas, FreeSketch sketch, float scale)
    {
        using var line = new SKPaint { Color = GridLine, StrokeWidth = 1 / scale, Style = SKPaintStyle.Stroke };
        if (sketch.HexGrid)
        {
            using var builder = new SKPathBuilder();
            foreach (var hex in HexGridShape.Cells(sketch.Width, sketch.Height))
            {
                builder.MoveTo((float)hex[0].X, (float)hex[0].Y);
                foreach (var corner in hex.Skip(1)) builder.LineTo((float)corner.X, (float)corner.Y);
                builder.Close();
            }
            using var hexes = builder.Detach();
            canvas.Save();
            canvas.ClipRect(new SKRect(0, 0, sketch.Width, sketch.Height));
            canvas.DrawPath(hexes, line);
            canvas.Restore();
            return;
        }
        for (var x = 1; x < sketch.Width; x++) canvas.DrawLine(x, 0, x, sketch.Height, line);
        for (var y = 1; y < sketch.Height; y++) canvas.DrawLine(0, y, sketch.Width, y, line);
    }

    // ---------- Por cima do desenho ----------

    /// <summary>
    /// O fantasma do pincel: as peças como ficariam se clicasse, esmaecidas e com a borda tracejada
    /// (vermelha numa porta solta), e um X no que sairia do lugar.
    /// </summary>
    public static void PaintGhost(SKCanvas canvas, FreeSketch sketch, Ghost ghost, CanvasView view)
    {
        using var floor = PathOf(sketch.Map.Loops);
        var saved = canvas.Save();
        Apply(canvas, view);
        using var paint = new SKPaint { Color = SKColors.Black.WithAlpha(GhostAlpha) };
        var under = canvas.SaveLayer(paint);
        PaintPieces(canvas, sketch.Map, ghost.Pieces, floor, view.Scale, underWalls: true);
        // O que é rente ao chão fica por baixo da parede também no fantasma: sai da camada o que a
        // parede cobre. (Repintar a parede cobriria os batentes e as pontas de cerca que já estão lá.)
        using (var wall = Line(SKColors.Black, WallWidth(view.Scale)))
        {
            wall.BlendMode = SKBlendMode.Clear;
            canvas.DrawPath(floor, wall);
        }
        canvas.RestoreToCount(under);
        var over = canvas.SaveLayer(paint);
        PaintPieces(canvas, sketch.Map, ghost.Pieces, floor, view.Scale, underWalls: false);
        canvas.RestoreToCount(over);

        var px = 1 / view.Scale;
        using var dash = SKPathEffect.CreateDash([6 * px, 4 * px], 0);
        using var halo = Line(SKColors.White.WithAlpha(190), 3.5f * px);
        using var border = Line(ghost.LooseDoor ? Danger : Ink, 1.5f * px);
        border.PathEffect = dash;
        foreach (var piece in ghost.Pieces)
        {
            var outline = Footprint(piece, floor);
            canvas.DrawPath(outline, halo);
            canvas.DrawPath(outline, border);
        }
        foreach (var item in ghost.Replaced) Cross(canvas, new Vec2(item.X, item.Y), Math.Max(6 * px, 0.3f), px);
        canvas.RestoreToCount(saved);
    }

    /// <summary>
    /// O que o botão direito apagaria: a peça inteira contornada de vermelho; ou, se sai só um dos
    /// objetos dela, os pontos de cada um e uma mira no que sai.
    /// </summary>
    /// <param name="compact">Com o fantasma na tela, num objeto só da peça fica apenas a mira.</param>
    public static void PaintRemoval(
        SKCanvas canvas, FreeSketch sketch, RemovalTarget target, CanvasView view, bool compact = false)
    {
        var saved = canvas.Save();
        Apply(canvas, view);
        var px = 1 / view.Scale;
        if (target.Whole || !compact)
        {
            using var floor = PathOf(sketch.Map.Loops);
            var outline = Footprint(target.Piece, floor);
            using var halo = Line(SKColors.White.WithAlpha(215), (target.Whole ? 4.5f : 3.5f) * px);
            using var red = Line(Danger, (target.Whole ? 2.2f : 1.3f) * px);
            canvas.DrawPath(outline, halo);
            canvas.DrawPath(outline, red);
        }
        if (!target.Whole && compact)
        {
            foreach (var item in target.Items) Sight(canvas, new Vec2(item.X, item.Y), Math.Max(5 * px, 0.22f), px);
        }
        else if (!target.Whole)
        {
            using var white = new SKPaint { IsAntialias = true, Color = SKColors.White };
            using var rim = Line(FlatPalette.Edge, 1.2f * px);
            var dot = Math.Max(2.5f * px, 0.08f);
            foreach (var source in target.Piece.Sources)
            {
                if (target.Items.Contains(source)) continue;
                canvas.DrawCircle((float)source.X, (float)source.Y, dot, white);
                canvas.DrawCircle((float)source.X, (float)source.Y, dot, rim);
            }
            foreach (var item in target.Items) Sight(canvas, new Vec2(item.X, item.Y), Math.Max(6 * px, 0.28f), px);
        }
        canvas.RestoreToCount(saved);
    }

    // Uma mira com borda branca grossa: aparece também em cima de lava ou de ouro.
    private static void Sight(SKCanvas canvas, Vec2 at, float radius, float px)
    {
        using var halo = Line(SKColors.White, 6 * px);
        using var red = Line(Danger, 3 * px);
        canvas.DrawCircle((float)at.X, (float)at.Y, radius, halo);
        canvas.DrawCircle((float)at.X, (float)at.Y, radius, red);
        using var middle = new SKPaint { IsAntialias = true, Color = Danger };
        using var rim = new SKPaint { IsAntialias = true, Color = SKColors.White };
        canvas.DrawCircle((float)at.X, (float)at.Y, 4 * px, rim);
        canvas.DrawCircle((float)at.X, (float)at.Y, 2.6f * px, middle);
    }

    private static void Cross(SKCanvas canvas, Vec2 at, float radius, float px)
    {
        float x = (float)at.X, y = (float)at.Y;
        using var halo = Line(SKColors.White.WithAlpha(215), 5 * px);
        using var red = Line(Danger, 2.4f * px);
        foreach (var paint in new[] { halo, red })
        {
            canvas.DrawLine(x - radius, y - radius, x + radius, y + radius, paint);
            canvas.DrawLine(x - radius, y + radius, x + radius, y - radius, paint);
        }
    }

    // Unir a pegada de um lago grande custa caro, e o mouse passa pela mesma peça muitas vezes.
    private static readonly ConditionalWeakTable<Piece, SKPath> Footprints = new();

    /// <summary>
    /// A união do que aparece de uma peça, em células, para contornar de uma vez só: o que o chão
    /// recorta fica dentro dele. Guardada com a peça (não descarte).
    /// </summary>
    public static SKPath Footprint(Piece piece, SKPath floor) =>
        Footprints.GetValue(piece, p =>
        {
            var clipped = new List<IReadOnlyList<Vec2>>();
            var free = new List<IReadOnlyList<Vec2>>();
            foreach (var part in p.Flat)
                (CanvasRules.ClippedToFloor(part.Layer ?? p.Layer) ? clipped : free)
                    .AddRange(part.Contours.Where(c => c.Count >= 3));

            var all = free.Select(PathOf).ToList();
            if (clipped.Count > 0)
            {
                using var inner = Union(clipped.Select(PathOf).ToList());
                // Sem nada sobre o chão (uma marca no fundo da rocha), o contorno inteiro: ainda dá para apontar.
                var onFloor = inner.Op(floor, SKPathOp.Intersect);
                all.Add(onFloor is { IsEmpty: false } ? onFloor : new SKPath(inner));
            }
            return Union(all);
        });

    /// <summary>Une os caminhos (e os descarta).</summary>
    private static SKPath Union(List<SKPath> parts)
    {
        try
        {
            using var union = new SKPath.OpBuilder();
            foreach (var part in parts) union.Add(part, SKPathOp.Union);
            var result = new SKPath();
            if (union.Resolve(result)) return result;
            result.Dispose();

            // O Skia não conseguiu unir: cada contorno por si.
            using var all = new SKPathBuilder();
            foreach (var part in parts) all.AddPath(part);
            return all.Detach();
        }
        finally
        {
            foreach (var part in parts) part.Dispose();
        }
    }

    private static void Apply(SKCanvas canvas, CanvasView view)
    {
        canvas.Translate(view.OriginX, view.OriginY);
        canvas.Scale(view.Scale);
    }

    private static SKPaint Line(SKColor color, float width) => new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, Color = color, StrokeWidth = width,
        StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round,
    };

    /// <summary>Contornos do chão (par-ímpar: os de dentro viram buracos), em células.</summary>
    private static SKPath PathOf(IReadOnlyList<IReadOnlyList<Vec2>> loops)
    {
        using var builder = new SKPathBuilder { FillType = SKPathFillType.EvenOdd };
        foreach (var loop in loops)
            if (loop.Count >= 3) builder.AddPoly(loop.Select(v => v.ToSKPoint()).ToArray(), close: true);
        return builder.Detach();
    }

    private static SKPath PathOf(IReadOnlyList<Vec2> contour)
    {
        using var builder = new SKPathBuilder();
        builder.AddPoly(contour.Select(v => v.ToSKPoint()).ToArray(), close: true);
        return builder.Detach();
    }
}
