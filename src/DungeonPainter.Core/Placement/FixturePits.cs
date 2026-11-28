namespace DungeonPainter.Core;

// Buracos: fossos abertos vizinhos viram um buraco só, alinhado com a sala; fossos com escada viram
// um poço de escada; dois alçapões lado a lado, um alçapão duplo. Duas pegadas de buraco nunca se
// sobrepõem.

/// <summary>Como um buraco é desenhado.</summary>
internal enum PitLook
{
    /// <summary>A arte de 1x1 do tipo (ou o alçapão fechado).</summary>
    Single,

    /// <summary>Dois alçapões fechados, com as dobradiças para fora.</summary>
    DoubleTrapdoor,

    /// <summary>Um poço de escada comprido (a porta de porão aberta).</summary>
    Stairwell,

    /// <summary>A abertura dupla de 2x2.</summary>
    StairBlock,

    /// <summary>Um buraco grande, de qualquer formato, com a moldura em volta.</summary>
    Hole,
}

public sealed partial class PitPiece
{
    internal PitLook Look { get; init; }

    /// <summary>Os retângulos do buraco, no mundo; vazio = o retângulo da peça.</summary>
    internal IReadOnlyList<OrientedBox> Cells { get; init; } = [];

    /// <summary>Onde há escada: o retângulo, virado para o lado em que ela desce.</summary>
    internal IReadOnlyList<OrientedBox> Ladders { get; init; } = [];

    /// <summary>No poço de escada, a tampa fica do outro lado (a arte é espelhada).</summary>
    internal bool FlipLid { get; init; }

    /// <summary>No buraco grande, o lado das tampas abertas.</summary>
    internal double? LidDeg { get; init; }

    /// <summary>O tipo cuja moldura cerca o buraco grande (o aberto mais usado).</summary>
    internal TrapProfile? FrameProfile { get; init; }

    internal IReadOnlyList<OrientedBox> Footprint() =>
        Cells.Count > 0 ? Cells : [new OrientedBox(Center, Length, Width, AngleDeg)];
}

internal static partial class FixtureArranger
{
    private const double PitBudget = 0.6;

    /// <summary>Fossos abertos vizinhos (inclusive num arraste em diagonal) viram um buraco só.</summary>
    private const double OpenPitReach = 1.5;

    private const double PitReach = 1.25;
    private const double DoubleTrapdoorReach = 1.1;

    /// <summary>O buraco encosta na parede e entra um pouco por baixo dela (as paredes cobrem).</summary>
    private const double PitBuiltIn = 0.07;

    private sealed class PitPlan
    {
        public required PitLook Look { get; init; }

        /// <summary>O ângulo da peça; nas de um fosso só, a tampa ou a descida fica para este lado.</summary>
        public required double Angle { get; init; }

        /// <summary>Todos virados para <see cref="Angle"/>.</summary>
        public required List<OrientedBox> Boxes { get; set; }

        public List<OrientedBox> Ladders { get; set; } = [];
        public bool FlipLid { get; init; }
        public double? LidDeg { get; init; }
        public required List<TrapEntry> Sources { get; init; }
        public required TrapProfile Profile { get; init; }
        public TrapProfile? FrameProfile { get; init; }
        public required string Name { get; init; }

        public int Order => Sources.Min(s => s.Order);
        public bool IsTrapdoor => Profile.Behavior == TrapBehavior.Trapdoor;

        /// <summary>O retângulo em volta, no ângulo da peça.</summary>
        public OrientedBox Bounds()
        {
            Vec2 u = Vec2.FromAngle(Angle), v = u.Perp;
            double minU = double.MaxValue, maxU = double.MinValue, minV = double.MaxValue, maxV = double.MinValue;
            foreach (var corner in Boxes.SelectMany(b => b.Corners()))
            {
                minU = Math.Min(minU, corner.Dot(u));
                maxU = Math.Max(maxU, corner.Dot(u));
                minV = Math.Min(minV, corner.Dot(v));
                maxV = Math.Max(maxV, corner.Dot(v));
            }
            return new OrientedBox(u * ((minU + maxU) / 2) + v * ((minV + maxV) / 2), maxU - minU, maxV - minV, Angle);
        }

        public void Move(Vec2 by)
        {
            Boxes = Boxes.Select(b => b with { Center = b.Center + by }).ToList();
            Ladders = Ladders.Select(b => b with { Center = b.Center + by }).ToList();
        }

        public void Shrink(double factor)
        {
            var middle = Bounds().Center;
            OrientedBox Smaller(OrientedBox b) => new(
                middle + (b.Center - middle) * factor, b.Width * factor, b.Height * factor, b.AngleDeg);
            Boxes = Boxes.Select(Smaller).ToList();
            Ladders = Ladders.Select(Smaller).ToList();
        }
    }

    /// <summary>Um quadrado do buraco no referencial do grupo, com os objetos que caem nele.</summary>
    private sealed record PitCell(double U, double V, List<TrapEntry> Sources)
    {
        public bool Ladder => Sources.Any(s => s.Behavior == TrapBehavior.LadderPit);
    }

