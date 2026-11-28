using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>Contas de geometria plana usadas pelo chão, pelas paredes e pelos vãos.</summary>
internal static class Geo
{
    /// <summary>O ponto do segmento mais perto de <paramref name="p"/> e a posição dele (0 = a, 1 = b).</summary>
    public static (Vec2 Point, double T) ClosestOnSegment(Vec2 p, Vec2 a, Vec2 b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var lengthSquared = dx * dx + dy * dy;
        var t = lengthSquared < 1e-18 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSquared, 0, 1);
        return (new Vec2(a.X + dx * t, a.Y + dy * t), t);
    }

    public static double DistanceToSegment(Vec2 p, Vec2 a, Vec2 b) => Vec2.Distance(p, ClosestOnSegment(p, a, b).Point);

    /// <summary>Onde as retas p1 + t d1 e p2 + s d2 se encontram; null se quase paralelas.</summary>
    public static Vec2? LineIntersection(Vec2 p1, Vec2 d1, Vec2 p2, Vec2 d2)
    {
        var denominator = d1.Cross(d2);
        if (Math.Abs(denominator) <= 1e-6 * Math.Max(1e-12, d1.Length * d2.Length)) return null;
        return p1 + d1 * ((p2 - p1).Cross(d2) / denominator);
    }

    /// <summary>Os segmentos se atravessam (só encostar não conta).</summary>
    public static bool SegmentsCross(Vec2 a, Vec2 b, Vec2 c, Vec2 d)
    {
        double abx = b.X - a.X, aby = b.Y - a.Y, cdx = d.X - c.X, cdy = d.Y - c.Y;
        var o1 = abx * (c.Y - a.Y) - aby * (c.X - a.X);
        var o2 = abx * (d.Y - a.Y) - aby * (d.X - a.X);
        if (o1 * o2 >= -1e-14) return false;
        var o3 = cdx * (a.Y - c.Y) - cdy * (a.X - c.X);
        var o4 = cdx * (b.Y - c.Y) - cdy * (b.X - c.X);
        return o3 * o4 < -1e-14;
    }

    /// <summary>Onde os segmentos se cruzam ou se encostam (t em ab, u em cd). Paralelos não contam.</summary>
    public static bool TryIntersect(Vec2 a, Vec2 b, Vec2 c, Vec2 d, out double t, out double u)
    {
        Vec2 r = b - a, s = d - c;
        var denominator = r.Cross(s);
        t = u = 0;
        if (Math.Abs(denominator) < 1e-12) return false;
        t = (c - a).Cross(s) / denominator;
        u = (c - a).Cross(r) / denominator;
        return t is >= -1e-9 and <= 1 + 1e-9 && u is >= -1e-9 and <= 1 + 1e-9;
    }

    public static double SegmentDistance(Vec2 a, Vec2 b, Vec2 c, Vec2 d)
    {
        if (SegmentsCross(a, b, c, d)) return 0;
        return Math.Min(
            Math.Min(DistanceToSegment(a, c, d), DistanceToSegment(b, c, d)),
            Math.Min(DistanceToSegment(c, a, b), DistanceToSegment(d, a, b)));
    }

    /// <summary>Positiva quando o contorno roda no sentido horário na tela.</summary>
    public static double SignedArea(IReadOnlyList<Vec2> loop)
    {
        var sum = 0.0;
        for (var i = 0; i < loop.Count; i++) sum += loop[i].Cross(loop[(i + 1) % loop.Count]);
        return sum / 2;
    }

    public static double Perimeter(IReadOnlyList<Vec2> loop)
    {
        var sum = 0.0;
        for (var i = 0; i < loop.Count; i++) sum += Vec2.Distance(loop[i], loop[(i + 1) % loop.Count]);
        return sum;
    }

    /// <summary>Regra par-ímpar.</summary>
    public static bool PointInPolygon(IReadOnlyList<Vec2> loop, Vec2 p)
    {
        var inside = false;
        for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
        {
            Vec2 a = loop[i], b = loop[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y)) inside = !inside;
        }
        return inside;
    }

    /// <summary>Quanto o contorno vira em b, em graus; positivo é no sentido horário na tela.</summary>
    public static double Turn(Vec2 a, Vec2 b, Vec2 c)
    {
        Vec2 u = b - a, v = c - b;
        return Math.Atan2(u.Cross(v), u.Dot(v)) * (180 / Math.PI);
    }

    public static SKRect Bounds(IReadOnlyList<Vec2> points)
    {
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        foreach (var p in points)
        {
            left = Math.Min(left, p.X);
            top = Math.Min(top, p.Y);
            right = Math.Max(right, p.X);
            bottom = Math.Max(bottom, p.Y);
        }
        return new SKRect((float)left, (float)top, (float)right, (float)bottom);
    }
}

