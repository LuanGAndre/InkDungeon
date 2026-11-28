namespace DungeonPainter.Core;

/// <summary>A parede em que um baú se apoia: o ponto nela e a normal (suavizada) para dentro do chão.</summary>
internal readonly record struct TreasureBacking(Vec2 Point, Vec2 Normal, double Distance);

/// <summary>Do que um raio ou um baú precisa desviar, além das paredes.</summary>
[Flags]
internal enum TreasureAvoid
{
    None = 0,
    Fences = 1,
    Doors = 2,

    /// <summary>Fossos e poças já postos.</summary>
    Holes = 4,

    /// <summary>Lava, ácido, fogo e estacas pintados que ainda vão ser arrumados.</summary>
    Soft = 8,

    /// <summary>Escadas, aparelhos grandes e o que mais já ocupa o chão.</summary>
    Solids = 16,

    /// <summary>Os outros baús.</summary>
    Chests = 32,

    Everything = Fences | Doors | Holes | Soft | Solids | Chests,

    /// <summary>O que o ouro não cobre nem atravessa.</summary>
    GoldStops = Fences | Doors | Holes | Soft | Solids,
}

/// <summary>Como um baú pode ser encaixado.</summary>
/// <param name="Home">De onde ele sai: nunca vai parar do outro lado de parede, grade ou porta.</param>
/// <param name="Margin">A folga da linha da parede.</param>
/// <param name="ChestGap">O vão mínimo até os outros baús.</param>
internal readonly record struct TreasureFitRules(Vec2 Home, double MaxMove, double Margin, TreasureAvoid Avoid, double ChestGap = 0);

/// <summary>Até onde se vai a partir de um ponto, em todas as direções, sem atravessar nada.</summary>
/// <param name="angles">As direções, em graus, crescendo a partir de 0.</param>
internal sealed class TreasureStar(Vec2 center, double radius, double[] angles, double[] reach)
{
    public Vec2 Center => center;
    public double Radius => radius;

    /// <summary>Nenhum raio parou no caminho: é o círculo inteiro.</summary>
    public bool Whole { get; } = Array.TrueForAll(reach, r => r >= radius - 1e-6);

    public Vec2[] Outline()
    {
        var points = new Vec2[reach.Length];
        for (var i = 0; i < reach.Length; i++)
            points[i] = center + Vec2.FromAngle(angles[i]) * Math.Max(reach[i], 0.01);
        return points;
    }

    public bool Contains(Vec2 point)
    {
        var offset = point - center;
        var length = offset.Length;
        if (length > radius) return false;
        if (length < 1e-9) return true;
        var turn = (offset.AngleDeg + 360) % 360;
        var i = Array.BinarySearch(angles, turn);
        if (i < 0) i = ~i - 1;
        var j = (i + 1) % reach.Length;
        var to = j == 0 ? 360 : angles[j];
        return length <= reach[i] + (reach[j] - reach[i]) * (turn - angles[i]) / (to - angles[i]);
    }
}

/// <summary>Uma grade de baldes de 2 quadrados: acha o que está perto sem olhar tudo.</summary>
internal sealed class TreasureBuckets
{
    private const double Size = 2;
    private readonly Dictionary<(int, int), List<int>> _cells = [];
    private readonly List<int> _seen = [];
    private int _query;

    private static int Cell(double v) => (int)Math.Floor(v / Size);

    public void Add(int id, double left, double top, double right, double bottom)
    {
        while (_seen.Count <= id) _seen.Add(0);
        for (var x = Cell(left); x <= Cell(right); x++)
            for (var y = Cell(top); y <= Cell(bottom); y++)
            {
                if (!_cells.TryGetValue((x, y), out var list)) _cells[(x, y)] = list = [];
                list.Add(id);
            }
    }

    /// <summary>Os que podem tocar o retângulo, sem repetir e na ordem em que entraram.</summary>
    public List<int> Query(double left, double top, double right, double bottom)
    {
        var result = new List<int>();
        if (_cells.Count == 0) return result;
        _query++;
        for (var x = Cell(left); x <= Cell(right); x++)
            for (var y = Cell(top); y <= Cell(bottom); y++)
            {
                if (!_cells.TryGetValue((x, y), out var list)) continue;
                foreach (var id in list)
                {
                    if (_seen[id] == _query) continue;
                    _seen[id] = _query;
                    result.Add(id);
                }
            }
        result.Sort();
        return result;
    }

    public List<int> Around(Vec2 center, double reach) =>
        Query(center.X - reach, center.Y - reach, center.X + reach, center.Y + reach);
}

/// <summary>
/// O chão e os obstáculos que um tesouro enxerga: paredes, grades, portas, fossos, poças, escadas e o
/// que já está posto. Tudo numa grade espacial, para um mapa grande continuar rápido.
/// </summary>
internal sealed class TreasureGround
{
    /// <summary>Entre o que se vê de um tesouro e o meio de um elo de grade.</summary>
    public const double FenceClear = 0.17;