    public static void ArrangePits(PlacementContext context)
    {
        var entries = context.UnclaimedTraps(TrapBehavior.OpenPit, TrapBehavior.LadderPit, TrapBehavior.Trapdoor)
            .Where(t => OnMap(context, t.At))
            .ToList();
        if (entries.Count == 0) return;
        var world = FixtureWorld.AfterDoors(context);

        var plans = new List<PitPlan>();
        var holes = entries.Where(e => e.Behavior != TrapBehavior.Trapdoor).ToList();
        foreach (var cluster in FixtureCluster.Find(holes, OpenPitReach, (a, b) => PitsTouch(world, a, b)))
            PlanHoles(world, cluster, plans);
        var hatches = entries.Where(e => e.Behavior == TrapBehavior.Trapdoor).ToList();
        foreach (var cluster in FixtureCluster.Find(hatches, PitReach, (a, b) => world.Linked(a.At, b.At)))
            PlanTrapdoors(world, cluster, plans);

        var placed = new FixtureGrid<(PitPlan Plan, OrientedBox Box)>();
        var kept = new List<PitPlan>();
        foreach (var plan in plans.OrderBy(p => p.Order))
        {
            // Quem não tem como se separar de um buraco mais antigo (no mesmo ponto) entra nele.
            if (SettlePit(world, plan, placed) is { } host)
            {
                host.Sources.AddRange(plan.Sources);
                continue;
            }
            kept.Add(plan);
            foreach (var box in plan.Boxes) placed.Add((plan, box), box.Center, box.Center, FixtureMath.Radius(box));
        }
        foreach (var plan in kept) AddPit(world, plan);
    }

    private static bool PitsTouch(FixtureWorld world, TrapEntry a, TrapEntry b)
    {
        var bothOpen = a.Behavior == TrapBehavior.OpenPit && b.Behavior == TrapBehavior.OpenPit;
        return Vec2.Distance(a.At, b.At) <= (bothOpen ? OpenPitReach : PitReach) + 1e-9 && world.Linked(a.At, b.At);
    }

    // ---------- Planos ----------

    private static void PlanHoles(FixtureWorld world, FixtureCluster cluster, List<PitPlan> plans)
    {
        var members = cluster.Members;
        if (members.Count == 1)
        {
            plans.Add(PlanSinglePit(world, [members[0]], null, null));
            return;
        }

        var frame = cluster.Frame(world.Axis(Middle(members.Select(m => m.At))));
        var (cells, origin) = Cells(world, members, frame);
        if (cells.Count == 1)
            plans.Add(PlanSinglePit(world, cells[0].Sources, frame, null));
        else if (members.All(m => m.Behavior == TrapBehavior.LadderPit))
            PlanStairwells(world, cells, origin, frame, plans);
        else
            plans.Add(PlanBigHole(world, cluster, cells, origin, frame));
    }

    private static Vec2 Middle(IEnumerable<Vec2> points)
    {
        var list = points.ToList();
        return list.Aggregate(Vec2.Zero, (sum, p) => sum + p) / list.Count;
    }

    /// <summary>
    /// Os quadrados do grupo no referencial: fileiras e colunas quase alinhadas ficam alinhadas, e os
    /// que caem no mesmo lugar viram um só.
    /// </summary>
    private static (List<PitCell> Cells, Vec2 Origin) Cells(
        FixtureWorld world, IReadOnlyList<TrapEntry> members, double frame)
    {
        var points = members.Select(m => world.OnFloor(m.At)).ToList();
        var origin = Middle(points);
        Vec2 u = Vec2.FromAngle(frame), v = u.Perp;
        var us = FixtureCluster.Align(points.Select(p => (p - origin).Dot(u)).ToList(), 0.3);
        var vs = FixtureCluster.Align(points.Select(p => (p - origin).Dot(v)).ToList(), 0.3);
        var cells = new List<PitCell>();
        for (var i = 0; i < members.Count; i++)
        {
            var same = cells.FindIndex(c => Math.Abs(c.U - us[i]) < 0.45 && Math.Abs(c.V - vs[i]) < 0.45);
            if (same >= 0) cells[same].Sources.Add(members[i]);
            else cells.Add(new PitCell(us[i], vs[i], [members[i]]));
        }
        return (cells, origin);
    }

    private static string PitName(IReadOnlyList<TrapEntry> sources, string text) =>
        sources.All(s => s.IsRandom) ? $"Sorteada: {text}" : text;

    /// <summary>Um fosso sozinho: alinhado com o corredor ou a parede, com a tampa do lado certo.</summary>
    private static PitPlan PlanSinglePit(
        FixtureWorld world, IReadOnlyList<TrapEntry> sources, double? frame, Vec2? position)
    {
        var entry = sources.FirstOrDefault(s => s.Behavior == TrapBehavior.LadderPit) ?? sources[0];
        var at = position ?? world.OnFloor(entry.At);
        var w = world.W;
        var flush = Math.Max(0, w - PitBuiltIn) + 0.5;
        double along = 1, across = 1, angle;
        var center = at;

        if (world.Corridor(at, 2.6) is { } corridor)
        {
            along = across = Math.Clamp(corridor.Width, 0.6, 1.0);
            if (Math.Abs(corridor.Offset(at)) <= 0.3 || corridor.Width <= 1.35) center = corridor.Centred(at);
            angle = FixtureMath.Closest(corridor.Axis.AngleDeg, LidEnd(world, center, corridor.Axis), 180);
            // Fosso aberto que quase encosta nas duas paredes vai de uma à outra.
            if (entry.Behavior == TrapBehavior.OpenPit && corridor.Width is > 1.0 and <= 1.7)
            {
                across = corridor.Width;
                center = corridor.Centred(at);
            }
        }
        else if (world.Wall(at, w + 0.5 + 0.35) is { } wall)
        {
            angle = (-wall.Normal).AngleDeg; // a tampa (a dobradiça) na parede
            center = wall.At(at, flush);
            if (world.Corner(at, w + 1.0 + 0.35) is { } corner &&
                corner.Second.Depth(center) - flush is > 0 and <= 0.35)
                center = corner.Second.At(center, flush);
        }
        else
        {
            var axis = frame ?? world.Axis(at);
            angle = FixtureMath.Closest(axis, -world.Threat(at)); // quem chega vem pelo lado sem tampa
        }

        var box = new OrientedBox(center, along, across, angle);
        return new PitPlan
        {
            Look = PitLook.Single,
            Angle = FixtureMath.Turn360(angle),
            Boxes = [box],
            Ladders = entry.Behavior == TrapBehavior.LadderPit ? [box] : [],
            Sources = sources.ToList(),
            Profile = entry.Profile!,
            Name = entry.Name,
        };
    }

