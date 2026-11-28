using DungeonPainter.Core.Generation;

namespace DungeonPainter.Core;

/// <summary>O estado de conservação de uma sala.</summary>
internal enum DecorWear
{
    Intact,
    Abandoned,
    Ruined,
}

/// <summary>
/// O eixo de uma sala: "para o fundo" a partir da entrada principal, o meio, a largura (atravessada)
/// e o comprimento (ao longo).
/// </summary>
internal readonly record struct DecorFrame(Vec2 Center, Vec2 Forward, double Width, double Length)
{
    public Vec2 Side => Forward.Perp;

    /// <summary><paramref name="across"/> para o lado, <paramref name="deep"/> em direção ao fundo.</summary>
    public Vec2 At(double across, double deep) => Center + Side * across + Forward * deep;

    /// <summary>O giro de uma peça que olha para <paramref name="front"/> (a arte olha para baixo).</summary>
    public static double Facing(Vec2 front) => DecorArranger.Normalize(front.AngleDeg - 90);

    /// <summary>Virado para quem entra.</summary>
    public double FacingDoor => Facing(-Forward);

    public double FacingBack => Facing(Forward);

    /// <summary>Uma peça deitada atravessada na sala (o altar).</summary>
    public double Across => DecorArranger.Normalize(Side.AngleDeg);

    /// <summary>O eixo comprido vertical da arte ao longo da sala (sarcófagos).</summary>
    public double Upright => DecorArranger.Normalize(Forward.AngleDeg + 90);

    /// <summary>O eixo comprido horizontal da arte ao longo da sala (tapetes).</summary>
    public double Along => DecorArranger.Normalize(Forward.AngleDeg);
}

/// <summary>Numera os grupos de peças iguais e os ajuntamentos que podem se encostar.</summary>
internal sealed class DecorNumbers(int firstStroke)
{
    private int _stroke = firstStroke;
    private int _cluster;

    /// <summary>Se o mapa já tem a pilha de mantimentos no meio de um depósito.</summary>
    public bool CentrePile { get; set; }

    public int NewMatch() => _stroke++;
    public int NewCluster() => ++_cluster;
}

/// <summary>
/// As ferramentas para mobiliar uma sala: encostar na parede, ocupar cantos, seguir o eixo, pôr grupos
/// inteiros ou nada. Cada tentativa passa pelas regras de <see cref="DecorSpace"/>.
/// </summary>
internal sealed partial class DecorRoomPainter
{
    /// <summary>A meia espessura de parede usada nas contas; o desenho depois encosta na parede de verdade.</summary>
    public const double WallHalf = MapCatalog.DefaultWallHalf;

    private readonly DecorAnalysis _a;
    private readonly DecorSpace _space;
    private DecorFrame? _frame;

    public DecorRoomPainter(
        DecorAnalysis analysis, DecorSpace space, DecorRoom room, GenRng rng, DecorNumbers numbers)
    {
        _a = analysis;
        _space = space;
        Room = room;
        Rng = rng;
        Numbers = numbers;
    }

    public DecorRoom Room { get; }
    public GenRng Rng { get; }
    public DecorNumbers Numbers { get; }
    public DecorWear Wear { get; set; }

    /// <summary>Quanto do chão os sólidos podem ocupar.</summary>
    public double DensityCap { get; set; } = 0.18;

    /// <summary>Os baús da sala (um monte deles muda o jeito de mobiliar).</summary>
    public int Chests => Room.Items.Count(i => i.Type == Tile.Treasure);

    public double Area => Room.Area;

    private static DecorRole R(string id) => DecorCatalog.Get(id);

    /// <summary>Numa sala arruinada, parte dos móveis já sumiu.</summary>
    private bool Gone() => Wear == DecorWear.Ruined && Rng.Chance(0.25);

    // ---------- Tentativas ----------

    public bool Try(DecorSpot spot) => TryAll([spot]);

