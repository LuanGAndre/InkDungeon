namespace DungeonPainter.Core;

// A besta nunca atira numa parede: presa nela com a coronha encostada, atirando para o lado livre;
// no canto, na diagonal; no corredor, atravessando se estiver de um lado, ou ao longo dele; no meio
// da sala, para quem chega. As de uma mesma parede ficam paralelas e alinhadas.

internal static partial class FixtureArranger
{
    private const double CrossbowWidth = 0.83, CrossbowLength = 0.96;

    /// <summary>Do centro da besta até a ponta da coronha.</summary>
    private const double CrossbowButt = 0.48;

    /// <summary>O chão que a besta precisa ter à frente, do centro até a face da parede.</summary>
    internal const double CrossbowAhead = 1.5;

    private enum CrossbowMount { Wall, Corner, Along, Open }

    private sealed class CrossbowPose
    {
        public required TrapEntry Entry { get; init; }
        public required CrossbowMount Mount { get; set; }
        public required Vec2 Center { get; set; }
        public required Vec2 Aim { get; set; }

        /// <summary>Um pouco menor quando é preciso para sobrar chão à frente num corredor de 2.</summary>
        public double Scale { get; init; } = 1;
    }

    /// <summary>Se há chão para o virote: reto e um pouco para cada lado.</summary>
    private static bool AimClear(FixtureWorld world, Vec2 from, Vec2 aim)
    {
        if (world.Ahead(from, aim, 4) < CrossbowAhead) return false;
        var side = aim.Perp * 0.2;
        return world.Ahead(from + side, aim, 4) >= 1.0 && world.Ahead(from - side, aim, 4) >= 1.0;
    }

    private static CrossbowPose PoseCrossbow(FixtureWorld world, TrapEntry entry)
    {
        var at = world.OnFloor(entry.At);
        var anchor = entry.At;
        var w = world.W;
        var stock = Math.Max(0, w - 0.05); // a coronha entra um tico na parede
        var mountDepth = stock + CrossbowButt;
        var threat = world.Threat(at);
        CrossbowPose Pose(CrossbowMount mount, Vec2 center, Vec2 aim) =>
            new() { Entry = entry, Mount = mount, Center = center, Aim = aim };

        if (world.Corridor(at, 3.6) is { } corridor)
        {
            var offset = corridor.Offset(at);
            if (Math.Abs(offset) > 0.15)
            {
                // Fora do meio: presa na parede desse lado, atravessando o corredor.
                var side = offset > 0 ? corridor.Chord.B : corridor.Chord.A;
                var inward = (corridor.Chord.Middle - side).Unit;
                var normal = Vec2.FromAngle(
                    FixtureMath.Snap(inward.AngleDeg, world.Axis(side), 12));
                var wall = new FixtureWall(side, normal, 0, -1);
                // Num corredor de 2, um tico menor, para sobrar 1,5 de chão à frente.
                var fit = Math.Min(1, (corridor.Width - CrossbowAhead - 0.01 - stock) / CrossbowButt);
                if (fit >= 0.86)
                {
                    var center = wall.At(at, stock + CrossbowButt * fit);
                    if (Vec2.Distance(center, anchor) <= SolidBudget && AimClear(world, center, normal))
                        return new CrossbowPose
                        {
                            Entry = entry, Mount = CrossbowMount.Wall, Center = center, Aim = normal, Scale = fit,
                        };
                }
            }

            // Ao longo do corredor, para quem chega.
            var axis = corridor.Axis * (corridor.Axis.Dot(threat) >= 0 ? 1 : -1);
            var middle = Math.Abs(offset) <= 0.15 ? corridor.Centred(at) : at;
            foreach (var aim in (ReadOnlySpan<Vec2>)[axis, -axis])
            {
                if (!AimClear(world, middle, aim)) continue;
                // Com o fundo do corredor logo atrás, a coronha encosta nele.
                if (world.Map.Raycast(middle, -aim, 1.6) is { } behind)
                {
                    var backed = middle + aim * (mountDepth - behind.Distance);
                    if (Vec2.Distance(backed, anchor) <= SolidBudget && AimClear(world, backed, aim))
                        return Pose(CrossbowMount.Along, backed, aim);
                }
                return Pose(CrossbowMount.Along, middle, aim);
            }
        }

        // Canto de verdade: as duas paredes a menos de 1; senão vale a mais próxima.
        if (world.Corner(at, 0.95) is var (first, second) &&
            Geo.LineIntersection(first.Point, first.Normal.Perp, second.Point, second.Normal.Perp) is { } vertex)
        {
            // No canto: a coronha no vértice, atirando pela bissetriz.
            var bisector = (first.Normal + second.Normal).Unit;
            var reach = stock / Math.Max(0.35, bisector.Dot(first.Normal)) + CrossbowButt;
            var center = vertex + bisector * reach;
            if (Vec2.Distance(center, anchor) <= SolidBudget + 0.1 && AimClear(world, center, bisector))
                return Pose(CrossbowMount.Corner, center, bisector);
        }

        if (world.Wall(at, 1.2) is { } near)
        {
            var center = near.At(at, mountDepth);
            if (Vec2.Distance(center, anchor) <= SolidBudget + 0.05 && AimClear(world, center, near.Normal) &&
                world.Backed(center, near.Normal, mountDepth + 0.2, 0.2))
                return Pose(CrossbowMount.Wall, center, near.Normal);
        }

        // Ao lado de uma porta, sem parede onde se prender, atira atravessando-a.
        if (ThroughDoor(world, at) is { } through && AimClear(world, at, through))
            return Pose(CrossbowMount.Open, at, through);
        if (AimClear(world, at, threat)) return Pose(CrossbowMount.Open, at, threat);
        return Pose(CrossbowMount.Open, at, ClearestAim(world, at, threat));
    }