/// <summary>
/// Os contornos de uma área, com os vértices EXATOS do caminho (sem reamostrar): resamostrar
/// chanfrava as quinas e criava arestas minúsculas, que viravam pontas pretas na parede.
/// </summary>
internal static class Contours
{
    public const double SamePoint = 0.02;        // pontos mais juntos que isto são o mesmo
    public const double StraightDegrees = 2;     // virou menos que isto: segue reto
    public const double StraightDeviation = 0.05; // ...desde que o ponto quase não saia da reta
    private const double ReversalDegrees = 176;  // voltando quase sobre si...
    private const double NeedleWidth = 0.012;    // ...numa agulha mais fina que isto, a ponta não é nada

    /// <summary>
    /// Se o vértice b não faz falta entre a e c: repetido, quase em linha reta, ou a ponta de uma agulha
    /// finíssima (chão ou rocha que não se vê).
    /// </summary>
    public static bool IsRedundant(
        Vec2 a, Vec2 b, Vec2 c, double same = SamePoint, double straightDegrees = StraightDegrees,
        double maxDeviation = StraightDeviation)
    {
        if (Vec2.DistanceSquared(a, b) < same * same || Vec2.DistanceSquared(a, c) < same * same) return true;
        var turn = Math.Abs(Geo.Turn(a, b, c));
        if (turn < straightDegrees) return Geo.DistanceToSegment(b, a, c) <= maxDeviation;
        return turn > ReversalDegrees &&
               Math.Min(Geo.DistanceToSegment(a, b, c), Geo.DistanceToSegment(c, a, b)) < NeedleWidth;
    }

    private const double FlatStep = 0.1;         // comprimento dos pedaços de uma curva achatada

    /// <summary>Um laço fechado por contorno; curvas são achatadas em segmentos.</summary>
    public static List<List<Vec2>> Exact(SKPath path)
    {
        var result = new List<List<Vec2>>();
        var current = new List<Vec2>();
        var points = new SKPoint[4];
        using var iterator = path.CreateRawIterator();
        SKPathVerb verb;
        while ((verb = iterator.Next(points)) != SKPathVerb.Done)
        {
            switch (verb)
            {
                case SKPathVerb.Move:
                    Flush();
                    current.Add(points[0]);
                    break;
                case SKPathVerb.Line:
                    current.Add(points[1]);
                    break;
                case SKPathVerb.Quad:
                    Conic(current, points[0], points[1], points[2], 1);
                    break;
                case SKPathVerb.Conic:
                    Conic(current, points[0], points[1], points[2], iterator.ConicWeight());
                    break;
                case SKPathVerb.Cubic:
                    Cubic(current, points[0], points[1], points[2], points[3]);
                    break;
                case SKPathVerb.Close:
                    Flush();
                    break;
            }
        }
        Flush();
        return result;

        void Flush()
        {
            if (current.Count > 1 && Vec2.Distance(current[0], current[^1]) < 1e-4) current.RemoveAt(current.Count - 1);
            if (current.Count >= 3) result.Add(current);
            current = [];
        }
    }

    private static int Steps(double controlLength) => Math.Clamp((int)Math.Ceiling(controlLength / FlatStep), 4, 64);

    private static void Conic(List<Vec2> into, Vec2 p0, Vec2 p1, Vec2 p2, double weight)
    {
        var steps = Steps(Vec2.Distance(p0, p1) + Vec2.Distance(p1, p2));
        for (var k = 1; k <= steps; k++)
        {
            double t = (double)k / steps, u = 1 - t;
            double a = u * u, b = 2 * u * t * weight, c = t * t;
            into.Add((p0 * a + p1 * b + p2 * c) / (a + b + c));
        }
    }