    /// <summary>O grupo inteiro ou nada: cada peça cabe, o aperto não passa do limite e nada se fecha.</summary>
    public bool TryAll(IReadOnlyList<DecorSpot> spots)
    {
        if (spots.Count == 0) return false;
        foreach (var spot in spots)
            if (!_space.Fits(spot, Room, spots))
                return false;
        var solid = spots.Where(s => s.Kind == DecorKind.Solid && !s.Essential)
            .Sum(s => s.Box.Width * s.Box.Height);
        if (solid > 0 && _space.SolidArea(Room) + solid > DensityCap * Area) return false;
        if (!_space.StaysOpen(Room, spots)) return false;
        foreach (var spot in spots) _space.Commit(spot, Room);
        return true;
    }

    /// <summary>A primeira opção que couber, olhando no máximo <paramref name="limit"/>.</summary>
    public DecorSpot? TryFirst(IEnumerable<DecorSpot> candidates, int limit = 40)
    {
        foreach (var spot in candidates.Take(limit))
            if (Try(spot))
                return spot;
        return null;
    }

    public bool TryFirstGroup(IEnumerable<IReadOnlyList<DecorSpot>> candidates, int limit = 12)
    {
        foreach (var group in candidates.Take(limit))
            if (TryAll(group))
                return true;
        return false;
    }

    private DecorSpot Spot(string role, Vec2 at, double angle) => new(R(role), at, DecorArranger.Normalize(angle));

    // ---------- Paredes ----------

    /// <summary>De costas para a parede, no ponto <paramref name="u"/> do trecho.</summary>
    public static DecorSpot OnWall(DecorRole role, DecorWall wall, double u)
    {
        var depth = role.MaxSize.Height;
        var at = wall.At(u) + wall.Inward * (WallHalf - role.Overlap + depth / 2);
        return new DecorSpot(role, at, DecorArranger.BackAngle(wall.Inward));
    }

    /// <summary>
    /// Os lugares ao longo das paredes onde a peça cabe de comprido: junto de cada ponta, no meio e de
    /// meio em meio quadrado.
    /// </summary>
    public IEnumerable<(DecorSpot Spot, DecorWall Wall, double U)> WallSlots(
        DecorRole role, double ends = 0.2, Func<DecorWall, bool>? where = null, double step = 0.5)
    {
        var width = role.MaxSize.Width;
        foreach (var wall in Room.Walls)
        {
            if (where is not null && !where(wall)) continue;
            double from = width / 2 + ends, to = wall.Length - width / 2 - ends;
            if (to < from - 1e-9) continue;
            var spots = new SortedSet<double> { from, to, wall.Length / 2 };
            for (var u = from + step; u < to; u += step) spots.Add(u);
            foreach (var u in spots)
                if (u >= from - 1e-9 && u <= to + 1e-9)
                    yield return (OnWall(role, wall, u), wall, u);
        }
    }

    /// <summary>Longe das entradas, de preferência num canto ou no meio de uma parede, com um acaso.</summary>
    private double WallScore(DecorSpot spot, DecorWall wall, double u)
    {
        var half = spot.Role.MaxSize.Width / 2;
        var flush = Math.Min(u - half, wall.Length - u - half);
        var centered = Math.Abs(u - wall.Length / 2);
        return Math.Min(MouthDistance(spot.Center), 5) +
               (flush < 0.45 ? 1.6 : centered < 0.2 ? 1.2 : 0) + Rng.Uniform(0, 1.5);
    }

    public DecorSpot? PlaceOnWall(
        string role, Func<DecorSpot, DecorWall, double, double>? score = null, Func<DecorWall, bool>? where = null,
        double ends = 0.2, int? match = null, int cluster = 0)
    {
        var kind = R(role);
        var options = WallSlots(kind, ends, where)
            .Select(c => (Spot: c.Spot with { Match = match, Cluster = cluster },
                Score: score is null ? WallScore(c.Spot, c.Wall, c.U) : score(c.Spot, c.Wall, c.U)))
            .OrderByDescending(c => c.Score).ThenBy(c => c.Spot.Center.Y).ThenBy(c => c.Spot.Center.X)
            .Select(c => c.Spot);
        return TryFirst(options);
    }