    /// <summary>Até esta largura é um corredor estreito: os baús vão para um lado, nunca um monte.</summary>
    public const double NarrowWidth = 1.3;

    private const double DoorFront = 0.5;   // livre dos dois lados de uma porta
    private const double DoorGold = 0.06;   // o ouro para um pouco antes da porta
    private const double SoftRadius = 0.45; // lava, ácido, fogo e estacas que ainda vão ser arrumados
    private const double SoftLink = 1.5;    // vizinhos assim são uma área só
    private const double CageReach = 3.5;

    private enum Kind { Fence, Door, Hole, Soft }

    private readonly record struct Capsule(Vec2 A, Vec2 B, double Radius, Kind Kind);

    private readonly PlacementContext _context;
    private readonly List<Capsule> _capsules = [];
    private readonly TreasureBuckets _capsuleGrid = new();
    private readonly List<OrientedBox> _solids = [];
    private readonly HashSet<int> _lids = []; // alçapões fechados: obstáculo, mas não separam grupos
    private readonly TreasureBuckets _solidGrid = new();
    private readonly List<OrientedBox> _chests = [];
    private readonly TreasureBuckets _chestGrid = new();
    private readonly List<Chord> _doors;
    private readonly TreasureBuckets _doorGrid = new();
    private readonly List<Vec2> _entrances; // portas e vãos: de onde vem quem chega

    public TreasureGround(PlacementContext context)
    {
        _context = context;
        Map = context.Map;
        WallHalf = context.WallHalf;

        // Um alçapão fechado embaixo de um baú é um baú com armadilha: não empurra.
        var trapdoors = context.Pieces.OfType<PitPiece>()
            .Where(p => p.Profile.Behavior == TrapBehavior.Trapdoor).Select(p => p.Center).ToList();
        bool Trapdoor(Vec2 at) => trapdoors.Any(t => Vec2.Distance(t, at) < 0.3);

        foreach (var (a, b) in context.FenceSegments) Add(new Capsule(a, b, FenceClear, Kind.Fence));

        // O portão numa cerca faz parte dela: o tesouro da jaula chega perto como de um elo, sem a faixa
        // livre das portas (que apertaria os baús lá dentro).
        foreach (var gate in context.Doors.Where(d => d.Place == DoorPlace.Fence))
            Add(new Capsule(gate.Chord.A, gate.Chord.B, FenceClear, Kind.Fence));

        _doors = context.Doors.Where(d => d.Place != DoorPlace.Fence).Select(d => d.Chord).ToList();
        for (var i = 0; i < _doors.Count; i++)
        {
            var chord = _doors[i];
            Add(new Capsule(chord.A, chord.B, DoorGold, Kind.Door));
            var reach = chord.Width / 2 + DoorFront + 0.1;
            var middle = chord.Middle;
            _doorGrid.Add(i, middle.X - reach, middle.Y - reach, middle.X + reach, middle.Y + reach);
        }

        foreach (var (center, radius) in context.Holes)
            if (!Trapdoor(center)) Add(new Capsule(center, center, radius, Kind.Hole));
        AddSoft(context);

        var links = context.FenceSegments.Select(s => Vec2.Lerp(s.A, s.B, 0.5)).ToList();
        foreach (var box in context.Solids)
        {
            // Um retângulo grande em volta de uma cerca inteira não é um obstáculo (o meio dele é livre):
            // os elos já barram.
            if (Trapdoor(box.Center) || (box.Width * box.Height > 1.2 && links.Count(m => box.Contains(m)) >= 3))
                continue;
            AddSolid(box);
        }
        foreach (var stairs in context.Pieces.OfType<StairsPiece>())
            AddSolid(new OrientedBox(stairs.Center, stairs.Width, stairs.Height, stairs.AngleDeg));
        // Um alçapão fechado sem baú pintado em cima fica livre: o ouro e os baús desviam dele (mas ele
        // não separa grupos). Em cima = a menos de 0,7 do meio: pela tela o clique vale a partir de 0,55.
        var painted = context.Items.Where(i => i.Type == Tile.Treasure).Select(i => new Vec2(i.X, i.Y)).ToList();
        foreach (var hatch in context.Pieces.OfType<PitPiece>().Where(p => p.Profile.Behavior == TrapBehavior.Trapdoor))
        {
            var cells = hatch.Cells.Count > 0
                ? hatch.Cells
                : [new OrientedBox(hatch.Center, hatch.Length, hatch.Width, hatch.AngleDeg)];
            if (cells.Any(c => painted.Any(p => Vec2.Distance(p, c.Center) < 0.7))) continue;
            foreach (var cell in cells)
            {
                _lids.Add(_solids.Count);
                AddSolid(cell);
            }
        }

        _entrances = context.Doors.Select(d => d.Chord.Middle).Concat(Map.Openings.Select(o => o.Chord.Middle)).ToList();
    }

