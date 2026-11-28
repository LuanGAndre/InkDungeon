using SkiaSharp;

namespace DungeonPainter.Core.Generation;

/// <summary>Os formatos de sala e as peças de corredor, como polígonos em células.</summary>
internal static class GenGeometry
{
    public static Vec2[] Rect(double x0, double y0, double x1, double y1) =>
        [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];

    public static Vec2[] Rect(CellRect r) => Rect(r.X0, r.Y0, r.X1, r.Y1);

    /// <summary>Retângulo com os quatro cantos cortados em 45 graus.</summary>
    public static Vec2[] Chamfered(CellRect r, int c) =>
    [
        new(r.X0 + c, r.Y0), new(r.X1 - c, r.Y0), new(r.X1, r.Y0 + c), new(r.X1, r.Y1 - c),
        new(r.X1 - c, r.Y1), new(r.X0 + c, r.Y1), new(r.X0, r.Y1 - c), new(r.X0, r.Y0 + c),
    ];

    public static Vec2[] Circle(double cx, double cy, double radius, int segments = 0)
    {
        if (segments <= 0) segments = Math.Clamp((int)Math.Round(radius * 12), 24, 96);
        segments = (segments + 3) / 4 * 4; // múltiplo de 4: os extremos caem em cima/baixo/lados
        var points = new Vec2[segments];
        for (var i = 0; i < segments; i++)
        {
            var a = i * 2 * Math.PI / segments;
            points[i] = new Vec2(Round3(cx + radius * Math.Cos(a)), Round3(cy + radius * Math.Sin(a)));
        }
        return points;
    }

    /// <summary>Semicírculo (ou arco) para fora de um lado, com a profundidade dada.</summary>
    /// <param name="center">Meio do lado reto.</param>
    /// <param name="outward">Direção para fora (unitária, em um dos 4 eixos).</param>
    public static Vec2[] Apse(Vec2 center, Vec2 outward, double halfWidth, double depth, int segments = 16)
    {
        var side = new Vec2(-outward.Y, outward.X);
        var points = new List<Vec2> { center - side * halfWidth - outward * 0.5 };
        for (var i = 0; i <= segments; i++)
        {
            var a = Math.PI - i * Math.PI / segments;
            var p = center + side * (halfWidth * Math.Cos(a)) + outward * (depth * Math.Sin(a));
            points.Add(new Vec2(Round3(p.X), Round3(p.Y)));
        }
        points.Add(center + side * halfWidth - outward * 0.5);
        return points.ToArray();
    }

    /// <summary>
    /// As peças de um corredor em ângulos retos: um retângulo por trecho, com a largura dada; a união
    /// delas é o traço com quinas vivas. Os pontos são o meio do corredor.
    /// </summary>
    public static IEnumerable<Vec2[]> OrthogonalCorridor(IReadOnlyList<Vec2> path, double width)
    {
        var half = width / 2;
        for (var i = 1; i < path.Count; i++)
        {
            Vec2 a = path[i - 1], b = path[i];
            if (Vec2.Distance(a, b) < 0.001) continue;
            yield return Rect(
                Math.Min(a.X, b.X) - half, Math.Min(a.Y, b.Y) - half,
                Math.Max(a.X, b.X) + half, Math.Max(a.Y, b.Y) + half);
        }
    }

    public static Vec2 Centroid(IReadOnlyList<Vec2> polygon)
    {
        double x = 0, y = 0;
        foreach (var p in polygon)
        {
            x += p.X;
            y += p.Y;
        }
        return new Vec2(x / polygon.Count, y / polygon.Count);
    }

