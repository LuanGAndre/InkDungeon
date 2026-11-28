namespace DungeonPainter.Core;

/// <summary>
/// Grutas: nada de simetria nem de móveis de casa. Rochas, ossos e fungos junto das paredes, em
/// moitas (peça solta demais no meio parece erro).
/// </summary>
internal sealed partial class DecorRoomPainter
{
    /// <summary>De quanto a quanto os grupos de uma gruta ficam uns dos outros.</summary>
    private const double CaveSpacing = 1.35;

    private readonly List<Vec2> _caveSpots = [];

    /// <summary>
    /// Espalha <paramref name="count"/> peças junto das paredes, longe umas das outras, com um giro
    /// qualquer.
    /// </summary>
    private int AlongRock(string id, int count, double spacing = CaveSpacing)
    {
        if (count <= 0) return 0;
        var role = R(id);
        var half = Math.Min(role.MaxSize.Width, role.MaxSize.Height) / 2;
        var placed = 0;
        var tries = 0;
        foreach (var at in NearWallPoints(half + 0.12, half + 0.9))
        {
            if (placed >= count || tries > 40) break;
            if (_caveSpots.Any(p => Vec2.Distance(p, at) < spacing)) continue;
            tries++;
            if (!Try(new DecorSpot(role, at, Rng.Uniform(-180, 180)) { WallClearance = 0.06 })) continue;
            _caveSpots.Add(at);
            placed++;
        }
        return placed;
    }

    /// <summary>Marcas rentes ao chão, em qualquer lugar.</summary>
    private void Scattered(string id, int count)
    {
        if (count <= 0) return;
        var spots = Inner(0.5).ToList();
        Rng.Shuffle(spots);
        var placed = 0;
        var used = new List<Vec2>();
        foreach (var at in spots.Take(60))
        {
            if (placed >= count) break;
            if (used.Any(p => Vec2.Distance(p, at) < 2.2)) continue;
            if (!Try(Spot(id, at, Rng.Uniform(-180, 180)))) continue;
            used.Add(at);
            placed++;
        }
    }

    /// <summary>Uma moita: a peça grande e várias miúdas em volta, quase encostadas.</summary>
    private bool Patch(string? big, string small, int minSmall, int maxSmall, double reach)
    {
        var cluster = Numbers.NewCluster();
        Vec2? center = null;
        if (big is not null)
        {
            var role = R(big);
            var half = Math.Max(role.MaxSize.Width, role.MaxSize.Height) / 2;
            foreach (var at in NearWallPoints(half * 0.8 + 0.1, half + 0.8).Take(30))
            {
                if (_caveSpots.Any(p => Vec2.Distance(p, at) < CaveSpacing + 0.6)) continue;
                if (!Try(new DecorSpot(role, at, Rng.Uniform(-180, 180)) { Cluster = cluster, WallClearance = 0.05 }))
                    continue;
                center = at;
                break;
            }
        }
        else
        {
            foreach (var at in NearWallPoints(0.45, 1.1))
            {
                if (_caveSpots.Any(p => Vec2.Distance(p, at) < CaveSpacing + 0.4)) continue;
                center = at;
                break;
            }
        }
        if (center is not { } home) return false;
        _caveSpots.Add(home);

        var wanted = Rng.Between(minSmall, maxSmall);
        var placed = 0;
        for (var k = 0; k < wanted * 4 && placed < wanted; k++)
        {
            var at = home + Vec2.FromAngle(Rng.Uniform(0, 360)) * Rng.Uniform(big is null ? 0.25 : reach, reach + 0.45);
            if (Try(new DecorSpot(R(small), at, Rng.Uniform(-180, 180)) { Cluster = cluster, WallClearance = 0.02 }))
                placed++;
        }
        return placed > 0 || big is not null;
    }

