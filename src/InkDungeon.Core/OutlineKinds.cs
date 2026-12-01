namespace InkDungeon.Core;

/// <summary>
/// De que forma veio cada trecho do contorno do chão: a união das formas segue exatamente os
/// contornos delas. É o que diz à limpeza o que pode mudar.
/// </summary>
internal sealed class OutlineKinds
{
    private const double Near = 0.015;  // o trecho unido passa a menos disto do contorno da forma
    private const double Turned = 0.05; // ...mais ou menos na mesma direção (o seno do ângulo)

    private readonly Vec2[] _a;
    private readonly Vec2[] _b;
    private readonly ContourCleanup.EdgeKind[] _kinds;
    private readonly SegmentGrid _grid;
    private readonly List<int> _found = [];

    public OutlineKinds(IReadOnlyList<SketchShape> shapes)
    {
        var starts = new List<Vec2>();
        var ends = new List<Vec2>();
        var kinds = new List<ContourCleanup.EdgeKind>();
        foreach (var shape in shapes.Where(s => s.Kind != ShapeKind.Street))
        {
            var kind = shape.Kind switch
            {
                // Corredores de mapas gerados (Exact) já saem certos: ficam como o resto da planta.
                ShapeKind.Corridor when !shape.Exact => ContourCleanup.EdgeKind.Stroke,
                ShapeKind.Erase => ContourCleanup.EdgeKind.Cut,
                _ => ContourCleanup.EdgeKind.Fixed,
            };
            using var outline = GeometryBuilder.Outline(shape);
            foreach (var loop in Contours.Exact(outline))
            {
                for (var i = 0; i < loop.Count; i++)
                {
                    starts.Add(loop[i]);
                    ends.Add(loop[(i + 1) % loop.Count]);
                    kinds.Add(kind);
                }
            }
        }
        _a = [.. starts];
        _b = [.. ends];
        _kinds = [.. kinds];
        _grid = new SegmentGrid(_a, _b);
    }

    /// <summary>
    /// O tipo do trecho de a até b, olhando três pontos dele. Se mais de um contorno passa ali, vale o que
    /// menos pode mudar; se nenhum passar (a borda do mapa, por exemplo), ele não muda.
    /// </summary>
    public ContourCleanup.EdgeKind Of(Vec2 a, Vec2 b)
    {
        var direction = (b - a).Unit;
        ContourCleanup.EdgeKind? best = null;
        foreach (var t in (ReadOnlySpan<double>)[0.5, 0.15, 0.85])
        {
            var p = Vec2.Lerp(a, b, t);
            _grid.Query(p.X - Near, p.Y - Near, p.X + Near, p.Y + Near, _found);
            foreach (var i in _found)
            {
                if (best >= _kinds[i] || Math.Abs(direction.Cross((_b[i] - _a[i]).Unit)) > Turned ||
                    Geo.DistanceToSegment(p, _a[i], _b[i]) > Near) continue;
                best = _kinds[i];
            }
        }
        return best ?? ContourCleanup.EdgeKind.Fixed;
    }
}