    public static double SignedArea(IReadOnlyList<Vec2> polygon)
    {
        var sum = 0.0;
        for (var i = 0; i < polygon.Count; i++)
        {
            Vec2 a = polygon[i], b = polygon[(i + 1) % polygon.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return sum / 2;
    }

    public static bool Contains(IReadOnlyList<Vec2> polygon, Vec2 p)
    {
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            Vec2 a = polygon[i], b = polygon[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    public static double DistanceToSegment(Vec2 p, Vec2 a, Vec2 b)
    {
        var d = b - a;
        var len2 = d.X * d.X + d.Y * d.Y;
        var t = len2 < 1e-12 ? 0 : Math.Clamp(((p.X - a.X) * d.X + (p.Y - a.Y) * d.Y) / len2, 0, 1);
        return Vec2.Distance(p, a + d * t);
    }

    /// <summary>Ramer-Douglas-Peucker num contorno fechado.</summary>
    public static List<Vec2> SimplifyClosed(IReadOnlyList<Vec2> loop, double tolerance)
    {
        if (loop.Count < 8) return loop.ToList();
        // Parte o contorno no ponto mais distante do primeiro, para as duas metades terem pontas firmes.
        var far = 0;
        for (var i = 1; i < loop.Count; i++)
            if (Vec2.Distance(loop[i], loop[0]) > Vec2.Distance(loop[far], loop[0])) far = i;
        var first = SimplifyOpen(loop.Take(far + 1).ToList(), tolerance);
        var second = SimplifyOpen(loop.Skip(far).Append(loop[0]).ToList(), tolerance);
        first.RemoveAt(first.Count - 1);
        second.RemoveAt(second.Count - 1);
        first.AddRange(second);
        return first;
    }

    public static List<Vec2> SimplifyOpen(IReadOnlyList<Vec2> line, double tolerance)
    {
        var keep = new bool[line.Count];
        keep[0] = keep[^1] = true;
        var pending = new Stack<(int, int)>();
        pending.Push((0, line.Count - 1));
        while (pending.TryPop(out var range))
        {
            var (a, b) = range;
            var farthest = -1;
            var best = tolerance;
            for (var i = a + 1; i < b; i++)
            {
                var d = DistanceToSegment(line[i], line[a], line[b]);
                if (d <= best) continue;
                farthest = i;
                best = d;
            }
            if (farthest < 0) continue;
            keep[farthest] = true;
            pending.Push((a, farthest));
            pending.Push((farthest, b));
        }
        return line.Where((_, i) => keep[i]).ToList();
    }

    /// <summary>Corta os cantos (Chaikin): cada rodada suaviza o contorno fechado.</summary>
    public static List<Vec2> Chaikin(IReadOnlyList<Vec2> loop, int rounds)
    {
        var points = loop.ToList();
        for (var r = 0; r < rounds; r++)
        {
            var next = new List<Vec2>(points.Count * 2);
            for (var i = 0; i < points.Count; i++)
            {
                Vec2 a = points[i], b = points[(i + 1) % points.Count];
                next.Add(a * 0.75 + b * 0.25);
                next.Add(a * 0.25 + b * 0.75);
            }
            points = next;
        }
        return points;
    }

    public static double Round3(double v) => Math.Round(v, 3);

    public static SketchShape ToShape(ShapeKind kind, IReadOnlyList<Vec2> polygon) =>
        new(kind, polygon.Select(p => new StrokePoint(Round3(p.X), Round3(p.Y))).ToList()) { Exact = true };

    private static SketchShape Stroke(IEnumerable<Vec2> line, double width) =>
        new(ShapeKind.Corridor, line.Select(p => new StrokePoint(Round3(p.X), Round3(p.Y))).ToList(), Round3(width))
        {
            Exact = true,
        };

    /// <summary>
    /// Um corredor como riscos com largura. A ponta quadrada e a quina viva do traço cobrem exatamente
    /// os retângulos das peças; só o que não é retângulo no sentido do caminho vira área.
    /// </summary>
    public static IEnumerable<SketchShape> CorridorShapes(GenCorridor corridor)
    {
        if (corridor.Stroked) return [Stroke(corridor.Path, corridor.Width)];
        var along = corridor.Path.Count > 1 ? corridor.Path[^1] - corridor.Path[0] : new Vec2(1, 0);
        var horizontal = Math.Abs(along.X) >= Math.Abs(along.Y);
        return corridor.Parts.Select(part => AsStroke(part, horizontal) ?? ToShape(ShapeKind.CorridorArea, part)).ToList();
    }

    /// <summary>Um retângulo reto como risco no sentido pedido; null se não der para representar assim.</summary>
    private static SketchShape? AsStroke(Vec2[] part, bool horizontal)
    {
        if (part.Length != 4) return null;
        double x0 = part.Min(p => p.X), x1 = part.Max(p => p.X), y0 = part.Min(p => p.Y), y1 = part.Max(p => p.Y);
        if (part.Any(p => (p.X != x0 && p.X != x1) || (p.Y != y0 && p.Y != y1))) return null;
        double length = horizontal ? x1 - x0 : y1 - y0, width = horizontal ? y1 - y0 : x1 - x0;
        if (width < 0.5 || length < width - 1e-9) return null;
        double middle = horizontal ? (y0 + y1) / 2 : (x0 + x1) / 2;
        double from = (horizontal ? x0 : y0) + width / 2, to = (horizontal ? x1 : y1) - width / 2;
        return horizontal
            ? Stroke([new Vec2(from, middle), new Vec2(to, middle)], width)
            : Stroke([new Vec2(middle, from), new Vec2(middle, to)], width);
    }

    public static SKPath ToPath(IReadOnlyList<Vec2> polygon)
    {
        using var builder = new SKPathBuilder();
        builder.AddPoly(polygon.Select(p => new SKPoint((float)p.X, (float)p.Y)).ToArray(), close: true);
        return builder.Detach();
    }

    /// <summary>Os contornos de um resultado de operação entre polígonos (só linhas retas).</summary>
    public static List<List<Vec2>> LinearContours(SKPath path)
    {
        var loops = new List<List<Vec2>>();
        List<Vec2>? current = null;
        using var iterator = path.CreateRawIterator();
        var points = new SKPoint[4];
        SKPathVerb verb;
        while ((verb = iterator.Next(points)) != SKPathVerb.Done)
        {
            switch (verb)
            {
                case SKPathVerb.Move:
                    if (current is { Count: >= 3 }) loops.Add(current);
                    current = [new Vec2(points[0].X, points[0].Y)];
                    break;
                case SKPathVerb.Line:
                    current?.Add(new Vec2(points[1].X, points[1].Y));
                    break;
                case SKPathVerb.Close:
                    break;
                default:
                    // Polígonos não geram curvas; por segurança, usa o ponto final.
                    current?.Add(new Vec2(points[^1].X, points[^1].Y));
                    break;
            }
        }
        if (current is { Count: >= 3 }) loops.Add(current);
        foreach (var loop in loops)
            if (loop.Count > 3 && Vec2.Distance(loop[0], loop[^1]) < 0.001) loop.RemoveAt(loop.Count - 1);
        return loops;
    }
}