    public void CaveLair()
    {
        DensityCap = 0.2;
        var area = Area;
        if (area >= 30 && Rng.Chance(0.45)) Camp();
        AlongRock("stalagmites", Math.Clamp((int)(area / 30), 1, 4));
        AlongRock("stalagmite", Math.Clamp((int)(area / 16), 1, 5));
        AlongRock("boulder", Math.Min(4, (int)(area / 25)));
        AlongRock(Rng.Chance(0.3) ? "beast-skeleton" : "beast-bones", 1);
        AlongRock("beast-bones", Rng.Between(1, 3), 1.0);
        if (Rng.Chance(0.4)) AlongRock("bone-heap", 1);
        Scattered("pebbles", Math.Min(4, (int)(area / 22) + 1));
        if (Rng.Chance(0.2)) Scattered("blood", 1);
    }

    /// <summary>Um acampamento: a fogueira fora do centro e os sacos de dormir em volta, cabeça para fora.</summary>
    private void Camp()
    {
        var spots = Inner(2.0)
            .Select(p => (At: p, Score: Math.Min(MouthDistance(p), 4) - Math.Abs(Vec2.Distance(p, Room.Heart) - 1.2) + Rng.Uniform(0, 0.8)))
            .OrderByDescending(c => c.Score).ThenBy(c => c.At.Y).ThenBy(c => c.At.X).Take(16);
        foreach (var (at, _) in spots)
        {
            if (!Try(new DecorSpot(R("campfire"), at, Rng.Uniform(-180, 180)) { Essential = true })) continue;
            _caveSpots.Add(at);
            var beds = Rng.Between(2, 3);
            var start = Rng.Uniform(0, 360);
            var placed = 0;
            for (var k = 0; k < 8 && placed < beds; k++)
            {
                var direction = Vec2.FromAngle(start + k * 135);
                // A cabeça aponta para longe do fogo (a arte tem a cabeça em cima).
                var spot = new DecorSpot(R("bedroll"), at + direction * 1.6, DecorArranger.Normalize(direction.AngleDeg + 90))
                    { WallClearance = 0.05 };
                if (!Try(spot)) continue;
                placed++;
                _caveSpots.Add(spot.Center);
            }
            AlongRock("sack", 1);
            if (Rng.Chance(0.5)) AlongRock("straw", 1);
            return;
        }
    }

    public void FungalGrotto()
    {
        DensityCap = 0.2;
        var area = Area;
        var patches = Math.Clamp((int)(area / 22), 2, 6);
        for (var k = 0; k < patches; k++) Patch("mushroom-giant", "mushrooms", 3, 5, 0.75);
        var glow = Rng.Between(0, 2);
        for (var k = 0; k < glow; k++) Patch(null, "mushrooms-glow", 2, 4, 0.5);
        WallGrowth("mushroom-shelf", Rng.Between(1, 3));
        AlongRock(Rng.Chance(0.6) ? "crystals-small" : "crystals", Rng.Between(1, 3));
        AlongRock("stalagmite", Rng.Between(1, 3));
        Scattered("pebbles", Rng.Between(1, 2));
        // Um ninho de aranha: sem canto para as teias, os casulos pareceriam pedras brancas soltas.
        if (Rng.Chance(0.2) && Webs(Rng.Between(2, 3)) > 0) AlongRock("cocoon", Rng.Between(2, 4), 0.8);
    }

    /// <summary>Peças que brotam da rocha: de costas para a parede, onde ela for.</summary>
    private void WallGrowth(string id, int count)
    {
        if (count <= 0) return;
        var role = R(id);
        var placed = 0;
        var used = new List<Vec2>();
        foreach (var point in NearWallPoints(0.25, 0.7))
        {
            if (placed >= count) break;
            if (_a.Map.NearestWall(point, 1.0) is not { } hit || used.Any(p => Vec2.Distance(p, point) < 2.5)) continue;
            var at = hit.Point + hit.Inward * (WallHalf - role.Overlap + role.MaxSize.Height / 2);
            if (!Try(new DecorSpot(role, at, DecorArranger.BackAngle(hit.Inward)))) continue;
            used.Add(point);
            placed++;
        }
    }
}