    /// <summary>Se o trecho tem uma entrada da sala a menos de <paramref name="reach"/>.</summary>
    public bool NearMouth(DecorWall wall, double reach = 1.0) =>
        Room.Mouths.Any(m => Geo.DistanceToSegment(m.Center, wall.A, wall.B) < reach + m.Width / 2);

    /// <summary>Os trechos de parede do mais comprido ao mais curto, primeiro os sem entrada.</summary>
    public IEnumerable<DecorWall> LongWalls(double min = 0) => Room.Walls
        .Where(w => w.Length >= min)
        .OrderBy(w => NearMouth(w, 0.5) ? 1 : 0)
        .ThenByDescending(w => w.Length)
        .ThenBy(w => w.A.Y).ThenBy(w => w.A.X);

    public double MouthDistance(Vec2 at) =>
        Room.Mouths.Count == 0 ? 6 : Room.Mouths.Min(m => Vec2.Distance(m.Center, at));

    // ---------- Cantos ----------

    public IReadOnlyList<DecorCorner> ShuffledCorners()
    {
        var corners = Room.Corners.ToList();
        Rng.Shuffle(corners);
        // De preferência longe das entradas.
        return corners.OrderByDescending(c => Math.Min(MouthDistance(c.Point), 3.5)).ToList();
    }

    /// <summary>O ponto a <paramref name="d1"/> da primeira parede do canto e <paramref name="d2"/> da segunda.</summary>
    public static Vec2 CornerPoint(DecorCorner corner, double d1, double d2)
    {
        Vec2 n1 = corner.First.Inward, n2 = corner.Second.Inward;
        var k = n1.Dot(n2);
        var det = Math.Max(0.2, 1 - k * k);
        return corner.Point + n1 * ((d1 - k * d2) / det) + n2 * ((d2 - k * d1) / det);
    }

    /// <summary>As direções que saem do canto ao longo das duas paredes.</summary>
    public static (Vec2 First, Vec2 Second) CornerArms(DecorCorner corner) =>
        (-corner.First.Along, corner.Second.Along);

    /// <summary>Um ajuntamento de barris num canto, encostados nas duas paredes.</summary>
    public bool BarrelNest(DecorCorner corner, int count)
    {
        var (first, second) = CornerArms(corner);
        var role = R("barrel");
        var radius = role.MaxSize.Width / 2;
        var home = CornerPoint(corner, WallHalf + radius, WallHalf + radius);
        var cluster = Numbers.NewCluster();
        Vec2[] spots = [home, home + first * 0.79, home + second * 0.79, home + first * 1.58];
        var placed = 0;
        for (var k = 0; k < Math.Min(count, spots.Length); k++)
        {
            var spot = new DecorSpot(role, spots[k], Rng.Uniform(-180, 180))
                { Cluster = cluster, WallClearance = 0.12, BoxTurn = first.AngleDeg };
            if (Try(spot)) placed++;
            else if (k == 0) return false;
        }
        // De vez em quando um barril deitado encostado no monte.
        if (placed >= 2 && count >= 3 && Rng.Chance(0.3))
            Try(new DecorSpot(R("barrel-lying"), home + (first + second).Unit * 1.12, Rng.Uniform(-180, 180))
                { Cluster = cluster, WallClearance = 0.05 });
        return placed > 0;
    }

    /// <summary>Um monte de sacos num canto, um pouco uns por cima dos outros.</summary>
    public bool SackHeap(DecorCorner corner, int count)
    {
        var (first, second) = CornerArms(corner);
        var role = R("sack");
        var reach = role.MaxSize.Width / 2;
        var home = CornerPoint(corner, WallHalf + reach * 0.9, WallHalf + reach * 0.9);
        var cluster = Numbers.NewCluster();
        Vec2[] spots = [home, home + first * 0.62, home + second * 0.62, home + (first + second) * 0.45];
        var placed = 0;
        for (var k = 0; k < Math.Min(count, spots.Length); k++)
        {
            var spot = new DecorSpot(role, spots[k], Rng.Uniform(-180, 180))
                { Cluster = cluster, WallClearance = 0.05, BoxTurn = first.AngleDeg };
            if (Try(spot)) placed++;
            else if (k == 0) return false;
        }
        return placed > 0;
    }

