namespace DungeonPainter.Core;

// As guilhotinas: grandes (1,25 x 1,5), com a travessa seguindo a fileira ou o anel, todas viradas
// para o mesmo lado; sozinhas, encostadas na parede ou atravessadas no corredor.

internal static partial class FixtureArranger
{
    private const double SolidBudget = 0.6;
    private const double RowBudget = 0.5;
    private const double GuillotineReach = 1.6;

    // A pegada visível da arte, em células, e o tamanho normal dela no mapa.
    private const double GuillotineArtWidth = 1.29, GuillotineArtLength = 1.57;
    private const double GuillotineScale = 0.96, GuillotineMinScale = 0.55;

    /// <summary>Onde uma guilhotina quer ficar. O centro depende do tamanho (encostada na parede).</summary>
    private sealed record GuillotinePose(
        TrapEntry Entry, double Angle, double Scale, Func<double, Vec2> CenterFor, double Budget, string Name);

    public static void ArrangeLargeDevices(PlacementContext context)
    {
        var entries = context.UnclaimedTraps(TrapBehavior.Guillotine).Where(t => OnMap(context, t.At)).ToList();
        if (entries.Count == 0) return;
        var world = FixtureWorld.AfterDoors(context);

        var poses = new List<GuillotinePose>();
        foreach (var cluster in FixtureCluster.Find(entries, GuillotineReach, (a, b) => world.Linked(a.At, b.At)))
        {
            if (cluster.Members.Count == 1) poses.Add(LoneGuillotine(world, cluster.Members[0]));
            else poses.AddRange(GuillotineGroup(world, cluster));
        }

        var placed = new FixtureGrid<OrientedBox>();
        var blocks = new List<OrientedBox>();
        foreach (var pose in poses.OrderBy(p => p.Entry.Order)) blocks.AddRange(PlaceGuillotine(world, pose, placed));
        // Só no fim, para uma guilhotina não contar duas vezes contra a vizinha.
        foreach (var box in blocks) world.Block(box, low: true);
    }

    private static GuillotinePose LoneGuillotine(FixtureWorld world, TrapEntry entry)
    {
        var at = world.OnFloor(entry.At);
        var w = world.W;
        var builtIn = Math.Max(0, w - 0.05);

        if (world.Corridor(at, 2.6) is { } corridor)
        {
            // No corredor a travessa o atravessa, virada para quem chega, e cabe na largura dele.
            var facing = corridor.Axis * (corridor.Axis.Dot(world.Threat(at)) >= 0 ? 1 : -1);
            var free = corridor.Width - 2 * Math.Max(0, w - 0.02);
            var scale = Math.Clamp(free / GuillotineArtWidth, GuillotineMinScale, GuillotineScale);
            var middle = corridor.Centred(at);
            return new GuillotinePose(
                entry, FixtureMath.Turn360(facing.AngleDeg - 90), scale, _ => middle, SolidBudget,
                $"{entry.Name} atravessada no corredor");
        }

        var reach = w + GuillotineArtLength * GuillotineScale / 2 + 0.35;
        if (world.Wall(at, reach) is { } wall && world.Backed(
                wall.At(at, builtIn + GuillotineArtLength * GuillotineScale / 2), wall.Normal,
                builtIn + GuillotineArtLength * GuillotineScale / 2 + 0.2, 0.35))
        {
            var mount = wall;
            FixtureWall? side = null;
            if (world.Corner(at, reach) is var (first, second))
            {
                // No canto, o comprimento corre pela parede mais longa: a outra é a do fundo.
                var longFirst = Math.Max(
                    world.WallRun(first, first.Normal.Perp), world.WallRun(first, -first.Normal.Perp));
                var longSecond = Math.Max(
                    world.WallRun(second, second.Normal.Perp), world.WallRun(second, -second.Normal.Perp));
                (mount, side) = longFirst <= longSecond ? (first, second) : (second, first);
            }
            Vec2 CenterFor(double s)
            {
                var center = mount.At(at, builtIn + GuillotineArtLength * s / 2);
                if (side is not { } other) return center;
                var half = builtIn + GuillotineArtWidth * s / 2;
                return other.Depth(center) - half is > 0 and <= 0.35 ? other.At(center, half) : center;
            }
            return new GuillotinePose(
                entry, FixtureMath.Turn360(mount.Normal.AngleDeg - 90), GuillotineScale, CenterFor, SolidBudget,
                entry.Name);
        }

        // Em campo aberto: no eixo da sala, com a travessa virada para quem chega.
        var axis = world.Axis(at);
        var front = FixtureMath.Closest(axis, world.Threat(at));
        return new GuillotinePose(
            entry, FixtureMath.Turn360(front - 90), GuillotineScale, _ => at, SolidBudget, entry.Name);
    }