    /// <summary>A direção que atravessa a porta ao lado (até 0,9), saindo do lado de cá.</summary>
    private static Vec2? ThroughDoor(FixtureWorld world, Vec2 at) => world.DoorwaysNear(at, 1.2)
        .Where(c => c.DistanceTo(at) <= 0.9 && Math.Abs((at - c.Middle).Dot(c.Normal)) > 0.15)
        .OrderBy(c => c.DistanceTo(at))
        .Select(c => (Vec2?)(c.Normal * -Math.Sign((at - c.Middle).Dot(c.Normal))))
        .FirstOrDefault();

    /// <summary>A direção com chão de sobra mais perto da preferida; sem nenhuma, a mais comprida.</summary>
    private static Vec2 ClearestAim(FixtureWorld world, Vec2 at, Vec2 preferred)
    {
        var best = preferred;
        var score = double.NegativeInfinity;
        for (var k = 0; k < 24; k++)
        {
            var aim = Vec2.FromAngle(preferred.AngleDeg + 15 * k);
            var ahead = world.Ahead(at, aim, 8);
            var value = (AimClear(world, at, aim) ? 100 : 0) + Math.Min(ahead, 4) -
                        Math.Abs(FixtureMath.Diff(aim.AngleDeg, preferred.AngleDeg)) / 90;
            if (value <= score + 1e-9) continue;
            score = value;
            best = aim;
        }
        return best;
    }

    private static List<CrossbowPose> PoseCrossbows(FixtureWorld world, IReadOnlyList<TrapEntry> entries)
    {
        var poses = entries.Select(e => PoseCrossbow(world, e)).ToList();
        var inBattery = AlignBatteries(world, poses);
        AimClumps(world, poses);

        // Uma besta sozinha na parede pode girar um pouco (até 20 graus) para a porta que vigia.
        for (var i = 0; i < poses.Count; i++)
        {
            var pose = poses[i];
            if (pose.Mount != CrossbowMount.Wall || inBattery[i]) continue;
            var door = world.DoorwaysNear(pose.Center, 4)
                .Select(c => c.Middle)
                .Where(m => Vec2.Distance(m, pose.Center) is >= 0.8 and <= 4 && world.Map.Visible(pose.Center, m))
                .Select(m => (Middle: m, Turn: FixtureMath.Diff((m - pose.Center).AngleDeg, pose.Aim.AngleDeg)))
                .Where(t => Math.Abs(t.Turn) < 70)
                .OrderBy(t => Vec2.Distance(t.Middle, pose.Center))
                .FirstOrDefault();
            if (door == default) continue;
            var turned = pose.Aim.Rotate(Math.Clamp(door.Turn, -20, 20));
            if (AimClear(world, pose.Center, turned)) pose.Aim = turned;
        }
        return poses;
    }

    /// <summary>
    /// As bestas presas lado a lado na mesma parede apontam igual e ficam à mesma distância dela.
    /// Devolve quais fazem parte de uma fileira assim.
    /// </summary>
    private static bool[] AlignBatteries(FixtureWorld world, List<CrossbowPose> poses)
    {
        var inBattery = new bool[poses.Count];
        var mounted = Enumerable.Range(0, poses.Count).Where(i => poses[i].Mount == CrossbowMount.Wall).ToList();
        var grid = new FixtureGrid<int>();
        foreach (var i in mounted) grid.Add(i, poses[i].Center, poses[i].Center);
        var taken = new HashSet<int>();
        foreach (var start in mounted)
        {
            if (!taken.Add(start)) continue;
            var row = new List<int> { start };
            for (var k = 0; k < row.Count; k++)
            {
                var a = poses[row[k]];
                foreach (var j in grid.Near(a.Center, 2.7))
                {
                    if (taken.Contains(j)) continue;
                    var b = poses[j];
                    var d = b.Center - a.Center;
                    if (Math.Abs(FixtureMath.Diff(a.Aim.AngleDeg, b.Aim.AngleDeg)) > 10 ||
                        Math.Abs(d.Dot(a.Aim)) > 0.35 || Math.Abs(d.Dot(a.Aim.Perp)) > 2.6 ||
                        !world.Linked(a.Center, b.Center)) continue;
                    taken.Add(j);
                    row.Add(j);
                }
            }
            if (row.Count < 2) continue;

            var aim = poses[row.Min()].Aim;
            var depth = row.Average(i => poses[i].Center.Dot(aim));
            foreach (var i in row)
            {
                inBattery[i] = true;
                var center = poses[i].Center + aim * (depth - poses[i].Center.Dot(aim));
                if (!AimClear(world, center, aim)) continue;
                poses[i].Center = center;
                poses[i].Aim = aim;
            }
        }
        return inBattery;
    }