    /// <summary>Uma peça solta num canto, afastada das duas paredes.</summary>
    public bool InCorner(string role, DecorCorner corner, double gap = 0.18, double? angle = null)
    {
        var kind = R(role);
        var (w, h) = kind.MaxSize;
        var turn = angle ?? DecorArranger.BackAngle(corner.First.Inward);
        var half = Math.Max(w, h) / 2;
        var at = CornerPoint(corner, WallHalf + gap + half * 0.85, WallHalf + gap + half * 0.85);
        return Try(new DecorSpot(kind, at, DecorArranger.Normalize(turn)) { WallClearance = 0.1 });
    }

    public bool InAnyCorner(string role, double gap = 0.18, double? angle = null) =>
        ShuffledCorners().Any(c => InCorner(role, c, gap, angle));

    // ---------- Pontos no meio da sala ----------

    /// <summary>Pontos da sala a pelo menos <paramref name="clear"/> das paredes, numa grade.</summary>
    public IEnumerable<Vec2> Inner(double clear, double step = 0.5)
    {
        var stride = Math.Max(1, (int)Math.Round(step * DecorAnalysis.S));
        var found = new List<Vec2>();
        foreach (var p in Room.Samples)
        {
            if (p % _a.Cols % stride != 0 || p / _a.Cols % stride != 0) continue;
            var at = new Vec2((p % _a.Cols) / (double)DecorAnalysis.S, (p / _a.Cols) / (double)DecorAnalysis.S);
            if (_a.OwnerAt(at) != Room.Id || _a.Map.DistanceToWall(at, clear) < clear - 1e-6) continue;
            found.Add(at);
        }
        return found;
    }

    /// <summary>Pontos num anel junto das paredes (para as grutas).</summary>
    public List<Vec2> NearWallPoints(double from, double to, double step = 0.5)
    {
        var points = Inner(from, step).Where(p => _a.Map.DistanceToWall(p, to + 0.1) <= to).ToList();
        Rng.Shuffle(points);
        return points;
    }

    // ---------- Eixo ----------

    /// <summary>
    /// O eixo da sala: o das paredes, apontando da entrada principal (a mais perto da escada de
    /// entrada) para o fundo. No templo vale o eixo planejado.
    /// </summary>
    public DecorFrame Frame => _frame ??= FindFrame();

    private DecorFrame FindFrame()
    {
        var toward = new Vec2(0, -1);
        var planned = false;
        if (_a.Hints?.Axis is { } axis &&
            Room.Hint?.Role is RoomRole.Sanctum or RoomRole.Nave or RoomRole.Vestibule or RoomRole.Chapel or
                RoomRole.Treasury or RoomRole.Keep)
        {
            toward = axis.Unit;
            planned = true;
            // Uma capela lateral aponta para o lado oposto à própria porta.
            if (Room.Hint.Role == RoomRole.Chapel && MainMouth() is { } side &&
                Math.Abs(side.Inward.Dot(axis)) < 0.5)
                (toward, planned) = (side.Inward, false);
        }
        else if (MainMouth() is { } mouth) toward = mouth.Inward;

        // O eixo planejado do gerador é exato; os outros se ajustam à direção das paredes.
        var forward = planned
            ? toward
            : Enumerable.Range(0, 4)
                .Select(k => Vec2.FromAngle(Room.AxisAngle + 90 * k))
                .MaxBy(v => v.Dot(toward));
        var side2 = forward.Perp;
        double minA = double.MaxValue, maxA = double.MinValue, minD = double.MaxValue, maxD = double.MinValue;
        foreach (var p in Room.Samples)
        {
            var at = _a.PointOf(p) - Room.Centroid;
            double across = at.Dot(side2), deep = at.Dot(forward);
            minA = Math.Min(minA, across);
            maxA = Math.Max(maxA, across);
            minD = Math.Min(minD, deep);
            maxD = Math.Max(maxD, deep);
        }
        var center = Room.Centroid + side2 * ((minA + maxA) / 2) + forward * ((minD + maxD) / 2);
        var pad = 1.0 / DecorAnalysis.S;
        return new DecorFrame(center, forward, maxA - minA + pad, maxD - minD + pad);
    }

