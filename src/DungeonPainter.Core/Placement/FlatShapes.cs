namespace DungeonPainter.Core;

/// <summary>Contornos prontos, em células, para as pegadas em cores chapadas.</summary>
internal static class FlatShapes
{
    public static IReadOnlyList<Vec2> Rect(Vec2 center, double width, double height, double angleDeg) =>
        new OrientedBox(center, width, height, angleDeg).Corners();

    public static IReadOnlyList<Vec2> RoundedRect(
        Vec2 center, double width, double height, double angleDeg, double corner)
    {
        corner = Math.Clamp(corner, 0, Math.Min(width, height) / 2);
        if (corner < 1e-3) return Rect(center, width, height, angleDeg);
        Vec2 u = Vec2.FromAngle(angleDeg), v = u.Perp;
        var points = new List<Vec2>();
        // Quatro quartos de círculo, no sentido horário na tela.
        foreach (var (sx, sy, start) in (ReadOnlySpan<(int, int, double)>)[(1, 1, 0), (-1, 1, 90), (-1, -1, 180), (1, -1, 270)])
        {
            var middle = center + u * (sx * (width / 2 - corner)) + v * (sy * (height / 2 - corner));
            for (var k = 0; k <= 4; k++)
                points.Add(middle + Vec2.FromAngle(angleDeg + start + k * 22.5) * corner);
        }
        return points;
    }

    public static IReadOnlyList<Vec2> Circle(Vec2 center, double radius, int segments = 28) =>
        Enumerable.Range(0, segments)
            .Select(i => center + Vec2.FromAngle(360.0 * i / segments) * radius)
            .ToList();

    /// <summary>Um traço grosso de a até b, com as pontas redondas.</summary>
    public static IReadOnlyList<Vec2> Capsule(Vec2 a, Vec2 b, double width)
    {
        var direction = (b - a).Unit;
        if (direction == default) return Circle(a, width / 2, 16);
        var angle = direction.AngleDeg;
        var points = new List<Vec2>();
        for (var k = 0; k <= 8; k++) points.Add(b + Vec2.FromAngle(angle - 90 + k * 22.5) * (width / 2));
        for (var k = 0; k <= 8; k++) points.Add(a + Vec2.FromAngle(angle + 90 + k * 22.5) * (width / 2));
        return points;
    }

    /// <summary>Uma bola em cada centro e uma ponte entre cada par ligado, tudo numa mancha só.</summary>
    public static IReadOnlyList<IReadOnlyList<Vec2>> Blob(
        IReadOnlyList<Vec2> centers, IEnumerable<(int A, int B)> links, double width) =>
        [
            .. centers.Select(c => Circle(c, width / 2, 20)),
            .. links.Select(l => Capsule(centers[l.A], centers[l.B], width)),
        ];

    /// <summary>Um traço grosso ao longo de uma linha quebrada.</summary>
    public static IReadOnlyList<IReadOnlyList<Vec2>> Stroke(IReadOnlyList<Vec2> points, double width, bool closed)
    {
        var contours = new List<IReadOnlyList<Vec2>>();
        var count = closed ? points.Count : points.Count - 1;
        for (var i = 0; i < count; i++) contours.Add(Capsule(points[i], points[(i + 1) % points.Count], width));
        if (points.Count == 1) contours.Add(Circle(points[0], width / 2, 16));
        return contours;
    }
}