    private static IEnumerable<GuillotinePose> GuillotineGroup(FixtureWorld world, FixtureCluster cluster)
    {
        var members = cluster.Members;
        var count = members.Count;
        var at = members.Select(m => world.OnFloor(m.At)).ToList();
        var tangents = Enumerable.Range(0, count)
            .Select(i => GroupTangent(world, cluster, at, i))
            .ToList();

        var middle = Middle(at);
        var extent = at.Max(p => Vec2.Distance(p, middle)) * 2;
        // Um "arraste" de dois não conta: dois cliques podem cair a 1,000 um do outro por acaso.
        var clicked = members.GroupBy(m => m.Stroke).Max(g => g.Count()) <= 2;
        if (count >= 3 && extent <= 2.4 && clicked &&
            tangents.Any(t => Math.Abs(FixtureMath.Diff(t.AngleDeg, tangents[0].AngleDeg, 180)) > 40))
        {
            // Um amontoado: todas no mesmo eixo.
            var axis = Vec2.FromAngle(world.Axis(middle));
            tangents = tangents.Select(_ => axis).ToList();
        }
        tangents = tangents
            .Select((t, i) => Vec2.FromAngle(FixtureMath.Snap(t.AngleDeg, world.Axis(at[i]), 12)))
            .ToList();

        var ring = IsRing(at, middle);
        Vec2 Preferred(int i)
        {
            if (ring) return (at[i] - middle).Unit;
            return world.Wall(at[i], 1.6) is { } wall && Math.Abs(wall.Normal.Dot(tangents[i])) < 0.5
                ? wall.Normal
                : world.Threat(at[i]);
        }

        // A frente (o lado da travessa) combina entre vizinhas, a partir da mais antiga.
        var fronts = tangents.Select(t => t.Perp).ToArray();
        var done = new bool[count];
        for (var start = 0; start < count; start++)
        {
            if (done[start]) continue;
            if (fronts[start].Dot(Preferred(start)) < 0) fronts[start] = -fronts[start];
            done[start] = true;
            var queue = new Queue<int>([start]);
            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                foreach (var j in cluster.Neighbours(i))
                {
                    if (done[j]) continue;
                    var agree = fronts[j].Dot(fronts[i]);
                    if (ring || Math.Abs(agree) <= 0.25)
                    {
                        if (fronts[j].Dot(Preferred(j)) < 0) fronts[j] = -fronts[j];
                    }
                    else if (agree < 0) fronts[j] = -fronts[j];
                    done[j] = true;
                    queue.Enqueue(j);
                }
            }
        }

        // Um tamanho só para o grupo: as vizinhas na fileira se encostam sem se cobrir.
        var scale = GuillotineScale;
        for (var i = 0; i < count; i++)
            foreach (var j in cluster.Neighbours(i))
            {
                // Só os vizinhos da mesma reta apertam o tamanho: a quina de um L não encolhe tudo.
                var d = at[j] - at[i];
                var along = Math.Abs(d.Dot(tangents[i]));
                if ((ring || Math.Abs(tangents[i].Dot(tangents[j])) >= 0.93) && along >= 0.7 * d.Length &&
                    along > 0.3)
                    scale = Math.Min(scale, (along + 0.02) / GuillotineArtWidth);
            }
        var positions = at.ToArray();
        for (var i = 0; i < count; i++)
        {
            if (world.Corridor(at[i], 2.6) is not { } corridor ||
                Math.Abs(corridor.Chord.Direction.Dot(tangents[i])) < 0.8) continue;

            // Atravessadas lado a lado num corredor: dividem a largura dele.
            var section = Enumerable.Range(0, count)
                .Where(j => Math.Abs((at[j] - at[i]).Dot(corridor.Axis)) < 0.6)
                .OrderBy(j => corridor.Offset(at[j]))
                .ToList();
            var free = corridor.Width - 2 * Math.Max(0, world.W - 0.02);
            scale = Math.Min(scale, free / (section.Count * GuillotineArtWidth));
            var slot = free / section.Count;
            var k = section.IndexOf(i);
            positions[i] = corridor.Centred(at[i]) + corridor.Chord.Direction * (-free / 2 + slot * (k + 0.5));
        }
        scale = Math.Clamp(scale, GuillotineMinScale, GuillotineScale);

