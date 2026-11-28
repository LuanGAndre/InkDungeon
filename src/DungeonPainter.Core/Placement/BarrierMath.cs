namespace DungeonPainter.Core;

/// <summary>Contas de plano que as cercas usam: eixos de um grupo de pontos, ângulos e formas.</summary>
internal static class BarrierMath
{
    /// <summary>O ângulo entre dois vetores, de 0 a 180 graus.</summary>
    public static double AngleBetween(Vec2 u, Vec2 v) => Math.Abs(Math.Atan2(u.Cross(v), u.Dot(v))) * (180 / Math.PI);

    /// <summary>A diferença entre duas direções de reta (sem sentido), de 0 a 90 graus.</summary>
    public static double LineDiff(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 180));

    public static Vec2 Centroid(IReadOnlyList<Vec2> points)
    {
        var sum = Vec2.Zero;
        foreach (var p in points) sum += p;
        return sum / Math.Max(1, points.Count);
    }

    /// <summary>
    /// O eixo principal dos pontos (a reta que melhor passa por eles) e quanto eles se espalham ao
    /// longo dele e de través (desvios-padrão).
    /// </summary>
    public static (Vec2 Center, Vec2 Axis, double Major, double Minor) Pca(IReadOnlyList<Vec2> points)
    {
        var c = Centroid(points);
        double xx = 0, yy = 0, xy = 0;
        foreach (var p in points)
        {
            var d = p - c;
            xx += d.X * d.X;
            yy += d.Y * d.Y;
            xy += d.X * d.Y;
        }
        var angle = 0.5 * Math.Atan2(2 * xy, xx - yy);
        var axis = new Vec2(Math.Cos(angle), Math.Sin(angle));
        var n = Math.Max(1, points.Count);
        var along = points.Sum(p => Math.Pow((p - c).Dot(axis), 2)) / n;
        var across = points.Sum(p => Math.Pow((p - c).Dot(axis.Perp), 2)) / n;
        return (c, axis, Math.Sqrt(along), Math.Sqrt(across));
    }

    /// <summary>Do menor ao maior valor de <c>p · direção</c>.</summary>
    public static (double Min, double Max) Extent(IEnumerable<Vec2> points, Vec2 direction)
    {
        double min = double.MaxValue, max = double.MinValue;
        foreach (var p in points)
        {
            var v = p.Dot(direction);
            min = Math.Min(min, v);
            max = Math.Max(max, v);
        }
        return min > max ? (0, 0) : (min, max);
    }

    /// <summary>A largura dos pontos de través ao eixo principal.</summary>
    public static double Thickness(IReadOnlyList<Vec2> points)
    {
        if (points.Count < 3) return 0;
        var (_, axis, _, _) = Pca(points);
        var (min, max) = Extent(points, axis.Perp);
        return max - min;
    }

    public static double Diameter(IReadOnlyList<Vec2> points)
    {
        var best = 0.0;
        for (var i = 0; i < points.Count; i++)
            for (var j = i + 1; j < points.Count; j++)
                best = Math.Max(best, Vec2.Distance(points[i], points[j]));
        return best;
    }

    /// <summary>Se os pontos dão a volta num miolo vazio, como um anel.</summary>
    public static bool IsRingLike(IReadOnlyList<Vec2> points)
    {
        if (points.Count < 5) return false;
        var c = Centroid(points);
        var radii = points.Select(p => Vec2.Distance(p, c)).ToList();
        var mean = radii.Average();
        if (mean < 0.7 || radii.Any(r => r < 0.78 * mean || r > 1.22 * mean)) return false;
        var angles = points.Select(p => (p - c).AngleDeg).Order().ToList();
        var gap = angles[0] + 360 - angles[^1];
        for (var i = 1; i < angles.Count; i++) gap = Math.Max(gap, angles[i] - angles[i - 1]);
        return gap <= 100;
    }

    /// <summary>
    /// Se três ou quatro pontos formam um L limpo: um caminho com uma única quina de 60 a 120 graus.
    /// </summary>
    public static bool IsCleanL(IReadOnlyList<Vec2> points)
    {
        if (points.Count is < 3 or > 4) return false;

        // A árvore mais curta que liga os pontos; num L ela é o próprio caminho.
        var links = Enumerable.Range(0, points.Count).Select(_ => new List<int>()).ToArray();
        var inside = new List<int> { 0 };
        while (inside.Count < points.Count)
        {
            var best = (A: -1, B: -1, D: double.MaxValue);
            foreach (var a in inside)
                for (var b = 0; b < points.Count; b++)
                {
                    if (inside.Contains(b)) continue;
                    var d = Vec2.Distance(points[a], points[b]);
                    if (d < best.D - 1e-9) best = (a, b, d);
                }
            if (best.D < 0.75) return false;
            links[best.A].Add(best.B);
            links[best.B].Add(best.A);
            inside.Add(best.B);
        }
        if (links.Any(l => l.Count > 2)) return false;

        var corners = 0;
        for (var i = 0; i < points.Count; i++)
        {
            if (links[i].Count != 2) continue;
            var turn = AngleBetween(points[i] - points[links[i][0]], points[links[i][1]] - points[i]);
            if (turn is >= 60 and <= 120) corners++;
            else if (turn > 25) return false;
        }
        return corners == 1;
    }

    /// <summary>O contorno convexo dos pontos.</summary>
    public static List<Vec2> Hull(IReadOnlyList<Vec2> points)
    {
        var sorted = points.OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (sorted.Count < 3) return sorted;
        var hull = new List<Vec2>();
        for (var pass = 0; pass < 2; pass++)
        {
            var start = hull.Count;
            foreach (var p in sorted)
            {
                while (hull.Count >= start + 2 && (hull[^1] - hull[^2]).Cross(p - hull[^2]) <= 0)
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
            sorted.Reverse();
        }
        return hull;
    }

    /// <summary>Se os lados do polígono não se cruzam.</summary>
    public static bool IsSimple(IReadOnlyList<Vec2> loop)
    {
        var n = loop.Count;
        for (var i = 0; i < n; i++)
            for (var j = i + 2; j < n; j++)
            {
                if (i == 0 && j == n - 1) continue;
                if (Geo.SegmentsCross(loop[i], loop[(i + 1) % n], loop[j], loop[(j + 1) % n])) return false;
            }
        return true;
    }

    public static double DistanceToPolyline(Vec2 point, IReadOnlyList<Vec2> line, bool closed)
    {
        if (line.Count == 1) return Vec2.Distance(point, line[0]);
        var best = double.MaxValue;
        var count = closed ? line.Count : line.Count - 1;
        for (var i = 0; i < count; i++)
            best = Math.Min(best, Geo.DistanceToSegment(point, line[i], line[(i + 1) % line.Count]));
        return best;
    }
}
