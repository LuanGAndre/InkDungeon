namespace InkDungeon.Core;

/// <summary>
/// Até onde uma luz chega: o que se vê dela em linha reta, parando nas paredes e nas portas fechadas.
/// </summary>
internal sealed class LightSight
{
    // A luz entra um nada no que a barrou, para a face da parede sair iluminada. Menos que a parede mais fina (0,3).
    private const double IntoWall = 0.12;
    private const double OffWall = 0.15;
    private const int CircleRays = 120;
    private const double PastCorner = 0.0006; // radianos

    private readonly FloorMap _map;
    private readonly List<(Vec2 A, Vec2 B)> _blockers = [];

    public LightSight(FreeSketch sketch, MapLayout layout)
    {
        _map = sketch.Map;
        foreach (var loop in _map.Loops)
            for (var i = 0; i < loop.Count; i++)
                _blockers.Add((loop[i], loop[(i + 1) % loop.Count]));
        foreach (var door in layout.Pieces.OfType<DoorPiece>())
            if (door.Form != DoorForm.Loose)
                _blockers.Add((door.Chord.A, door.Chord.B));
    }

    /// <summary>
    /// De onde a luz sai de verdade: um ponto de chão. Uma que caiu em cima da parede (uma tocha, um clique na
    /// beirada) passa para o lado de dentro; null se está fundo na rocha.
    /// </summary>
    public Vec2? Source(Vec2 at)
    {
        if (_map.NearestWall(at, 0.8) is not { } wall) return _map.IsFloor(at) ? at : null;
        if (_map.IsFloor(at) && wall.Distance >= OffWall) return at;
        var moved = wall.Point + wall.Inward * OffWall;
        return _map.IsFloor(moved) ? moved : null;
    }

    /// <summary>O contorno do que a luz alcança, até <paramref name="radius"/> quadrados.</summary>
    public IReadOnlyList<Vec2> From(Vec2 source, double radius)
    {
        var near = _blockers.Where(s => DistanceTo(s.A, s.B, source) <= radius).ToList();

        // Um raio a cada tanto em volta, e um de cada lado de cada quina: é o que faz a sombra sair reta.
        var angles = new List<double>();
        for (var k = 0; k < CircleRays; k++) angles.Add(-Math.PI + k * Math.Tau / CircleRays);
        foreach (var (a, b) in near)
        foreach (var end in new[] { a, b })
        {
            var to = end - source;
            var angle = Math.Atan2(to.Y, to.X);
            angles.Add(angle - PastCorner);
            angles.Add(angle + PastCorner);
        }
        angles = angles.Select(a => Math.IEEERemainder(a, Math.Tau)).Order().ToList();

        var outline = new List<Vec2>(angles.Count);
        foreach (var angle in angles)
        {
            var ray = new Vec2(Math.Cos(angle), Math.Sin(angle));
            var reach = radius;
            foreach (var (a, b) in near)
            {
                var side = b - a;
                var cross = ray.X * side.Y - ray.Y * side.X;
                if (Math.Abs(cross) < 1e-12) continue;
                var to = a - source;
                var along = (to.X * side.Y - to.Y * side.X) / cross;
                var across = (to.X * ray.Y - to.Y * ray.X) / cross;
                if (along > 0 && along < reach && across is >= -1e-9 and <= 1 + 1e-9) reach = along;
            }
            outline.Add(source + ray * Math.Min(radius, reach + IntoWall));
        }
        return outline;
    }

    private static double DistanceTo(Vec2 a, Vec2 b, Vec2 at)
    {
        var side = b - a;
        var length = side.Dot(side);
        var t = length == 0 ? 0 : Math.Clamp((at - a).Dot(side) / length, 0, 1);
        return Vec2.Distance(at, a + side * t);
    }
}