    public FloorMap Map { get; }
    public double WallHalf { get; }

    /// <summary>Um baú não passa da arte da parede.</summary>
    public double ChestMargin => WallHalf + 0.005;

    /// <summary>De costas para a parede, o fundo do baú fica aqui, contado da linha dela.</summary>
    public double BackGap => WallHalf + 0.025;

    /// <summary>Só num aperto: o baú encosta um pouco na arte da parede.</summary>
    public double RelaxedMargin => Math.Max(0.06, WallHalf - 0.07);

    private void Add(Capsule capsule)
    {
        var r = capsule.Radius;
        _capsuleGrid.Add(
            _capsules.Count, Math.Min(capsule.A.X, capsule.B.X) - r, Math.Min(capsule.A.Y, capsule.B.Y) - r,
            Math.Max(capsule.A.X, capsule.B.X) + r, Math.Max(capsule.A.Y, capsule.B.Y) + r);
        _capsules.Add(capsule);
    }

    /// <summary>
    /// O que se alastra e ainda vai ser arrumado (a lava vem depois dos tesouros): o ouro não cobre.
    /// Os vizinhos do mesmo jeito formam uma área só, sem frestas.
    /// </summary>
    private void AddSoft(PlacementContext context)
    {
        var soft = context.UnclaimedTraps(
            TrapBehavior.Pool, TrapBehavior.SpikePit, TrapBehavior.Fire, TrapBehavior.OpenPit,
            TrapBehavior.LadderPit).ToList();
        var index = new TreasureBuckets();
        for (var i = 0; i < soft.Count; i++) index.Add(i, soft[i].At.X, soft[i].At.Y, soft[i].At.X, soft[i].At.Y);
        for (var i = 0; i < soft.Count; i++)
        {
            var at = soft[i].At;
            Add(new Capsule(at, at, SoftRadius, Kind.Soft));
            foreach (var j in index.Around(at, SoftLink))
                if (j > i && soft[j].Behavior == soft[i].Behavior && Vec2.Distance(at, soft[j].At) <= SoftLink)
                    Add(new Capsule(at, soft[j].At, SoftRadius, Kind.Soft));
        }
    }

    private static (double Left, double Top, double Right, double Bottom) Bounds(OrientedBox box)
    {
        var c = box.Corners();
        return (c.Min(p => p.X), c.Min(p => p.Y), c.Max(p => p.X), c.Max(p => p.Y));
    }

    private void AddSolid(OrientedBox box)
    {
        var (left, top, right, bottom) = Bounds(box);
        _solidGrid.Add(_solids.Count, left, top, right, bottom);
        _solids.Add(box);
    }

    // ---------- Os baús já postos ----------

    public void AddChest(OrientedBox box)
    {
        var (left, top, right, bottom) = Bounds(box);
        _chestGrid.Add(_chests.Count, left, top, right, bottom);
        _chests.Add(box);
    }

    public int ChestMark => _chests.Count;

    /// <summary>Desfaz os baús postos depois da marca (um arranjo que não deu certo).</summary>
    public void RollbackChests(int mark) => _chests.RemoveRange(mark, _chests.Count - mark);

    public bool OnChest(Vec2 point, double margin)
    {
        foreach (var i in _chestGrid.Around(point, margin + 0.1))
            if (i < _chests.Count && _chests[i].Contains(point, margin)) return true;
        return false;
    }

    // ---------- Quem se liga com quem ----------

    /// <summary>Se dá para ir de um ponto ao outro em linha reta sem atravessar rocha, grade nem porta.</summary>
    public bool SameSide(Vec2 a, Vec2 b) => Map.Visible(a, b) && !Crosses(a, b, doors: true);

    public bool CrossesFence(Vec2 a, Vec2 b) => Crosses(a, b, doors: false);

    private bool Crosses(Vec2 a, Vec2 b, bool doors)
    {
        foreach (var i in Near(a, b))
        {
            var c = _capsules[i];
            if (c.Kind != Kind.Fence && !(doors && c.Kind == Kind.Door)) continue;
            // Um pouco mais comprido: passar bem na emenda de dois elos também é atravessar.
            var tip = (c.B - c.A).Unit * 0.02;
            if (Geo.SegmentsCross(a, b, c.A - tip, c.B + tip)) return true;
        }
        return false;
    }

    private List<int> Near(Vec2 a, Vec2 b) => _capsuleGrid.Query(
        Math.Min(a.X, b.X) - 0.05, Math.Min(a.Y, b.Y) - 0.05, Math.Max(a.X, b.X) + 0.05, Math.Max(a.Y, b.Y) + 0.05);