    /// <summary>Num corredor, a tampa vai para a ponta próxima; sem ponta, para longe de quem chega.</summary>
    private static Vec2 LidEnd(FixtureWorld world, Vec2 at, Vec2 axis)
    {
        double ahead = world.Ahead(at, axis, 3), behind = world.Ahead(at, -axis, 3);
        if (Math.Min(ahead, behind) < 2.5 && Math.Abs(ahead - behind) > 0.3) return ahead < behind ? axis : -axis;
        return axis.Dot(world.Threat(at)) > 0 ? -axis : axis;
    }

    /// <summary>Tamanhos dos poços em que uma fileira comprida de escadas se divide.</summary>
    internal static IEnumerable<int> StairChunks(int count)
    {
        while (count > 4)
        {
            yield return 2;
            count -= 2;
        }
        if (count == 4)
        {
            yield return 2;
            yield return 2;
        }
        else if (count > 0) yield return count;
    }

    private static void PlanStairwells(
        FixtureWorld world, List<PitCell> cells, Vec2 origin, double frame, List<PitPlan> plans)
    {
        double SpanU() => cells.Max(c => c.U) - cells.Min(c => c.U);
        double SpanV() => cells.Max(c => c.V) - cells.Min(c => c.V);

        if (cells.Count == 4 && cells.Select(c => c.U).Distinct().Count() == 2 &&
            cells.Select(c => c.V).Distinct().Count() == 2 && SpanU() <= PitReach && SpanV() <= PitReach)
        {
            plans.Add(PlanStairBlock(world, cells, origin, frame, SpanU(), SpanV()));
            return;
        }

        // As fileiras correm pelo lado mais comprido.
        if (SpanV() > SpanU() + 0.01)
        {
            frame += 90;
            cells = cells.Select(c => new PitCell(c.V, -c.U, c.Sources)).ToList();
        }
        Vec2 u = Vec2.FromAngle(frame), v = u.Perp;
        var rows = cells.GroupBy(c => c.V).OrderBy(g => g.Key).Select(g => g.OrderBy(c => c.U).ToList()).ToList();
        foreach (var row in rows)
        {
            var crowded = rows.Any(other => other != row && Math.Abs(other[0].V - row[0].V) < 1.4);
            var width = crowded ? 1.0 : 1.12;
            for (var start = 0; start < row.Count;)
            {
                var end = start + 1;
                while (end < row.Count && row[end].U - row[end - 1].U <= PitReach + 0.01) end++;
                var index = start;
                foreach (var size in StairChunks(end - start))
                {
                    var chunk = row.GetRange(index, size);
                    var sources = chunk.SelectMany(c => c.Sources).OrderBy(s => s.Order).ToList();
                    if (size == 1)
                        plans.Add(PlanSinglePit(
                            world, sources, frame, origin + u * chunk[0].U + v * chunk[0].V));
                    else
                    {
                        // As pontas não invadem o quadrado do vizinho da fileira.
                        var left = chunk[0].U - 0.5;
                        var right = chunk[^1].U + 0.5;
                        if (index > start) left = Math.Max(left, (row[index - 1].U + chunk[0].U) / 2);
                        if (index + size < end) right = Math.Min(right, (chunk[^1].U + row[index + size].U) / 2);
                        var center = origin + u * ((left + right) / 2) + v * chunk[0].V;
                        var (angle, flip) = StairDirection(world, center, frame, right - left, width);
                        var box = new OrientedBox(center, right - left, width, angle);
                        plans.Add(new PitPlan
                        {
                            Look = PitLook.Stairwell,
                            Angle = angle,
                            Boxes = [box],
                            Ladders = [box],
                            FlipLid = flip,
                            Sources = sources,
                            Profile = sources[0].Profile!,
                            Name = PitName(sources, $"Poço de escada ({sources.Count} fossos juntos)"),
                        });
                    }
                    index += size;
                }
                start = end;
            }
        }
    }

    /// <summary>
    /// Para onde um poço de escada desce (a parede da ponta, senão para longe de quem chega) e se a
    /// tampa, que na arte fica à esquerda de quem desce, precisa ir para o outro lado.
    /// </summary>
    private static (double Angle, bool FlipLid) StairDirection(
        FixtureWorld world, Vec2 center, double axis, double length, double width)
    {
        var u = Vec2.FromAngle(axis);
        var threat = world.Threat(center);
        double ahead = world.Ahead(center, u, 4) - length / 2, behind = world.Ahead(center, -u, 4) - length / 2;
        var angle = Math.Min(ahead, behind) <= 1.0 && Math.Abs(ahead - behind) > 0.2
            ? ahead <= behind ? axis : axis + 180
            : u.Dot(threat) > 0 ? axis + 180 : axis;

        var lid = Vec2.FromAngle(angle - 90);
        double lidGap = world.Ahead(center, lid, 4) - width / 2, otherGap = world.Ahead(center, -lid, 4) - width / 2;
        var flip = Math.Min(lidGap, otherGap) <= 1.2 && Math.Abs(lidGap - otherGap) > 0.2
            ? otherGap < lidGap
            : lid.Dot(threat) > 0.3;
        return (FixtureMath.Turn360(angle), flip);
    }