    private static void Cubic(List<Vec2> into, Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3)
    {
        var steps = Steps(Vec2.Distance(p0, p1) + Vec2.Distance(p1, p2) + Vec2.Distance(p2, p3));
        for (var k = 1; k <= steps; k++)
        {
            double t = (double)k / steps, u = 1 - t;
            into.Add(p0 * (u * u * u) + p1 * (3 * u * u * t) + p2 * (3 * u * t * t) + p3 * (t * t * t));
        }
    }

    /// <summary>
    /// Tira pontos repetidos e vértices quase em linha reta. O desvio máximo impede que uma curva
    /// longa e suave seja achatada aos poucos.
    /// </summary>
    public static List<Vec2> Tidy(
        IReadOnlyList<Vec2> loop, double same = SamePoint, double straightDegrees = StraightDegrees,
        double maxDeviation = StraightDeviation)
    {
        var count = loop.Count;
        if (count <= 3) return [.. loop];

        var previous = new int[count];
        var next = new int[count];
        var removed = new bool[count];
        for (var i = 0; i < count; i++)
        {
            previous[i] = (i + count - 1) % count;
            next[i] = (i + 1) % count;
        }

        var alive = count;
        var current = 0;
        for (var unchanged = 0; alive > 3 && unchanged < alive;)
        {
            Vec2 a = loop[previous[current]], b = loop[current], c = loop[next[current]];
            if (IsRedundant(a, b, c, same, straightDegrees, maxDeviation))
            {
                removed[current] = true;
                alive--;
                next[previous[current]] = next[current];
                previous[next[current]] = previous[current];
                current = previous[current];
                unchanged = 0;
                continue;
            }
            current = next[current];
            unchanged++;
        }

        var result = new List<Vec2>(alive);
        for (var i = 0; i < count; i++)
            if (!removed[i]) result.Add(loop[i]);
        return result;
    }

    /// <summary>Os contornos de uma área já arrumados; descarta os que não formam área.</summary>
    public static List<List<Vec2>> Tidied(SKPath path, double minArea = 0, double maxDeviation = StraightDeviation)
    {
        var result = new List<List<Vec2>>();
        foreach (var raw in Canonical(Exact(path)))
        {
            var loop = Tidy(raw, maxDeviation: maxDeviation);
            if (loop.Count >= 3 && Math.Abs(Geo.SignedArea(loop)) > minArea) result.Add(loop);
        }
        return result;
    }

    // ---------- Forma canônica ----------

    /// <summary>
    /// Os mesmos contornos sempre do mesmo jeito: todos no mesmo sentido, cada um começando no vértice
    /// mais alto (e mais à esquerda), em ordem desse começo. O Skia devolve um contorno que não mudou
    /// ao contrário, começando em outro vértice ou em outra posição da lista, conforme o resto do
    /// desenho; a limpeza e a arrumação das peças dependem dessa ordem, e um traço do outro lado do
    /// mapa mexia em paredes e peças que ele nem tocava.
    /// </summary>
    public static List<List<Vec2>> Canonical(IReadOnlyList<List<Vec2>> loops) =>
        Ordered(loops.Select(l => FromTop(Geo.SignedArea(l) < 0 ? [.. Enumerable.Reverse(l)] : l)));

    /// <summary>Como <see cref="Canonical"/>, mas sem mudar o sentido de nenhum contorno.</summary>
    public static List<List<Vec2>> Reordered(IEnumerable<IReadOnlyList<Vec2>> loops) =>
        Ordered(loops.Select(FromTop));

    private static List<List<Vec2>> Ordered(IEnumerable<List<Vec2>> loops)
    {
        var result = loops.ToList();
        result.Sort((a, b) =>
        {
            // Dois contornos que começam no mesmo ponto (encostados) são separados pelo resto deles.
            for (var i = 0; i < Math.Min(a.Count, b.Count); i++)
                if (Compare(a[i], b[i]) is var order && order != 0) return order;
            return a.Count.CompareTo(b.Count);
        });
        return result;
    }

