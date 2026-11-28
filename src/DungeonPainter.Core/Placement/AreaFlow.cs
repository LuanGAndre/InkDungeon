namespace DungeonPainter.Core;

/// <summary>
/// Escorre até a parede: onde a faixa seca entre uma área e uma parede é de até 0,35, a área ganha um
/// "pé" até ela (num canto, até o vértice). A frente de uma poça num corredor continua arredondada.
/// </summary>
internal static class AreaFlow
{
    public const double Gap = 0.35;
    private const double MinimumBelly = 0.28; // o meio de uma mancha fica pelo menos a isto da face da parede

    /// <summary>
    /// O centro da mancha de uma armadilha pintada rente à parede, um pouco para dentro (até 0,4), para
    /// ela não sair cortada ao meio. O pé até a parede continua enchendo o que ficou para trás.
    /// </summary>
    public static Vec2 Belly(AreaScene scene, Vec2 at, double shrink)
    {
        var map = scene.Map;
        var center = at;
        foreach (var index in map.WallsNear(at, shrink + MinimumBelly))
        {
            var wall = map.Walls[index];
            if (Faced(center, wall) is not { } foot) continue;
            var missing = shrink + MinimumBelly - Vec2.Distance(center, foot);
            if (missing <= 0.01) continue;
            var moved = center + wall.Inward * Math.Min(missing, 0.4);
            if (Vec2.Distance(at, moved) <= 0.45 && map.IsFloor(moved) && map.Visible(at, moved)) center = moved;
        }
        return center;
    }

    /// <summary>
    /// Os pés das áreas redondas (um por parede perto de cada ponto). A faixa seca é a que se vê: do fim da
    /// mancha até a face da parede.
    /// </summary>
    /// <param name="spots">As armadilhas e os meios das pontes, com o raio da área em volta de cada um.</param>
    public static List<AreaPrimitive> Round(AreaScene scene, IEnumerable<(Vec2 At, double Radius)> spots, double shrink)
    {
        var map = scene.Map;
        var feet = new List<AreaPrimitive>();
        var touching = new List<(WallSegment Wall, Vec2 Foot)>();
        foreach (var (at, radius) in spots)
        {
            touching.Clear();
            var face = Math.Max(shrink, scene.WallHalf);
            foreach (var index in map.WallsNear(at, radius + Gap + face + 0.05))
            {
                var wall = map.Walls[index];
                if (Faced(at, wall) is not { } foot) continue;
                if (Vec2.Distance(at, foot) - face - radius > Gap) continue;
                if (!map.Visible(at, foot + wall.Inward * 0.03)) continue;
                feet.Add(AreaPrimitive.Capsule(at, foot, radius * 0.86));
                touching.Add((wall, foot));
            }

            // Escorre até o vértice de um canto, quando chega às duas paredes dele.
            for (var i = 0; i < touching.Count; i++)
                for (var j = i + 1; j < touching.Count; j++)
                {
                    var (first, second) = (touching[i], touching[j]);
                    if (Math.Abs(first.Wall.Direction.Dot(second.Wall.Direction)) > 0.5) continue;
                    if (Geo.LineIntersection(
                            first.Wall.A, first.Wall.Direction, second.Wall.A, second.Wall.Direction) is not { } corner ||
                        Vec2.Distance(at, corner) > (radius + Gap + shrink) * 1.45) continue;
                    var inside = corner + (first.Wall.Inward + second.Wall.Inward).Unit * 0.08;
                    if (!map.IsFloor(inside) || !map.Visible(at, inside)) continue;
                    var quad = AreaPrimitive.Hull([at, first.Foot, corner, second.Foot]);
                    if (quad.Count >= 3) feet.Add(AreaPrimitive.Convex(quad));
                }
        }
        return feet;
    }

    /// <summary>
    /// O pé da perpendicular do ponto numa parede de frente para ele; null quando cai fora do trecho (a
    /// quina de uma boca de corredor, por exemplo, não puxa nada) ou a parede está de costas.
    /// </summary>
    private static Vec2? Faced(Vec2 at, WallSegment wall)
    {
        if ((at - wall.A).Dot(wall.Inward) <= 0) return null;
        var along = (at - wall.A).Dot(wall.Direction);
        return along < -0.03 || along > wall.Length + 0.03
            ? null
            : wall.A + wall.Direction * Math.Clamp(along, 0, wall.Length);
    }

    /// <summary>
    /// Os de um fosso de bordas retas: os quadrados se esticam até a parede, e a beirada fica reta. Um
    /// lado só vai até a parede quando a maioria dele chega perto (num corredor, todo); quando só um
    /// pedaço chega, a beirada reta é melhor que um dente.
    /// </summary>
    public static List<AreaPrimitive> Square(
        AreaScene scene, IReadOnlyList<Vec2> spots, double side, double axis, double shrink)
    {
        const double Seen = 0.75; // até aqui, a parede é "daquele lado" do fosso
        var map = scene.Map;
        var found = new List<(int Spot, int Side, double Dry, Vec2[] Corners, WallSegment Wall)>();
        for (var s = 0; s < spots.Count; s++)
        {
            var at = spots[s];
            var corners = new OrientedBox(at, side, side, axis).Corners();
            foreach (var index in map.WallsNear(at, side * 0.71 + Seen + shrink + 0.05))
            {
                var wall = map.Walls[index];
                if (Faced(at, wall) is not { } foot) continue;
                var dry = corners.Min(c => (c - wall.A).Dot(wall.Inward)) - Math.Max(shrink, scene.WallHalf);
                if (dry > Seen || !map.Visible(at, foot + wall.Inward * 0.03)) continue;
                // Em qual dos quatro lados do eixo a parede está.
                var facing = (int)Math.Floor(((-wall.Inward).AngleDeg - axis + 405) / 90) % 4;
                found.Add((s, facing, dry, corners, wall));
            }
        }

        var feet = new List<AreaPrimitive>();
        foreach (var facing in found.GroupBy(f => f.Side))
        {
            var seeing = facing.Select(f => f.Spot).Distinct().Count();
            var touching = facing.Where(f => f.Dry <= Gap).Select(f => f.Spot).Distinct().Count();
            if (touching == 0 || touching < 0.6 * seeing) continue;
            foreach (var (_, _, _, corners, wall) in facing)
            {
                var reached = corners.Select(c => Geo.ClosestOnSegment(c, wall.A, wall.B).Point);
                var hull = AreaPrimitive.Hull(corners.Concat(reached));
                if (hull.Count >= 3) feet.Add(AreaPrimitive.Convex(hull));
            }
        }
        return feet;
    }
}