    private static PitPlan PlanStairBlock(
        FixtureWorld world, List<PitCell> cells, Vec2 origin, double frame, double spanU, double spanV)
    {
        Vec2 u = Vec2.FromAngle(frame), v = u.Perp;
        var center = origin + u * ((cells.Max(c => c.U) + cells.Min(c => c.U)) / 2) +
                     v * ((cells.Max(c => c.V) + cells.Min(c => c.V)) / 2);
        var threat = world.Threat(center);
        var angle = FixtureMath.Closest(frame, -threat);
        var best = 1.0;
        for (var k = 0; k < 4; k++)
        {
            var gap = world.Ahead(center, Vec2.FromAngle(frame + 90 * k), 4) - 1.0;
            if (gap >= best) continue;
            best = gap;
            angle = frame + 90 * k;
        }
        var odd = Math.Abs(FixtureMath.Diff(angle, frame, 180)) > 45;
        var box = new OrientedBox(center, (odd ? spanV : spanU) + 1.0, (odd ? spanU : spanV) + 1.0,
            FixtureMath.Turn360(angle));
        var sources = cells.SelectMany(c => c.Sources).OrderBy(s => s.Order).ToList();
        return new PitPlan
        {
            Look = PitLook.StairBlock,
            Angle = box.AngleDeg,
            Boxes = [box],
            Ladders = [box],
            Sources = sources,
            Profile = sources[0].Profile!,
            Name = PitName(sources, $"Poço de escada duplo ({sources.Count} fossos juntos)"),
        };
    }