        for (var i = 0; i < count; i++)
        {
            var position = positions[i];
            yield return new GuillotinePose(
                members[i], FixtureMath.Turn360(fronts[i].AngleDeg - 90), scale, _ => position, RowBudget,
                members[i].Name);
        }
    }

    /// <summary>A direção da fileira num membro: pelo arraste, ou pelos vizinhos mais opostos.</summary>
    private static Vec2 GroupTangent(FixtureWorld world, FixtureCluster cluster, IReadOnlyList<Vec2> at, int i)
    {
        var members = cluster.Members;
        var stroke = members[i].Stroke;
        int? previous = null, next = null;
        for (var j = 0; j < members.Count; j++)
        {
            if (j == i || members[j].Stroke != stroke || Vec2.Distance(at[i], at[j]) > GuillotineReach) continue;
            if (members[j].Order < members[i].Order) previous = j;
            else next ??= j;
        }
        if (previous is { } p && next is { } n)
        {
            // Na quina de um arraste, a peça segue o braço que chega, não a bissetriz.
            Vec2 into = (at[i] - at[p]).Unit, onward = (at[n] - at[i]).Unit;
            return into.Dot(onward) < 0.5 ? into : (at[n] - at[p]).Unit;
        }
        if (previous is { } before) return (at[i] - at[before]).Unit;
        if (next is { } after) return (at[after] - at[i]).Unit;

        var near = cluster.Neighbours(i).Take(4).Where(j => Vec2.Distance(at[i], at[j]) > 0.05).ToList();
        if (near.Count == 0) return Vec2.FromAngle(world.Axis(at[i]));
        var opposite = (from a in near
                from b in near
                where a < b
                let dot = (at[a] - at[i]).Unit.Dot((at[b] - at[i]).Unit)
                where dot < -0.65
                orderby dot, a, b
                select (A: a, B: b, Found: true))
            .FirstOrDefault();
        return opposite.Found ? (at[opposite.B] - at[opposite.A]).Unit : (at[near[0]] - at[i]).Unit;
    }

    /// <summary>Cinco ou mais em volta do meio, mais ou menos à mesma distância.</summary>
    private static bool IsRing(IReadOnlyList<Vec2> points, Vec2 middle)
    {
        if (points.Count < 5) return false;
        var radii = points.Select(p => Vec2.Distance(p, middle)).ToList();
        var mean = radii.Average();
        if (mean < 0.8 || Math.Sqrt(radii.Average(r => (r - mean) * (r - mean))) > 0.22 * mean) return false;
        var angles = points.Select(p => FixtureMath.Turn360((p - middle).AngleDeg)).Order().ToList();
        var gap = Enumerable.Range(0, angles.Count)
            .Max(i => FixtureMath.Turn360(angles[(i + 1) % angles.Count] - angles[i]));
        return gap < 100;
    }

    private static IReadOnlyList<FitPart> GuillotineParts(double scale, double margin) =>
    [
        new(Vec2.Zero, 0.55 * scale, GuillotineArtLength * scale, margin),
        new(new Vec2(0, 0.59 * scale), GuillotineArtWidth * scale, 0.38 * scale, margin),
    ];

    /// <returns>A silhueta sólida da guilhotina posta: a prancha e a travessa.</returns>
    private static IEnumerable<OrientedBox> PlaceGuillotine(
        FixtureWorld world, GuillotinePose pose, FixtureGrid<OrientedBox> placed)
    {
        var anchor = pose.Entry.At;
        var margin = Math.Max(0, world.W - 0.06);
        var scale = pose.Scale;
        Vec2? center = null;
        // Sem lugar fora da faixa das portas, vale chegar mais perto delas, mas nunca passar por cima da barra.
        foreach (var depth in (ReadOnlySpan<double>)[0.9, DoorBar])
        {
            var obstacles = world.SolidsNear(anchor, 3).Select(b => new Obstacle(b, FixtureWorld.SolidOverlap))
                .Concat(placed.Near(anchor, 3).Select(b => new Obstacle(b, 0.04))) // lado a lado, só se encostam
                .Concat(world.StairsNear(anchor, 3).Select(b => new Obstacle(b, 0)))
                .Concat(world.PitsNear(anchor, 3).Select(b => new Obstacle(b, 0.1)))
                .Concat(world.FenceBoxes(anchor, 3).Select(b => new Obstacle(b, FixtureWorld.SolidOverlap)))
                .Concat(world.DoorZones(anchor, 3, depth).Select(b => new Obstacle(b, 0.03)))
                .ToList();
            foreach (var factor in (ReadOnlySpan<double>)[1, 0.88, 0.76, 0.66])
            {
                scale = Math.Max(Math.Min(GuillotineMinScale, pose.Scale), pose.Scale * factor);
                center = world.Settle(
                    pose.CenterFor(scale), pose.Angle, GuillotineParts(scale, margin), GuillotineArtWidth * scale,
                    GuillotineArtLength * scale, anchor, pose.Budget, obstacles);
                if (center is not null) break;
            }
            if (center is not null) break;
        }
        // Sem lugar: fica onde foi pintada, menor (o que passar do chão é recortado).
        var at = center ?? world.Fallback(anchor, anchor, pose.Budget);
        var kind = pose.Entry.Profile!.Name;

        world.Context.Add(new ObjectPiece(
            pose.Entry.Profile, at, GuillotineArtWidth * scale, GuillotineArtLength * scale, pose.Angle,
            center is null ? $"{pose.Entry.Name} (sem espaço)" : pose.Name, [pose.Entry.Item])
        {
            ArtMode = FixtureArtMode.Fitted,
            Flat = FixtureShapes.Guillotine(at, scale, pose.Angle, kind),
        });
        var silhouette = GuillotineParts(scale, 0).Select(part => part.At(at, pose.Angle)).ToList();
        foreach (var box in silhouette) placed.Add(box, box.Center, box.Center, FixtureMath.Radius(box));
        return silhouette;
    }
}