    /// <summary>
    /// Bestas soltas juntas: num amontoado, todas miram o mesmo alvo; em fileira, ficam paralelas,
    /// atravessadas na fileira.
    /// </summary>
    private static void AimClumps(FixtureWorld world, List<CrossbowPose> poses)
    {
        var free = poses.Where(p => p.Mount == CrossbowMount.Open).ToList();
        var byEntry = free.ToDictionary(p => p.Entry);
        foreach (var cluster in FixtureCluster.Find(
                     free.Select(p => p.Entry).ToList(), 2.0, (a, b) => world.Linked(a.At, b.At)))
        {
            if (cluster.Members.Count < 2) continue;
            var centers = cluster.Members.Select(m => byEntry[m].Center).ToList();
            var middle = Middle(centers);
            var threat = world.Threat(middle);
            var target = middle + threat * 4;
            Vec2? parallel = null;
            if (LineDirection(centers) is { } line)
            {
                var side = line.Perp * (line.Perp.Dot(threat) >= 0 ? 1 : -1);
                parallel = Vec2.FromAngle(FixtureMath.Snap(side.AngleDeg, world.Axis(middle), 12));
            }
            foreach (var member in cluster.Members)
            {
                var pose = byEntry[member];
                var aim = parallel ?? (target - pose.Center).Unit;
                if (AimClear(world, pose.Center, aim)) pose.Aim = aim;
            }
        }
    }

    private static IReadOnlyList<FitPart> CrossbowParts(double scale, double w) =>
    [
        new(new Vec2(0, -0.27 * scale), CrossbowWidth * scale, 0.24 * scale, Math.Max(0, w - 0.03)),
        new(Vec2.Zero, 0.17 * scale, CrossbowLength * scale, Math.Max(0, w - 0.065)),
    ];

    private static void PlaceCrossbow(FixtureWorld world, CrossbowPose pose, DeviceBoard board)
    {
        var anchor = pose.Entry.At;
        var angle = FixtureMath.Turn360(pose.Aim.AngleDeg + 90); // a arte atira para cima
        var scale = pose.Scale;
        Vec2? center = null;
        // Sem lugar fora da faixa das portas, vale chegar mais perto delas, mas nunca passar por cima da barra.
        foreach (var depth in (ReadOnlySpan<double>)[0.55, DoorBar])
        {
            var obstacles = DeviceObstacles(world, anchor, board, TrapBehavior.Crossbow, 0.1, depth);
            foreach (var factor in (ReadOnlySpan<double>)[1, 0.9, 0.8])
            {
                scale = pose.Scale * factor;
                // Presa na parede, a coronha continua nela mesmo menor.
                var desired = pose.Mount is CrossbowMount.Wall or CrossbowMount.Corner
                    ? pose.Center - pose.Aim * (CrossbowButt * (pose.Scale - scale))
                    : pose.Center;
                center = world.Settle(
                    desired, angle, CrossbowParts(scale, world.W), CrossbowWidth * scale, CrossbowLength * scale,
                    anchor, SolidBudget, obstacles);
                if (center is not null) break;
            }
            if (center is not null) break;
        }
        var at = center ?? world.Fallback(pose.Center, anchor, SolidBudget);
        var aim = pose.Aim;
        if (!AimClear(world, at, aim))
        {
            // O encaixe tirou o caminho livre: procura outro, sem apontar para a parede.
            aim = ClearestAim(world, at, aim);
            angle = FixtureMath.Turn360(aim.AngleDeg + 90);
        }

        var name = pose.Mount is CrossbowMount.Wall or CrossbowMount.Corner
            ? $"{pose.Entry.Name} presa na parede"
            : pose.Entry.Name;
        if (world.Ahead(at, aim, 4) < CrossbowAhead) name = $"{pose.Entry.Name} (sem espaço para atirar)";
        AddDevice(
            world, board, pose.Entry, at, CrossbowWidth * scale, CrossbowLength * scale, angle, name,
            FixtureShapes.Crossbow(at, scale, angle, pose.Entry.Profile?.Name), TrapBehavior.Crossbow);
    }
}