    /// <summary>
    /// O buraco grande: um quadrado por célula (de parede a parede num corredor), com os vãos entre
    /// vizinhos preenchidos; um canto em diagonal só quando não há caminho reto.
    /// </summary>
    private static PitPlan PlanBigHole(
        FixtureWorld world, FixtureCluster cluster, List<PitCell> cells, Vec2 origin, double frame)
    {
        Vec2 u = Vec2.FromAngle(frame), v = u.Perp;
        Vec2 At(double cu, double cv) => origin + u * cu + v * cv;
        var boxes = cells.Select(c => HoleSquare(world, At(c.U, c.V), frame)).ToList();

        var parent = Enumerable.Range(0, cells.Count).ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        void Join(int a, int b) => parent[Root(a)] = Root(b);

        // Uma ponte reta entre dois centros alinhados, se houver vão entre os quadrados.
        void Bridge(double au, double av, double bu, double bv)
        {
            var length = Math.Abs(bu - au) + Math.Abs(bv - av);
            if (length <= 1.001) return;
            var middle = At((au + bu) / 2, (av + bv) / 2);
            boxes.Add(Math.Abs(bv - av) < 0.01
                ? new OrientedBox(middle, length - 0.9, 1.0, frame)
                : new OrientedBox(middle, 1.0, length - 0.9, frame));
        }

        var cellOf = new Dictionary<TrapEntry, int>();
        for (var i = 0; i < cells.Count; i++)
            foreach (var source in cells[i].Sources) cellOf[source] = i;
        var pairs = cluster.Links
            .Select(l => (A: cellOf[cluster.Members[l.A]], B: cellOf[cluster.Members[l.B]]))
            .Where(p => p.A != p.B)
            .Select(p => p.A < p.B ? p : (A: p.B, B: p.A))
            .Distinct()
            .OrderBy(p => Math.Abs(cells[p.A].U - cells[p.B].U) + Math.Abs(cells[p.A].V - cells[p.B].V))
            .ThenBy(p => p.A)
            .ThenBy(p => p.B)
            .ToList();

        foreach (var (a, b) in pairs)
        {
            double du = Math.Abs(cells[a].U - cells[b].U), dv = Math.Abs(cells[a].V - cells[b].V);
            if (du < 0.01 || dv < 0.01)
            {
                Bridge(cells[a].U, cells[a].V, cells[b].U, cells[b].V);
                Join(a, b);
            }
            else if (du <= 0.7 && dv <= 0.7) Join(a, b); // os quadrados já se cruzam
        }
        foreach (var (a, b) in pairs)
        {
            if (Root(a) == Root(b)) continue;
            // O canto do lado do chão: o buraco dobra sem passar pela rocha.
            // De preferência o canto em que o quadrado inteiro cabe (um centro rente à rocha não basta).
            bool Whole(double u0, double v0)
            {
                var square = HoleSquare(world, At(u0, v0), frame);
                return world.Map.RectOnFloor(square.Center, square.Width, square.Height, frame, -0.08);
            }
            var first = Whole(cells[a].U, cells[b].V) ||
                        (!Whole(cells[b].U, cells[a].V) && world.Map.IsFloor(At(cells[a].U, cells[b].V)));
            var (cu, cv) = first ? (cells[a].U, cells[b].V) : (cells[b].U, cells[a].V);
            boxes.Add(HoleSquare(world, At(cu, cv), frame));
            Bridge(cells[a].U, cells[a].V, cu, cv);
            Bridge(cu, cv, cells[b].U, cells[b].V);
            Join(a, b);
        }

        var lid = LidSide(world, boxes, frame);
        var sources = cells.SelectMany(c => c.Sources).OrderBy(s => s.Order).ToList();
        var ladders = cells.Where(c => c.Ladder)
            .Select(c => new OrientedBox(At(c.U, c.V), 1.0, 1.0, lid))
            .ToList();
        var open = sources.Where(s => s.Behavior == TrapBehavior.OpenPit)
            .GroupBy(s => s.Profile!.Name)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Min(s => s.Order))
            .Select(g => g.First().Profile!)
            .FirstOrDefault();
        var ladder = sources.FirstOrDefault(s => s.Behavior == TrapBehavior.LadderPit)?.Profile;
        var kinds = sources.Select(s => s.Profile!.Name).Distinct().Count();
        var name = ladder is not null ? $"Buraco com escada ({sources.Count} fossos juntos)"
            : kinds == 1 ? $"{sources[0].Profile!.Name}, {sources.Count} juntos"
            : $"Buraco aberto ({sources.Count} fossos juntos)";
        return new PitPlan
        {
            Look = PitLook.Hole,
            Angle = FixtureMath.Turn360(frame),
            Boxes = boxes,
            Ladders = ladders,
            LidDeg = lid,
            Sources = sources,
            Profile = ladder ?? open!,
            FrameProfile = open,
            Name = PitName(sources, name),
        };
    }

    /// <summary>
    /// Um quadrado do buraco. Num corredor em que as duas folgas até as paredes são pequenas, ele vai
    /// de parede a parede.
    /// </summary>
    private static OrientedBox HoleSquare(FixtureWorld world, Vec2 center, double frame)
    {
        if (world.Corridor(center, 2.6) is not { } corridor) return new OrientedBox(center, 1, 1, frame);
        Vec2 u = Vec2.FromAngle(frame), across = corridor.Chord.Direction;
        var alongU = Math.Abs(across.Dot(u)) > 0.9;
        if (!alongU && Math.Abs(across.Dot(u.Perp)) <= 0.9) return new OrientedBox(center, 1, 1, frame);
        var position = (center - corridor.Chord.A).Dot(across);
        if (position - 0.5 > 0.35 || corridor.Width - position - 0.5 > 0.35)
            return new OrientedBox(center, 1, 1, frame);
        var middle = corridor.Centred(center);
        return alongU
            ? new OrientedBox(middle, corridor.Width, 1, frame)
            : new OrientedBox(middle, 1, corridor.Width, frame);
    }

    /// <summary>O lado das tampas: o mais perto de uma parede; no meio da sala, longe de quem chega.</summary>
    private static double LidSide(FixtureWorld world, IReadOnlyList<OrientedBox> boxes, double frame)
    {
        var best = 1.2;
        double? side = null;
        for (var k = 0; k < 4; k++)
        {
            var direction = Vec2.FromAngle(frame + 90 * k);
            var edge = boxes.Max(b => b.Center.Dot(direction) + Half(b, direction));
            foreach (var box in boxes.Where(b => b.Center.Dot(direction) + Half(b, direction) > edge - 0.1))
            {
                var gap = world.Ahead(box.Center, direction, 4) - Half(box, direction);
                if (gap >= best - 0.05) continue;
                best = gap;
                side = frame + 90 * k;
            }
        }
        return FixtureMath.Turn360(side ?? FixtureMath.Closest(
            frame, -world.Threat(Middle(boxes.Select(b => b.Center)))));

        static double Half(OrientedBox box, Vec2 direction) =>
            Math.Abs(box.Along.Dot(direction)) * box.Width / 2 + Math.Abs(box.Across.Dot(direction)) * box.Height / 2;
    }

    private static void PlanTrapdoors(FixtureWorld world, FixtureCluster cluster, List<PitPlan> plans)
    {
        var members = cluster.Members;
        if (members.Count == 1)
        {
            plans.Add(PlanSinglePit(world, [members[0]], null, null));
            return;
        }

        var middle = Middle(members.Select(m => world.OnFloor(m.At)));
        var roomAxis = world.Corridor(middle, 2.6) is { } corridor
            ? corridor.Axis.AngleDeg
            : world.Axis(middle);

        if (members.Count == 2 && Vec2.Distance(members[0].At, members[1].At) <= DoubleTrapdoorReach)
        {
            if (Vec2.Distance(members[0].At, members[1].At) < 0.45)
            {
                plans.Add(PlanSinglePit(world, members, null, null));
                return;
            }
            var pair = world.OnFloor(members[1].At) - world.OnFloor(members[0].At);
            var axis = FixtureMath.Turn360(FixtureMath.Snap(pair.AngleDeg, roomAxis, 15));
            var sources = members.ToList();
            plans.Add(new PitPlan
            {
                Look = PitLook.DoubleTrapdoor,
                Angle = axis,
                Boxes = [new OrientedBox(middle, 2.0, 1.0, axis)],
                Sources = sources,
                Profile = sources[0].Profile!,
                Name = PitName(sources, "Alçapão duplo"),
            });
            return;
        }

        // Três ou mais: uma fileira (ou um quadriculado) certinha, cada alçapão na sua peça.
        var frame = cluster.Frame(roomAxis);
        var (cells, origin) = Cells(world, members, frame);
        var us = Respace(cells, c => c.U, c => c.V);
        var vs = Respace(cells, c => c.V, c => c.U);
        Vec2 u = Vec2.FromAngle(frame), v = u.Perp;
        var rowAlongU = cells.Max(c => c.U) - cells.Min(c => c.U) >= cells.Max(c => c.V) - cells.Min(c => c.V);
        var across = rowAlongU ? v : u;
        var hinge = across * (HingeSide(world, origin, across) ? 1 : -1);
        for (var i = 0; i < cells.Count; i++)
        {
            var at = origin + u * us[i] + v * vs[i];
            var box = new OrientedBox(at, 1, 1, FixtureMath.Turn360(hinge.AngleDeg));
            var sources = cells[i].Sources.ToList();
            plans.Add(new PitPlan
            {
                Look = PitLook.Single,
                Angle = box.AngleDeg,
                Boxes = [box],
                Sources = sources,
                Profile = sources[0].Profile!,
                Name = sources[0].Name,
            });
        }
    }

    /// <summary>As posições numa direção, com pelo menos 1 quadrado entre vizinhos da mesma fileira.</summary>
    private static double[] Respace(
        List<PitCell> cells, Func<PitCell, double> along, Func<PitCell, double> across)
    {
        var result = cells.Select(along).ToArray();
        foreach (var row in Enumerable.Range(0, cells.Count).GroupBy(i => across(cells[i])))
        {
            var sorted = row.OrderBy(i => result[i]).ToList();
            if (sorted.Zip(sorted.Skip(1)).All(p => result[p.Second] - result[p.First] >= 0.999)) continue;
            var middle = sorted.Average(i => result[i]);
            var spaced = sorted.Select((_, k) => middle + (k - (sorted.Count - 1) / 2.0)).ToList();
            if (sorted.Zip(spaced).Any(p => Math.Abs(result[p.First] - p.Second) > PitBudget)) continue;
            for (var k = 0; k < sorted.Count; k++) result[sorted[k]] = spaced[k];
        }
        return result;
    }

    /// <summary>As dobradiças viradas para a parede mais perto; no meio da sala, longe de quem chega.</summary>
    private static bool HingeSide(FixtureWorld world, Vec2 at, Vec2 across)
    {
        double ahead = world.Ahead(at, across, 3), behind = world.Ahead(at, -across, 3);
        return Math.Abs(ahead - behind) > 0.4 && Math.Min(ahead, behind) < 2
            ? ahead < behind
            : across.Dot(world.Threat(at)) <= 0;
    }

    // ---------- Encaixe ----------

    /// <summary>
    /// Encaixa no chão (por baixo da parede), longe de escadas e portas, e sem cobrir outro buraco.
    /// Devolve o buraco mais antigo que precisa receber este, quando não há como separar os dois.
    /// </summary>
    private static PitPlan? SettlePit(
        FixtureWorld world, PitPlan plan, FixtureGrid<(PitPlan Plan, OrientedBox Box)> placed)
    {
        var bounds = plan.Bounds();
        var anchor = plan.Sources.Count == 1 ? plan.Sources[0].At : bounds.Center;
        var obstacles = world.StairsNear(bounds.Center, 4).Select(b => new Obstacle(b, 0))
            .Concat(world.DoorZones(bounds.Center, 4, 0.5).Select(b => new Obstacle(b, 0.01)))
            .ToList();
        if (plan.Look == PitLook.Hole) return SettleHole(world, plan, placed, anchor, obstacles);

        // Primeiro no tamanho inteiro e sem ficar debaixo de uma cerca pintada ao lado; se não der,
        // vale o encaixe de sempre (a cerca então passa por cima).
        var fenced = FenceBands(world, anchor);
        var settled = fenced.Count == 0
            ? null
            : world.Settle(
                bounds.Center, plan.Angle, Parts(plan, bounds), bounds.Width, bounds.Height, anchor, PitBudget,
                [.. obstacles, .. fenced]);
        foreach (var factor in (ReadOnlySpan<double>)[1, 0.9, 0.8, 0.7])
        {
            if (settled is not null) break;
            if (factor < 1) plan.Shrink(factor / (factor + 0.1));
            bounds = plan.Bounds();
            settled = world.Settle(
                bounds.Center, plan.Angle, Parts(plan, bounds), bounds.Width, bounds.Height, anchor, PitBudget,
                obstacles);
            if (settled is not null) break;
        }
        // Sem encaixe: volta para perto do ponto pintado (o que sobrar para fora é recortado no chão).
        plan.Move((settled ?? world.Fallback(bounds.Center, anchor, PitBudget)) - bounds.Center);

        if (OverlappedBy(plan, placed) is null) return null;
        foreach (var factor in (ReadOnlySpan<double>)[1, 0.85, 0.72, 0.6, 0.5])
        {
            var boxes = plan.Boxes.ToList();
            var ladders = plan.Ladders.ToList();
            if (factor < 1) plan.Shrink(factor);
            var before = (plan.Boxes, plan.Ladders);
            if (PushOffPits(world, plan, placed, anchor)) return null;
            (plan.Boxes, plan.Ladders) = before;
            if (FindFreeSpot(world, plan, placed, anchor)) return null;
            (plan.Boxes, plan.Ladders) = (boxes, ladders);
        }
        return OverlappedBy(plan, placed);
    }

    /// <summary>
    /// As faixas das cercas perto de um buraco, para ele sair de baixo delas. Pintado bem em cima de uma
    /// (a até 0,3), foi de propósito: essa não conta.
    /// </summary>
    private static List<Obstacle> FenceBands(FixtureWorld world, Vec2 anchor)
    {
        var bands = new List<Obstacle>();
        foreach (var fence in world.Context.Pieces.OfType<FencePiece>())
            foreach (var (a, b) in fence.Segments)
            {
                if (Geo.DistanceToSegment(anchor, a, b) is <= 0.3 or > 2.5) continue;
                // As estacas passam bem para a frente do tronco (como na pegada da barricada).
                var stakes = fence.Style == FenceStyle.Stakes;
                var middle = Vec2.Lerp(a, b, 0.5) + (stakes ? BarrierFacing.Left(a, b) * 0.15 : Vec2.Zero);
                bands.Add(new Obstacle(
                    new OrientedBox(middle, Vec2.Distance(a, b), stakes ? 0.6 : 0.24, (b - a).AngleDeg), 0.03));
            }
        return bands;
    }

    /// <summary>
    /// Um buraco grande tem o formato que foi pintado (em L, em U, em anel): nunca encolhe nem muda de
    /// lugar por inteiro quando o retângulo em volta dele não cabe. Se um empurrãozinho acomoda tudo,
    /// vai inteiro; senão fica onde foi pintado (o que sobrar na rocha é recortado no chão) e só o
    /// quadrado que atrapalha uma porta, uma escada ou um buraco mais antigo é aparado.
    /// </summary>
    private static PitPlan? SettleHole(
        FixtureWorld world, PitPlan plan, FixtureGrid<(PitPlan Plan, OrientedBox Box)> placed, Vec2 anchor,
        List<Obstacle> obstacles)
    {
        var bounds = plan.Bounds();
        if (world.Settle(
                bounds.Center, plan.Angle, Parts(plan, bounds), bounds.Width, bounds.Height, anchor, PitBudget,
                obstacles) is { } settled)
        {
            plan.Move(settled - bounds.Center);
            if (OverlappedBy(plan, placed) is null) return null;
            var before = (plan.Boxes, plan.Ladders);
            if (PushOffPits(world, plan, placed, anchor)) return null;
            (plan.Boxes, plan.Ladders) = before;
        }

        // Portas e escadas são pintadas por cima: se nem aparado o quadrado sai delas, ele fica.
        List<OrientedBox> Clear(IEnumerable<OrientedBox> boxes) =>
            boxes.Select(b => Trim(b, obstacles) ?? b).ToList();
        plan.Boxes = Clear(plan.Boxes);
        plan.Ladders = Clear(plan.Ladders);

        // Entre dois buracos não pode sobrar sobreposição: o pedaço que não dá para aparar sai.
        var host = OverlappedBy(plan, placed);
        if (host is null) return null;
        List<OrientedBox> OffPits(IEnumerable<OrientedBox> boxes) => boxes
            .Select(b => Trim(b, placed.Near(b.Center, FixtureMath.Radius(b) + 0.1)
                .Select(o => new Obstacle(o.Box, 0))
                .ToList(), 0.0005))
            .OfType<OrientedBox>()
            .ToList();
        var left = OffPits(plan.Boxes);
        if (left.Count == 0) return host;
        plan.Boxes = left;
        plan.Ladders = OffPits(plan.Ladders);
        return null;
    }

    /// <summary>Até quanto um quadrado aparado ainda vale como pedaço de buraco.</summary>
    private const double PitSliver = 0.35;

    /// <summary>
    /// O quadrado sem o que ele cobre demais, cortando sempre do lado que sobra mais; null se só
    /// restaria uma fresta.
    /// </summary>
    private static OrientedBox? Trim(OrientedBox box, IReadOnlyList<Obstacle> obstacles, double touch = FixtureMath.Touch)
    {
        foreach (var obstacle in obstacles)
        {
            bool Fits(OrientedBox b)
            {
                var area = FixtureMath.OverlapArea(b, obstacle.Box);
                return area <= touch || area <= obstacle.Allowed *
                    Math.Min(FixtureMath.Area(b), FixtureMath.Area(obstacle.Box)) + 1e-9;
            }
            if (Fits(box)) continue;

            OrientedBox? best = null;
            for (var side = 0; side < 4; side++)
            {
                var alongWidth = side < 2;
                var outward = (alongWidth ? box.Along : box.Across) * (side % 2 == 0 ? 1 : -1);
                var length = alongWidth ? box.Width : box.Height;
                var whole = box;
                OrientedBox Cut(double by) => whole with
                {
                    Center = whole.Center - outward * (by / 2),
                    Width = alongWidth ? whole.Width - by : whole.Width,
                    Height = alongWidth ? whole.Height : whole.Height - by,
                };
                double low = 0, high = length - PitSliver;
                if (high <= 0 || !Fits(Cut(high))) continue;
                for (var step = 0; step < 12; step++)
                {
                    var middle = (low + high) / 2;
                    if (Fits(Cut(middle))) high = middle;
                    else low = middle;
                }
                var cut = Cut(high);
                if (best is not { } known || FixtureMath.Area(cut) > FixtureMath.Area(known) + 1e-6) best = cut;
            }
            if (best is not { } trimmed) return null;
            box = trimmed;
        }
        return box;
    }

    private static IReadOnlyList<FitPart> Parts(PitPlan plan, OrientedBox bounds) => plan.Boxes
        .Select(b => new FitPart((b.Center - bounds.Center).Rotate(-plan.Angle), b.Width, b.Height, -0.02))
        .ToList();

    /// <summary>O buraco já posto mais coberto por este; null se não cobrir nenhum.</summary>
    private static PitPlan? OverlappedBy(PitPlan plan, FixtureGrid<(PitPlan Plan, OrientedBox Box)> placed)
    {
        PitPlan? worst = null;
        var most = FixtureMath.Touch;
        foreach (var box in plan.Boxes)
            foreach (var (other, taken) in placed.Near(box.Center, FixtureMath.Radius(box) + 0.1))
            {
                var area = FixtureMath.OverlapArea(box, taken);
                if (area <= most) continue;
                most = area;
                worst = other;
            }
        return worst;
    }

    /// <summary>
    /// Empurra a peça para fora dos buracos já postos, sem passar do limite do ponto pintado, sem
    /// escondê-la dentro da parede e sem atravessar porta ou cerca.
    /// </summary>
    private static bool PushOffPits(
        FixtureWorld world, PitPlan plan, FixtureGrid<(PitPlan Plan, OrientedBox Box)> placed, Vec2 anchor)
    {
        for (var step = 0; step < 8; step++)
        {
            if (OverlappedBy(plan, placed) is null) return StillGood(world, plan, anchor);
            var push = Vec2.Zero;
            foreach (var box in plan.Boxes)
                foreach (var (_, other) in placed.Near(box.Center, FixtureMath.Radius(box) + 0.1))
                {
                    var moved = box with { Center = box.Center + push };
                    if (FixtureMath.OverlapArea(moved, other) <= FixtureMath.Touch) continue;
                    var away = FixtureMath.Separation(moved, other);
                    push += away + away.Unit * 0.005;
                }
            // Espremido entre dois, os empurrões se anulam: aí só procurando em volta.
            if (push.Length < 0.002 || Vec2.Distance(plan.Bounds().Center + push, anchor) > PitBudget + 1e-6)
                return false;
            plan.Move(push);
        }
        return OverlappedBy(plan, placed) is null && StillGood(world, plan, anchor);
    }

    /// <summary>Se o miolo de cada quadrado continua no chão, do mesmo lado das portas e cercas.</summary>
    private static bool StillGood(FixtureWorld world, PitPlan plan, Vec2 anchor) =>
        !world.CrossesBarrier(anchor, plan.Bounds().Center) && plan.Boxes.All(b =>
            world.Map.RectOnFloor(b.Center, b.Width * 0.5, b.Height * 0.5, b.AngleDeg, 0));

    /// <summary>Procura em anéis um lugar no chão, perto do ponto pintado, onde nada se sobrepõe.</summary>
    private static bool FindFreeSpot(
        FixtureWorld world, PitPlan plan, FixtureGrid<(PitPlan Plan, OrientedBox Box)> placed, Vec2 anchor)
    {
        var start = plan.Bounds().Center;
        for (var radius = 0.1; radius <= PitBudget + 1e-9; radius += 0.1)
            for (var i = 0; i < 16; i++)
            {
                var center = start + Vec2.FromAngle(plan.Angle + 22.5 * i) * radius;
                if (Vec2.Distance(center, anchor) > PitBudget + 1e-6 || world.CrossesBarrier(anchor, center))
                    continue;
                var move = center - plan.Bounds().Center;
                plan.Move(move);
                if (OverlappedBy(plan, placed) is null && plan.Boxes.All(b =>
                        world.Map.RectOnFloor(b.Center, b.Width, b.Height, b.AngleDeg, -0.03)))
                    return true;
                plan.Move(-move);
            }
        return false;
    }

    private static void AddPit(FixtureWorld world, PitPlan plan)
    {
        var bounds = plan.Bounds();
        var kind = plan.Profile.Name;
        List<FlatPart> flat;
        if (plan.IsTrapdoor && plan.Look == PitLook.DoubleTrapdoor)
        {
            var box = plan.Boxes[0];
            var half = box with { Width = box.Width / 2 };
            flat =
            [
                .. FixtureShapes.Trapdoor(half with { Center = box.Center - box.Along * (box.Width / 4) }, false, kind),
                .. FixtureShapes.Trapdoor(half with { Center = box.Center + box.Along * (box.Width / 4) }, true, kind),
            ];
        }
        else if (plan.IsTrapdoor)
            flat = plan.Boxes.SelectMany(b => FixtureShapes.Trapdoor(b, true, kind)).ToList();
        else
            flat = FixtureShapes.Hole(plan.Boxes, plan.Ladders, kind);

        world.Context.Add(new PitPiece(
            plan.Profile, bounds.Center, bounds.Width, bounds.Height, plan.Angle, plan.Name,
            plan.Sources.Select(s => s.Item).ToList())
        {
            Flat = flat,
            Look = plan.Look,
            Cells = plan.Boxes.ToList(),
            Ladders = plan.Ladders.ToList(),
            FlipLid = plan.FlipLid,
            LidDeg = plan.LidDeg,
            FrameProfile = plan.FrameProfile,
        });

        // Um alçapão fechado não é um buraco: um baú pintado em cima fica (é um baú com armadilha).
        if (plan.IsTrapdoor) return;
        foreach (var box in plan.Boxes) BlockHole(world.Context, box);
    }

    /// <summary>Registra o buraco como uma fileira de círculos ao longo do retângulo.</summary>
    private static void BlockHole(PlacementContext context, OrientedBox box)
    {
        double longest = Math.Max(box.Width, box.Height), shortest = Math.Max(0.4, Math.Min(box.Width, box.Height));
        var axis = box.Width >= box.Height ? box.Along : box.Across;
        var count = Math.Max(1, (int)Math.Ceiling(longest / shortest - 0.05));
        for (var i = 0; i < count; i++)
            context.BlockHole(
                box.Center + axis * (count == 1 ? 0 : (i / (count - 1.0) - 0.5) * (longest - shortest)), shortest / 2);
    }
}