    /// <summary>A entrada principal: a mais perto da escada de entrada; no empate, a mais larga.</summary>
    public DecorMouth? MainMouth() => Room.Mouths
        .OrderBy(m => DepthAt(m.Center))
        .ThenByDescending(m => m.Width)
        .ThenBy(m => m.Center.Y).ThenBy(m => m.Center.X)
        .FirstOrDefault();

    private double DepthAt(Vec2 at) => _depthOf is null ? 0 : _depthOf(at);

    private Func<Vec2, double>? _depthOf;

    public void UseDepth(Func<Vec2, double> depth) => _depthOf = depth;

    /// <summary>
    /// Até onde dá para ir dos dois lados do eixo, à altura <paramref name="deep"/>: a parede de
    /// verdade mais perto (salas tortas e redondas são mais estreitas que o retângulo em volta).
    /// </summary>
    public double SideReach(double deep)
    {
        var from = Frame.At(0, deep);
        if (!_a.Map.IsFloor(from)) return 0;
        var right = _a.Map.Raycast(from, Frame.Side, 60)?.Distance ?? 60;
        var left = _a.Map.Raycast(from, -Frame.Side, 60)?.Distance ?? 60;
        return Math.Min(Math.Min(left, right), Frame.Width / 2);
    }

    /// <summary>Um par espelhado rente às paredes dos lados, à altura <paramref name="deep"/>.</summary>
    public bool SidePair(string role, double deep, double margin, double angleLeft, double angleRight)
    {
        var reach = SideReach(deep) - margin;
        return reach >= 1.2 && Pair(role, reach, deep, angleLeft, angleRight);
    }

    /// <summary>
    /// Um lugar na parede que fecha a sala na direção <paramref name="end"/> (o fundo, um lado), na
    /// posição mais perto de <paramref name="near"/>. Null se não houver trecho que caiba.
    /// </summary>
    public DecorSpot? OnEndWall(string role, Vec2 end, Vec2 near, double maxSlide = 0.6)
    {
        var kind = R(role);
        var half = kind.MaxSize.Width / 2;
        DecorSpot? best = null;
        var bestScore = double.MaxValue;
        foreach (var wall in Room.Walls)
        {
            if (wall.Inward.Dot(-end) < 0.9 || wall.Length < 2 * half + 0.3) continue;
            var u = (near - wall.A).Dot(wall.Along);
            var clamped = Math.Clamp(u, half + 0.15, wall.Length - half - 0.15);
            if (Math.Abs(clamped - u) > maxSlide) continue;
            var spot = OnWall(kind, wall, clamped);
            // A parede mais ao fundo naquela direção.
            var score = Math.Abs(clamped - u) - (spot.Center - Room.Centroid).Dot(end) * 0.2;
            if (score >= bestScore) continue;
            (best, bestScore) = (spot, score);
        }
        return best;
    }

    /// <summary>A parede do fundo, na posição atravessada <paramref name="across"/>.</summary>
    public DecorSpot? OnFarWall(string role, double across, double maxSlide = 0.6) =>
        OnEndWall(role, Frame.Forward, Frame.At(across, Frame.Length / 2), maxSlide);

    /// <summary>Um par espelhado no eixo: os dois ou nenhum.</summary>
    public bool Pair(string role, double across, double deep, double angleLeft, double angleRight, int? match = null) =>
        TryAll(Mirrored(role, across, deep, angleLeft, angleRight, match ?? Numbers.NewMatch()));

    public bool Pair(string role, double across, double deep, double angle, int? match = null) =>
        Pair(role, across, deep, angle, angle, match);

    private DecorSpot[] Mirrored(
        string role, double across, double deep, double angleLeft, double angleRight, int? match,
        double? clearance = null) =>
    [
        Spot(role, Frame.At(-across, deep), angleLeft) with { Match = match, WallClearance = clearance },
        Spot(role, Frame.At(across, deep), angleRight) with { Match = match, WallClearance = clearance },
    ];
}