    private static List<Vec2> FromTop(IReadOnlyList<Vec2> loop)
    {
        var first = 0;
        for (var i = 1; i < loop.Count; i++)
            if (Compare(loop[i], loop[first]) < 0) first = i;
        var result = new List<Vec2>(loop.Count);
        for (var i = 0; i < loop.Count; i++) result.Add(loop[(first + i) % loop.Count]);
        return result;
    }

    /// <summary>De cima para baixo e da esquerda para a direita, sem ligar para os milésimos.</summary>
    internal static int Compare(Vec2 a, Vec2 b)
    {
        var order = Math.Round(a.Y, 3).CompareTo(Math.Round(b.Y, 3));
        if (order != 0) return order;
        order = Math.Round(a.X, 3).CompareTo(Math.Round(b.X, 3));
        if (order != 0) return order;
        order = a.Y.CompareTo(b.Y);
        return order != 0 ? order : a.X.CompareTo(b.X);
    }

    /// <summary>Quantos outros contornos envolvem cada um: par é borda de fora, ímpar é buraco.</summary>
    public static int[] Depths(IReadOnlyList<IReadOnlyList<Vec2>> loops)
    {
        var depths = new int[loops.Count];
        if (loops.Count < 2) return depths;
        var index = new RegionIndex(loops);
        var inside = new HashSet<int>();
        for (var i = 0; i < loops.Count; i++)
            depths[i] = index.CountContaining(RepresentativePoint(loops[i]), i, inside);
        return depths;
    }

    /// <summary>
    /// Um ponto logo para dentro do contorno, ao lado do meio da maior aresta: mesmo que ela seja dividida
    /// com um contorno vizinho, o ponto não fica em cima de nenhum dos dois.
    /// </summary>
    private static Vec2 RepresentativePoint(IReadOnlyList<Vec2> loop)
    {
        var best = 0;
        var longest = -1.0;
        for (var i = 0; i < loop.Count; i++)
        {
            var length = Vec2.DistanceSquared(loop[i], loop[(i + 1) % loop.Count]);
            if (length <= longest) continue;
            longest = length;
            best = i;
        }
        Vec2 a = loop[best], b = loop[(best + 1) % loop.Count];
        var inward = (b - a).Unit.Perp * (Geo.SignedArea(loop) > 0 ? 1 : -1);
        return Vec2.Lerp(a, b, 0.5) + inward * 1e-4;
    }

    /// <summary>
    /// Bordas de fora no sentido horário na tela e buracos no anti-horário: assim o interior fica
    /// sempre do lado <see cref="Vec2.Perp"/> de cada aresta (à direita de quem anda por ela).
    /// </summary>
    public static List<List<Vec2>> Oriented(IReadOnlyList<List<Vec2>> loops, int[]? depths = null)
    {
        depths ??= Depths(loops);
        var result = new List<List<Vec2>>(loops.Count);
        for (var i = 0; i < loops.Count; i++)
        {
            var clockwise = Geo.SignedArea(loops[i]) > 0;
            if (clockwise == (depths[i] % 2 == 0)) result.Add(loops[i]);
            else result.Add([.. Enumerable.Reverse(loops[i])]);
        }
        return result;
    }

    /// <summary>A área coberta, descontando os buracos.</summary>
    public static double Area(IReadOnlyList<List<Vec2>> loops, int[]? depths = null)
    {
        depths ??= Depths(loops);
        var area = 0.0;
        for (var i = 0; i < loops.Count; i++)
            area += (depths[i] % 2 == 0 ? 1 : -1) * Math.Abs(Geo.SignedArea(loops[i]));
        return area;
    }

    /// <summary>Um caminho par-ímpar com um polígono fechado por contorno.</summary>
    public static SKPath ToPath(IEnumerable<IReadOnlyList<Vec2>> loops)
    {
        using var builder = new SKPathBuilder { FillType = SKPathFillType.EvenOdd };
        foreach (var loop in loops) builder.AddPoly(loop.Select(v => v.ToSKPoint()).ToArray(), close: true);
        return builder.Detach();
    }
}
