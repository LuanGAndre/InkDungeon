using SkiaSharp;

namespace InkDungeon.Core;

/// <summary>"A área que passa por este ponto é deste terreno." X e Y em células.</summary>
/// <param name="Terrain">Um nome de <see cref="MapCatalog.Presets"/>.</param>
public sealed record TerrainMark(double X, double Y, string Terrain);

/// <summary>Uma sala (ou um trecho de corredor) com terreno próprio. Quem recebe descarta o contorno.</summary>
public sealed record TerrainArea(string Terrain, SKPath Outline, bool IsRoom);

/// <summary>
/// O terreno por área. Uma sala é um pedaço ligado de chão de sala; um corredor é um pedaço ligado do
/// chão de corredor, que termina onde começam as salas.
/// </summary>
public sealed partial class FreeSketch
{
    private readonly List<TerrainMark> _terrains = [];
    private (SketchGeometry For, List<List<Vec2>> Rooms, List<List<Vec2>> Corridors)? _tidied;

    public IReadOnlyList<TerrainMark> Terrains => _terrains;

    /// <summary>
    /// Dá um terreno à sala ou ao corredor do ponto; null volta ao do mapa. False se nada mudou.
    /// </summary>
    public bool SetTerrain(double x, double y, string? terrain)
    {
        using var area = AreaAt(x, y);
        if (area is null) return false;

        var here = _terrains.Where(m => area.Contains((float)m.X, (float)m.Y)).ToList();
        if (terrain is null ? here.Count == 0 : here.Count == 1 && here[0].Terrain == terrain) return false;

        _terrains.RemoveAll(here.Contains);
        if (terrain is not null) _terrains.Add(new TerrainMark(x, y, terrain));
        return true;
    }

    /// <summary>O terreno próprio do ponto; null onde vale o do mapa.</summary>
    public string? TerrainAt(double x, double y)
    {
        string? found = null;
        foreach (var area in TerrainAreas())
        {
            if (area.Outline.Contains((float)x, (float)y)) found = area.Terrain;
            area.Outline.Dispose();
        }
        return found;
    }

    /// <summary>As áreas com terreno próprio, na ordem em que foram marcadas (a de depois vale mais).</summary>
    public IEnumerable<TerrainArea> TerrainAreas()
    {
        foreach (var mark in _terrains)
            if (AreaAt(mark.X, mark.Y) is { } outline)
                yield return new TerrainArea(mark.Terrain, outline, IsRoom(mark.X, mark.Y));
    }

    /// <summary>
    /// Os móveis e plantas da sala ou do corredor do ponto, inclusive os presos na parede dali.
    /// </summary>
    public IReadOnlyList<SketchItem> DecorIn(double x, double y)
    {
        using var area = AreaAt(x, y);
        if (area is null) return [];
        using var pen = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0.7f };
        using var rim = pen.GetFillPath(area);
        // A beirada só vale para o que está na parede: o chão vizinho é de outra área.
        return _items
            .Where(i => i.Type == Tile.Decor &&
                        (area.Contains((float)i.X, (float)i.Y) ||
                         (!IsFloor(i.X, i.Y) && rim?.Contains((float)i.X, (float)i.Y) == true)))
            .ToList();
    }

    /// <summary>O contorno da sala ou do corredor do ponto; null na rocha.</summary>
    private SKPath? AreaAt(double x, double y)
    {
        if (!IsFloor(x, y)) return null;
        if (!ReferenceEquals(_tidied?.For, Geometry))
            _tidied = (Geometry, Contours.Tidied(Geometry.Rooms, 0.005, 0.01).ToList(),
                Contours.Tidied(Geometry.Corridors, 0.005, 0.01).ToList());
        var loops = IsRoom(x, y) ? _tidied.Value.Rooms : _tidied.Value.Corridors;
        var at = new Vec2(x, y);
        // O menor contorno em volta do ponto é a borda de fora do pedaço dele.
        var outer = loops.Where(l => Geo.PointInPolygon(l, at)).MinBy(l => Math.Abs(Geo.SignedArea(l)));
        if (outer is null) return null;

        var size = Math.Abs(Geo.SignedArea(outer));
        var inside = loops
            .Where(l => l != outer && Math.Abs(Geo.SignedArea(l)) < size && Geo.PointInPolygon(outer, l[0]))
            .ToList();
        // Só os buracos diretos: o que há dentro de um buraco já é outro pedaço.
        var holes = inside.Where(h => !inside.Any(o => o != h && Geo.PointInPolygon(o, h[0])));

        using var builder = new SKPathBuilder();
        foreach (var loop in holes.Prepend(outer))
            builder.AddPoly(loop.Select(v => v.ToSKPoint()).ToArray(), close: true);
        var path = builder.Detach();
        path.FillType = SKPathFillType.EvenOdd;
        return path;
    }

    /// <summary>O miolo de uma área, deixando uma passarela de <paramref name="margin"/> em volta.</summary>
    public static SKPath Inset(SKPath area, float margin)
    {
        using var pen = new SKPaint
        {
            Style = SKPaintStyle.Stroke, StrokeWidth = margin * 2, StrokeJoin = SKStrokeJoin.Round,
        };
        // A conta é feita ampliada: em células, o Skia arredondaria demais.
        using var big = new SKPath();
        area.Transform(SKMatrix.CreateScale(100, 100), big);
        big.FillType = area.FillType;
        pen.StrokeWidth *= 100;
        using var band = pen.GetFillPath(big) ?? new SKPath();
        using var inner = big.Op(band, SKPathOp.Difference) ?? new SKPath();
        var result = new SKPath();
        inner.Transform(SKMatrix.CreateScale(0.01f, 0.01f), result);
        result.FillType = inner.FillType;
        return result;
    }

    /// <summary>Quanto de pedra sobra dos lados do canal de água, em células.</summary>
    public static float ChannelMargin(bool room) => room ? 1.2f : 0.4f;
}
