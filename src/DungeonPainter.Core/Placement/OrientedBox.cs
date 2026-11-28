namespace DungeonPainter.Core;

/// <summary>Um retângulo girado, em células: a pegada de uma peça sólida.</summary>
/// <param name="Width">Ao longo de <paramref name="AngleDeg"/>.</param>
internal readonly record struct OrientedBox(Vec2 Center, double Width, double Height, double AngleDeg)
{
    public Vec2 Along => Vec2.FromAngle(AngleDeg);
    public Vec2 Across => Along.Perp;

    public Vec2[] Corners()
    {
        Vec2 u = Along * (Width / 2), v = Across * (Height / 2);
        return [Center - u - v, Center + u - v, Center + u + v, Center - u + v];
    }

    public bool Contains(Vec2 point, double margin = 0)
    {
        var d = point - Center;
        return Math.Abs(d.Dot(Along)) <= Width / 2 + margin && Math.Abs(d.Dot(Across)) <= Height / 2 + margin;
    }

    /// <summary>
    /// Se os dois se cruzam (com a folga pedida entre eles), o menor passo que afasta este do outro;
    /// null se não se tocam. Teste dos eixos separadores.
    /// </summary>
    public Vec2? Separation(OrientedBox other, double gap = 0)
    {
        Vec2[] axes = [Along, Across, other.Along, other.Across];
        Vec2[] mine = Corners(), theirs = other.Corners();
        var best = double.MaxValue;
        var push = Vec2.Zero;
        foreach (var axis in axes)
        {
            double minA = mine.Min(c => c.Dot(axis)), maxA = mine.Max(c => c.Dot(axis));
            double minB = theirs.Min(c => c.Dot(axis)), maxB = theirs.Max(c => c.Dot(axis));
            var overlap = Math.Min(maxA, maxB) - Math.Max(minA, minB) + gap;
            if (overlap <= 1e-9) return null;
            if (overlap >= best) continue;
            best = overlap;
            push = axis * ((Center - other.Center).Dot(axis) >= 0 ? overlap : -overlap);
        }
        return push;
    }

    public bool Overlaps(OrientedBox other, double gap = 0) => Separation(other, gap) is not null;
}