    /// <summary>
    /// Dois baús podem ser do mesmo grupo: sem rocha, grade, porta, fosso, poça ou coisa sólida no
    /// caminho. O que está embaixo de um dos dois não conta (um baú em cima de um alçapão, por exemplo).
    /// </summary>
    public bool CanJoin(Vec2 a, Vec2 b)
    {
        if (!SameSide(a, b)) return false;
        foreach (var i in Near(a, b))
        {
            var c = _capsules[i];
            if (c.Kind is Kind.Hole or Kind.Soft && Geo.SegmentDistance(a, b, c.A, c.B) < c.Radius - 0.1 &&
                Geo.DistanceToSegment(a, c.A, c.B) >= c.Radius && Geo.DistanceToSegment(b, c.A, c.B) >= c.Radius)
                return false;
        }

        var length = Vec2.Distance(a, b);
        foreach (var i in _solidGrid.Query(
                     Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)))
        {
            var box = _solids[i];
            if (_lids.Contains(i) || box.Contains(a, 0.1) || box.Contains(b, 0.1)) continue;
            for (var t = 0.1; t < length; t += 0.1)
                if (box.Contains(Vec2.Lerp(a, b, t / length))) return false;
        }
        return true;
    }

    // ---------- Raios ----------

    /// <summary>
    /// O ponto tirado de dentro da folga de uma grade, porta, fosso ou poça (para o mesmo lado em que
    /// está): de dentro dela, o contorno de uma mancha passaria por cima. Null quando não há para onde.
    /// </summary>
    public Vec2? ClearOfBarriers(Vec2 point)
    {
        var p = point;
        for (var step = 0; step < 4; step++)
        {
            var moved = false;
            foreach (var i in _capsuleGrid.Around(p, 0.01))
            {
                var c = _capsules[i];
                var q = Geo.ClosestOnSegment(p, c.A, c.B).Point;
                var distance = Vec2.Distance(p, q);
                if (distance >= c.Radius) continue;
                if (distance < 1e-3) return null;
                p = q + (p - q) * ((c.Radius + 0.005) / distance);
                moved = true;
            }
            if (moved) continue;
            if (!SameSide(point, p) || _solidGrid.Around(p, 0.01).Any(i => _solids[i].Contains(p))) return null;
            return p;
        }
        return null;
    }

    /// <summary>
    /// O ponto até onde se vai a partir do centro em cada direção. Onde a corda do contorno passaria
    /// por cima de uma quina, de um poste da grade ou de um fosso, entram raios no meio.
    /// </summary>
    public TreasureStar Star(Vec2 center, double radius, int rays, TreasureAvoid avoid)
    {
        var walls = Map.WallsNear(center, radius);
        // Só o que entra mesmo no círculo: o resto não atrapalha nenhum raio.
        var capsules = new List<int>();
        foreach (var i in _capsuleGrid.Around(center, radius))
        {
            var c = _capsules[i];
            if ((avoid & FlagOf(c.Kind)) != 0 && Geo.DistanceToSegment(center, c.A, c.B) < c.Radius + radius)
                capsules.Add(i);
        }
        var solids = (avoid & TreasureAvoid.Solids) != 0 ? _solidGrid.Around(center, radius) : [];
        double Ray(double angle) =>
            Cast(center, Vec2.FromAngle(angle), radius, avoid, walls, capsules, solids, out _);

        var angles = new List<double>(rays);
        var reach = new List<double>(rays);
        var first = Ray(0);
        var previous = first;
        for (var k = 1; k <= rays; k++)
        {
            double from = 360.0 * (k - 1) / rays, to = 360.0 * k / rays;
            var next = k == rays ? first : Ray(to);
            angles.Add(from);
            reach.Add(previous);
            Refine(from, previous, to, next, 3);
            previous = next;
        }
        AroundCorners();
        return new TreasureStar(center, radius, [.. angles], [.. reach]);

        // Um raio de cada lado de cada ponta de parede dentro do círculo: uma quina entre dois raios não
        // deixa o contorno passar por dentro da rocha.
        void AroundCorners()
        {
            var extra = new List<double>();
            foreach (var i in walls)
            {
                foreach (var end in (ReadOnlySpan<Vec2>)[Map.Walls[i].A, Map.Walls[i].B])
                {
                    var distance = Vec2.Distance(center, end);
                    if (distance < 0.05 || distance >= radius) continue;
                    var angle = (end - center).AngleDeg;
                    extra.Add((angle - 0.4 + 360) % 360);
                    extra.Add((angle + 0.4 + 360) % 360);
                }
            }
            foreach (var angle in extra.Order())
            {
                var at = angles.BinarySearch(angle);
                if (at >= 0) continue;
                angles.Insert(~at, angle);
                reach.Insert(~at, Ray(angle));
            }
        }

        void Refine(double from, double near, double to, double far, int depth)
        {
            if (depth == 0) return;
            var full = near >= radius - 1e-6 && far >= radius - 1e-6;
            Vec2 a = center + Vec2.FromAngle(from) * near, b = center + Vec2.FromAngle(to) * far;
            var touches = ChordTouches(a, b, capsules, solids);
            if (full && !touches) return;
            var middle = (from + to) / 2;
            var value = Ray(middle);
            if (!touches)
            {
                // Até onde iria a corda entre os dois, na direção do meio: uma quina de parede no caminho?
                var chord = RaySegment(center, Vec2.FromAngle(middle), a, b);
                if (chord is not { } line || value >= line - 0.015) return;
            }
            Refine(from, near, middle, value, depth - 1);
            angles.Add(middle);
            reach.Add(value);
            Refine(middle, value, to, far, depth - 1);
        }
    }

    /// <summary>Se a corda passa por dentro da folga de uma grade, fosso, poça ou coisa sólida.</summary>
    private bool ChordTouches(Vec2 a, Vec2 b, List<int> capsules, List<int> solids)
    {
        foreach (var i in capsules)
        {
            var c = _capsules[i];
            if (Geo.SegmentDistance(a, b, c.A, c.B) < c.Radius - 0.015) return true;
        }
        if (solids.Count == 0) return false;
        var middle = Vec2.Lerp(a, b, 0.5);
        foreach (var i in solids)
            if (_solids[i].Contains(middle, -0.015)) return true;
        return false;
    }

    private double Cast(
        Vec2 from, Vec2 direction, double max, TreasureAvoid avoid, IReadOnlyList<int> walls, List<int> capsules,
        List<int> solids, out bool hitFence)
    {
        hitFence = false;
        var best = max;
        foreach (var i in walls)
        {
            var wall = Map.Walls[i];
            if (RaySegment(from, direction, wall.A, wall.B) is { } t && t < best) best = t;
        }
        foreach (var i in capsules)
        {
            var c = _capsules[i];
            if ((avoid & FlagOf(c.Kind)) == 0 || RayCapsule(from, direction, c) is not { } t || t >= best) continue;
            best = t;
            hitFence = c.Kind == Kind.Fence;
        }
        foreach (var i in solids)
        {
            if (RayBox(from, direction, _solids[i]) is not { } t || t >= best) continue;
            best = t;
            hitFence = false;
        }
        return best;
    }

    private static TreasureAvoid FlagOf(Kind kind) => kind switch
    {
        Kind.Fence => TreasureAvoid.Fences,
        Kind.Door => TreasureAvoid.Doors,
        Kind.Hole => TreasureAvoid.Holes,
        _ => TreasureAvoid.Soft,
    };

    private static double? RaySegment(Vec2 from, Vec2 direction, Vec2 a, Vec2 b)
    {
        double ex = b.X - a.X, ey = b.Y - a.Y;
        var cross = direction.X * ey - direction.Y * ex;
        if (Math.Abs(cross) < 1e-12) return null;
        double wx = a.X - from.X, wy = a.Y - from.Y;
        var t = (wx * ey - wy * ex) / cross;
        var u = (wx * direction.Y - wy * direction.X) / cross;
        return t >= 0 && u >= -1e-7 && u <= 1 + 1e-7 ? t : null;
    }

    private static double? RayCircle(Vec2 from, Vec2 direction, Vec2 center, double radius)
    {
        var offset = from - center;
        var b = offset.Dot(direction);
        var q = offset.LengthSquared - radius * radius;
        var discriminant = b * b - q;
        if (discriminant < 0) return null;
        var t = -b - Math.Sqrt(discriminant);
        return t >= 0 ? t : null;
    }

    private static double? Min(double? a, double? b) => a is null ? b : b is null ? a : Math.Min(a.Value, b.Value);

    /// <summary>Quem começa dentro só é barrado se estiver indo para o meio: dá para sair, não entrar.</summary>
    private static double? RayCapsule(Vec2 from, Vec2 direction, Capsule c)
    {
        var closest = Geo.ClosestOnSegment(from, c.A, c.B).Point;
        if (Vec2.Distance(from, closest) < c.Radius - 1e-9)
            return direction.Dot(closest - from) > 1e-9 ? 0 : null;
        var best = Min(RayCircle(from, direction, c.A, c.Radius), RayCircle(from, direction, c.B, c.Radius));
        var side = (c.B - c.A).Unit.Perp * c.Radius;
        if (side == default) return best;
        return Min(best, Min(
            RaySegment(from, direction, c.A + side, c.B + side), RaySegment(from, direction, c.A - side, c.B - side)));
    }

    private static double? RayBox(Vec2 from, Vec2 direction, OrientedBox box)
    {
        if (box.Contains(from)) return direction.Dot(box.Center - from) > 1e-9 ? 0 : null;
        var corners = box.Corners();
        double? best = null;
        for (var i = 0; i < 4; i++) best = Min(best, RaySegment(from, direction, corners[i], corners[(i + 1) % 4]));
        return best;
    }

    // ---------- Paredes ----------

    /// <summary>
    /// A parede em que um objeto se apoia, até <paramref name="reach"/>: a mais próxima; entre as
    /// quase iguais (canto, corredor), a de cima (o baú fica de frente para baixo) e depois a mais reta.
    /// </summary>
    public TreasureBacking? WallAt(Vec2 at, double reach)
    {
        var hits = new List<(Vec2 Point, double Distance, Vec2 Normal)>();
        foreach (var i in Map.WallsNear(at, reach))
        {
            var wall = Map.Walls[i];
            var q = Geo.ClosestOnSegment(at, wall.A, wall.B).Point;
            if ((at - q).Dot(wall.Inward) < -0.02) continue; // é a outra face de uma parede fina
            hits.Add((q, Vec2.Distance(at, q), wall.Inward));
        }
        if (hits.Count == 0) return null;

        var nearest = hits.Min(h => h.Distance);
        var ranked = hits.Where(h => h.Distance <= nearest + 0.12)
            .Select(h => (h.Point, h.Distance, Normal: Smooth(h.Point, h.Normal)))
            .OrderByDescending(h => Math.Round(h.Normal.Y * 4))
            .ThenByDescending(h => Math.Round(Support(h.Point, h.Normal) * 4))
            .ThenBy(h => h.Distance)
            .ThenBy(h => h.Point.Y)
            .ThenBy(h => h.Point.X);
        foreach (var h in ranked)
            if (Map.Visible(at, h.Point + h.Normal * 0.03)) return new TreasureBacking(h.Point, h.Normal, h.Distance);
        return null;
    }

    /// <summary>Paredes à mão tremem: a normal é a média das parecidas num trecho de 0,4 quadrado.</summary>
    private Vec2 Smooth(Vec2 at, Vec2 own)
    {
        var sum = Vec2.Zero;
        foreach (var i in Map.WallsNear(at, 0.4))
        {
            var wall = Map.Walls[i];
            if (wall.Inward.Dot(own) >= 0.75) sum += wall.Inward * Math.Min(wall.Length, 0.8);
        }
        return sum.Length < 1e-9 ? own : sum.Unit;
    }

    /// <summary>Quanto de parede com a mesma cara há em volta do ponto.</summary>
    private double Support(Vec2 at, Vec2 normal) => Map.WallsNear(at, 0.6)
        .Select(i => Map.Walls[i])
        .Where(w => w.Inward.Dot(normal) >= 0.9)
        .Sum(w => Math.Min(w.Length, 1.2));

    /// <summary>Quanto chão há entre a parede e a da frente (a do meio de três medidas).</summary>
    public double DepthAcross(TreasureBacking wall)
    {
        var side = wall.Normal.Perp * 0.15;
        double Depth(Vec2 from)
        {
            // Numa parede tremida a linha dela pode cair um pouco na rocha: mede a partir do chão.
            var skipped = 0.02;
            while (skipped < 0.35 && !Map.IsFloor(from + wall.Normal * skipped)) skipped += 0.05;
            return Map.Raycast(from + wall.Normal * skipped, wall.Normal, 8) is { } hit ? hit.Distance + skipped : 8;
        }
        double a = Depth(wall.Point - side), b = Depth(wall.Point), c = Depth(wall.Point + side);
        return Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));
    }

    /// <summary>A passagem estreita que passa pelo ponto, atravessada de parede a parede.</summary>
    public Chord? PassageAt(Vec2 at, double maxWidth = NarrowWidth)
    {
        if (Map.NearestWall(at, maxWidth / 2 + 0.05) is not { } near) return null;
        // A conta completa é cara: antes, paredes de frente uma para a outra, ou à volta do fundo.
        var normal = near.Inward;
        var room = maxWidth + 0.1;
        double Reach(Vec2 direction) => Map.Raycast(at, direction, room)?.Distance ?? room;
        if (near.Distance + Reach(normal) > room && Reach(normal.Perp) + Reach(-normal.Perp) > room) return null;
        return _context.PassageAt(at, maxWidth);
    }

    /// <summary>
    /// O eixo da sala, para alinhar o que está solto. No meio de um salão (nenhuma parede a 4
    /// quadrados) vale um pouco mais longe: alinhado com a imagem, numa sala torta, ficaria torto.
    /// </summary>
    public double RoomAxis(Vec2 at) =>
        Map.NearestWall(at, 4) is null ? Map.Alignment(at, 6.5) : _context.RoomAxis(at);

    /// <summary>
    /// De onde vem quem chega: a porta ou o vão mais próximo à vista (até 6 quadrados); sem nenhum,
    /// de baixo da tela, como a arte vem.
    /// </summary>
    public Vec2 ViewFrom(Vec2 at)
    {
        Vec2? best = null;
        var bestDistance = 6.0;
        foreach (var target in _entrances)
        {
            var distance = Vec2.Distance(target, at);
            if (distance <= 0.5 || distance > bestDistance) continue;
            if (best is { } b && distance > bestDistance - 1e-9 && (target.Y, target.X).CompareTo((b.Y, b.X)) >= 0)
                continue;
            if (!Map.Visible(at, target)) continue;
            (best, bestDistance) = (target, distance);
        }
        return best is { } found ? (found - at).Unit : new Vec2(0, 1);
    }

    // ---------- Jaula ----------

    /// <summary>
    /// Uma grade fechada em volta: quase todos os raios batem nela. O tesouro vai para o meio (andando
    /// no máximo 0,6) e não passa do raio livre.
    /// </summary>
    public bool TryCage(Vec2 center, out Vec2 middle, out double radius)
    {
        middle = center;
        radius = double.PositiveInfinity;
        if (!_capsuleGrid.Around(center, CageReach).Any(i => _capsules[i].Kind == Kind.Fence)) return false;

        var (points, fences) = Probe(center);
        if (fences < 20) return false;
        var box = new Vec2(
            (points.Min(p => p.X) + points.Max(p => p.X)) / 2, (points.Min(p => p.Y) + points.Max(p => p.Y)) / 2);
        var step = box - center;
        if (step.Length > 0.6) step = step.Unit * 0.6;
        if (SameSide(center, center + step)) middle = center + step;
        var from = middle;
        radius = Probe(from).Points.Min(p => Vec2.Distance(p, from)) - 0.02;
        return true;
    }

    private (List<Vec2> Points, int Fences) Probe(Vec2 from)
    {
        const int rays = 24;
        var walls = Map.WallsNear(from, CageReach);
        var capsules = _capsuleGrid.Around(from, CageReach);
        var points = new List<Vec2>(rays);
        var fences = 0;
        for (var k = 0; k < rays; k++)
        {
            var direction = Vec2.FromAngle(360.0 * k / rays);
            points.Add(from + direction *
                Cast(from, direction, CageReach, TreasureAvoid.Fences, walls, capsules, [], out var fence));
            if (fence) fences++;
        }
        return (points, fences);
    }

    // ---------- Encaixe ----------

    /// <summary>
    /// Empurra o retângulo até ele ficar todo no chão, com a folga das paredes e fora do que as regras
    /// mandam evitar, sem passar para o outro lado de parede, grade ou porta.
    /// </summary>
    public bool TryFit(ref OrientedBox box, TreasureFitRules rules)
    {
        var current = box;
        var before = Vec2.Zero;
        var reversals = 0;
        for (var step = 0; step < 14; step++)
        {
            var (push, worst) = Violation(current, rules);
            if (worst <= 0.004)
            {
                if (Vec2.Distance(current.Center, rules.Home) > rules.MaxMove + 1e-6 ||
                    !SameSide(rules.Home, current.Center) ||
                    !Map.RectOnFloor(current.Center, current.Width, current.Height, current.AngleDeg))
                    return false;
                box = current;
                return true;
            }
            // Empurrado de um lado para o outro (um vão estreito demais): não vai caber.
            if (before.Dot(push) < -0.8 * before.Length * push.Length && ++reversals >= 3) return false;
            before = push;
            current = current with { Center = current.Center + push };
            if (Vec2.Distance(current.Center, rules.Home) > rules.MaxMove + 0.5) return false;
        }
        return false;
    }

    /// <summary>O pior problema do retângulo e o passo que o resolve.</summary>
    private (Vec2 Push, double Worst) Violation(OrientedBox box, TreasureFitRules rules)
    {
        var push = Vec2.Zero;
        var worst = 0.0;
        void Consider(Vec2 step, double need)
        {
            if (need <= worst) return;
            worst = need;
            push = step;
        }

        foreach (var p in Samples(box))
        {
            // No chão basta saber se falta folga (procurar só até a margem é bem mais rápido).
            var floor = Map.IsFloor(p);
            var need = floor ? rules.Margin - Map.DistanceToWall(p, rules.Margin) : rules.Margin + Map.DistanceToWall(p, 3);
            if (need <= worst || need <= 0 || Map.NearestWall(p, 3.5) is not { } hit) continue;
            var away = floor ? p - hit.Point : hit.Point - p;
            Consider((away.Length < 1e-6 ? hit.Inward : away.Unit) * (need + 0.002), need);
        }

        var reach = Math.Sqrt(box.Width * box.Width + box.Height * box.Height) / 2 + 0.1;
        foreach (var i in _capsuleGrid.Around(box.Center, reach))
        {
            var c = _capsules[i];
            if (c.Kind == Kind.Door || (rules.Avoid & FlagOf(c.Kind)) == 0) continue; // a porta tem a zona dela
            if (c.A == c.B)
            {
                var (step, need) = AwayFromDisc(box, c.A, c.Radius);
                Consider(step * 1.01, need);
                continue;
            }
            var along = c.B - c.A;
            var shape = new OrientedBox(
                Vec2.Lerp(c.A, c.B, 0.5), along.Length + 2 * c.Radius, 2 * c.Radius, along.AngleDeg);
            if (box.Separation(shape) is { } s) Consider(s * 1.01, s.Length);
        }

        if ((rules.Avoid & TreasureAvoid.Solids) != 0)
            foreach (var i in _solidGrid.Around(box.Center, reach))
                if (box.Separation(_solids[i], 0.02) is { } s) Consider(s * 1.01, s.Length);

        if ((rules.Avoid & TreasureAvoid.Chests) != 0)
            foreach (var i in _chestGrid.Around(box.Center, reach))
                if (i < _chests.Count && box.Separation(_chests[i], rules.ChestGap) is { } s)
                    Consider(s * 1.01, s.Length);

        if ((rules.Avoid & TreasureAvoid.Doors) != 0)
            foreach (var i in _doorGrid.Around(box.Center, reach))
                if (AwayFromDoor(box, _doors[i], rules.Home) is { } d) Consider(d, d.Length);

        return (push, worst);
    }

    /// <summary>Um disco (fosso, poça) contra o retângulo.</summary>
    private static (Vec2 Step, double Need) AwayFromDisc(OrientedBox box, Vec2 center, double radius)
    {
        var offset = center - box.Center;
        double x = offset.Dot(box.Along), y = offset.Dot(box.Across);
        double halfWidth = box.Width / 2, halfDepth = box.Height / 2;
        if (Math.Abs(x) < halfWidth && Math.Abs(y) < halfDepth)
        {
            var need = Math.Min(halfWidth - Math.Abs(x), halfDepth - Math.Abs(y)) + radius;
            return ((offset.Length < 1e-6 ? new Vec2(0, 1) : -offset.Unit) * need, need);
        }
        var closest = box.Center + box.Along * Math.Clamp(x, -halfWidth, halfWidth) +
                      box.Across * Math.Clamp(y, -halfDepth, halfDepth);
        var gap = Vec2.Distance(closest, center);
        if (gap >= radius) return (Vec2.Zero, 0);
        var away = gap < 1e-6 ? (box.Center - center).Unit : (closest - center).Unit;
        return (away * (radius - gap), radius - gap);
    }

    /// <summary>O passo, pela passagem, que tira o retângulo da frente da porta; null se já está fora.</summary>
    private Vec2? AwayFromDoor(OrientedBox box, Chord door, Vec2 home)
    {
        Vec2 middle = door.Middle, along = door.Direction, normal = door.Normal;
        var corners = box.Corners();
        var half = door.Width / 2;
        if (corners.Max(c => (c - middle).Dot(along)) < -half + 0.02 ||
            corners.Min(c => (c - middle).Dot(along)) > half - 0.02) return null;

        var offset = (home - middle).Dot(normal);
        var side = Math.Abs(offset) > 0.05 ? Math.Sign(offset) : Map.IsRoom(middle + normal * 0.7) ? 1 : -1;
        var nearest = corners.Min(c => side * (c - middle).Dot(normal));
        var farthest = corners.Max(c => side * (c - middle).Dot(normal));
        if (nearest >= DoorFront || farthest <= -DoorFront) return null;
        return normal * (side * (DoorFront - nearest + 0.005));
    }

    /// <summary>Pontos na borda do retângulo, juntos o bastante para um bico de rocha não passar.</summary>
    private static IEnumerable<Vec2> Samples(OrientedBox box)
    {
        var corners = box.Corners();
        for (var i = 0; i < 4; i++)
        {
            Vec2 a = corners[i], b = corners[(i + 1) % 4];
            var steps = Math.Max(2, (int)Math.Ceiling(Vec2.Distance(a, b) / 0.22));
            for (var k = 0; k < steps; k++) yield return Vec2.Lerp(a, b, (double)k / steps);
        }
    }

    /// <summary>
    /// A folga em volta do ponto: a distância até a parede, negativa na rocha. Para comparar com um
    /// limite, procurar só até ele é bem mais rápido.
    /// </summary>
    public double Clearance(Vec2 point, double max) => Map.Clearance(point, max);
}
