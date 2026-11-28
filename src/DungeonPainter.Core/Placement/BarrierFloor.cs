namespace DungeonPainter.Core;

/// <summary>Uma grade espacial pequena: cada item fica nas células que o retângulo dele toca.</summary>
internal sealed class BarrierGrid(double cell)
{
    private const double Limit = 1e5; // objetos de arquivo com coordenadas absurdas não estouram as contas
    private const int MaxSpan = 64;   // um retângulo gigante não vira milhões de células

    private readonly Dictionary<(int, int), List<int>> _cells = [];

    private int Index(double v) => (int)Math.Floor(Math.Clamp(double.IsFinite(v) ? v : 0, -Limit, Limit) / cell);

    public void Add(int id, Vec2 a, Vec2 b)
    {
        int x0 = Index(Math.Min(a.X, b.X)), x1 = Math.Min(Index(Math.Max(a.X, b.X)), x0 + MaxSpan);
        int y0 = Index(Math.Min(a.Y, b.Y)), y1 = Math.Min(Index(Math.Max(a.Y, b.Y)), y0 + MaxSpan);
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                if (!_cells.TryGetValue((x, y), out var list)) _cells[(x, y)] = list = [];
                list.Add(id);
            }
    }

    public void Add(int id, Vec2 at) => Add(id, at, at);

    /// <summary>Quem pode tocar o retângulo, em ordem crescente e sem repetição.</summary>
    public List<int> Query(double left, double top, double right, double bottom)
    {
        var result = new List<int>();
        int x0 = Index(left), x1 = Math.Min(Index(right), x0 + MaxSpan);
        int y0 = Index(top), y1 = Math.Min(Index(bottom), y0 + MaxSpan);
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
                if (_cells.TryGetValue((x, y), out var list)) result.AddRange(list);
        if (result.Count < 2) return result;
        result.Sort();
        var kept = 1;
        for (var i = 1; i < result.Count; i++)
            if (result[i] != result[kept - 1]) result[kept++] = result[i];
        result.RemoveRange(kept, result.Count - kept);
        return result;
    }

    public List<int> Near(Vec2 at, double radius) =>
        Query(at.X - radius, at.Y - radius, at.X + radius, at.Y + radius);

    public List<int> Near(Vec2 a, Vec2 b, double margin) => Query(
        Math.Min(a.X, b.X) - margin, Math.Min(a.Y, b.Y) - margin,
        Math.Max(a.X, b.X) + margin, Math.Max(a.Y, b.Y) + margin);
}

/// <summary>Para onde uma ponta de cerca vai.</summary>
/// <param name="Reach">Quanto ela avança do último poste.</param>
/// <param name="Built">Entra numa parede ou encosta no batente de uma porta.</param>
internal readonly record struct BarrierEnd(Vec2 Point, double Reach, bool Built);

/// <summary>
/// As perguntas que as cercas fazem sobre o lugar: portas no caminho, o eixo da sala, passagens,
/// para onde se olha, o que mais está por perto e até onde uma ponta pode ir.
/// </summary>
internal sealed class BarrierFloor
{
    /// <summary>A que distância da porta fica uma barra pintada em cima dela.</summary>
    public const double DoorClearance = 0.4;

    /// <summary>A barricada fica um pouco mais longe: as pontas dela apontam para a porta.</summary>
    public const double BarricadeDoorClearance = 0.5;

    /// <summary>Uma ponta com parede até aqui, no rumo dela, entra na parede.</summary>
    public const double WallReach = 0.75;

    /// <summary>Quanto uma ponta solta passa do último poste.</summary>
    public const double FreeEnd = 0.45;

    /// <summary>Um batente logo à frente, na linha da cerca, até aqui: a cerca vai até ele (um portão nela).</summary>
    private const double JambReach = 1.05;

    /// <summary>O poste de um portão na cerca puxa uma ponta próxima mesmo de lado (numa quina da jaula).</summary>
    private const double GateReach = 1.15;
    private const double GateTurn = 105; // mas nunca para trás

    private const double SameDoorLine = 0.15; // um trecho a menos disto, correndo junto da porta, passa por cima dela

    private readonly PlacementContext _context;
    private readonly Chord[] _doors;
    private readonly Vec2[] _gatePosts;
    private readonly BarrierGrid _doorGrid = new(2);
    private readonly Vec2[] _objects;
    private readonly Vec2[] _chests;
    private readonly BarrierGrid _objectGrid = new(2);
    private readonly BarrierGrid _chestGrid = new(4);
    private readonly BarrierGrid _mouthGrid = new(4); // os vãos, para não olhar todos a cada barra

    public BarrierFloor(PlacementContext context)
    {
        _context = context;
        _doors = context.Doors.Select(d => d.Chord).ToArray();
        _gatePosts = context.Doors.Where(d => d.Place == DoorPlace.Fence)
            .SelectMany(d => new[] { d.Chord.A, d.Chord.B }).ToArray();
        for (var i = 0; i < _doors.Length; i++) _doorGrid.Add(i, _doors[i].A, _doors[i].B);

        var openings = context.Map.Openings;
        for (var i = 0; i < openings.Count; i++)
        {
            Vec2 low = openings[i].Chord.A, high = low;
            foreach (var p in openings[i].BoundaryRun.Append(openings[i].Chord.B))
            {
                low = new Vec2(Math.Min(low.X, p.X), Math.Min(low.Y, p.Y));
                high = new Vec2(Math.Max(high.X, p.X), Math.Max(high.Y, p.Y));
            }
            _mouthGrid.Add(i, low, high);
        }

        // O que é sólido (e não é cerca): uma ponta solta não passa por cima. Poças e névoas ficam por baixo.
        var solid = context.Items
            .Where(i => i.Type is Tile.Treasure or Tile.Entrance or Tile.Exit or Tile.Decor)
            .Select(i => new Vec2(i.X, i.Y))
            .Concat(context.Traps.Where(t => t.Behavior is TrapBehavior.Guillotine or TrapBehavior.Crossbow
                    or TrapBehavior.Plant or TrapBehavior.Single or TrapBehavior.FishTrap or TrapBehavior.RatTrap
                    or TrapBehavior.HuntingTrap or TrapBehavior.Marker or TrapBehavior.Custom
                    or TrapBehavior.OpenPit or TrapBehavior.LadderPit or TrapBehavior.Trapdoor
                    or TrapBehavior.SpikePit)
                .Select(t => t.At));
        _objects = [.. solid];
        for (var i = 0; i < _objects.Length; i++) _objectGrid.Add(i, _objects[i]);

        _chests = context.Items.Where(i => i.Type == Tile.Treasure).Select(i => new Vec2(i.X, i.Y)).ToArray();
        for (var i = 0; i < _chests.Length; i++) _chestGrid.Add(i, _chests[i]);
    }

    public PlacementContext Context => _context;
    public FloorMap Map => _context.Map;

    /// <summary>A distância do centro de uma barra deitada junto à parede até a linha da parede.</summary>
    public double WallGap => _context.WallHalf + 0.2;

    public static double DoorKeepOff(FenceStyle style) =>
        style == FenceStyle.Stakes ? BarricadeDoorClearance : DoorClearance;

    // ---------- Portas ----------

    /// <summary>Se o trecho atravessa uma porta, ou corre por cima dela.</summary>
    public bool CrossesDoor(Vec2 a, Vec2 b)
    {
        foreach (var i in _doorGrid.Near(a, b, 0.3))
        {
            var door = _doors[i];
            if (Geo.SegmentsCross(a, b, door.A, door.B)) return true;
            var width = door.Width;
            for (var k = 1; k < 6; k++)
            {
                var q = Vec2.Lerp(a, b, k / 6.0);
                var (foot, t) = Geo.ClosestOnSegment(q, door.A, door.B);
                if (Vec2.Distance(q, foot) < SameDoorLine && t * width > 0.08 && (1 - t) * width > 0.08)
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// A porta mais perto do ponto, até o raio dado. <c>Interior</c> é falso quando o ponto mais
    /// próximo é um batente (ao lado da porta, não na frente dela).
    /// </summary>
    public (Chord Door, Vec2 Foot, double Distance, bool Interior)? DoorNear(Vec2 at, double radius)
    {
        (Chord, Vec2, double, bool)? best = null;
        var closest = radius;
        foreach (var i in _doorGrid.Near(at, radius))
        {
            var door = _doors[i];
            var (foot, t) = Geo.ClosestOnSegment(at, door.A, door.B);
            var distance = Vec2.Distance(at, foot);
            if (distance > closest || (best is not null && distance > closest - 1e-9)) continue;
            closest = distance;
            best = (door, foot, distance, t * door.Width > 0.08 && (1 - t) * door.Width > 0.08);
        }
        return best;
    }

    /// <summary>Chão o caminho todo e nenhuma porta no meio.</summary>
    public bool Reaches(Vec2 a, Vec2 b) => Map.Visible(a, b) && !CrossesDoor(a, b);

    // ---------- O lugar ----------

    /// <summary>
    /// Como <see cref="FloorMap.NearestWall"/>. Numa quina, ou entre paredes à mesma distância, o
    /// trecho que o índice devolve depende do mapa inteiro: aqui o desempate olha só o lugar, para um
    /// objeto longe não mudar nenhuma cerca.
    /// </summary>
    public WallHit? Wall(Vec2 at, double radius)
    {
        if (Map.NearestWall(at, radius) is not { } hit) return null;
        var tied = WallsByDistance(at, hit.Distance + 1e-6);
        if (tied.Count < 2) return hit;
        var (wall, index) = tied[0];
        var point = Geo.ClosestOnSegment(at, wall.A, wall.B).Point;
        return new WallHit(point, hit.Distance, wall.Inward, index);
    }

    /// <summary>Como <see cref="PlacementContext.CornerAt"/>, com o mesmo desempate de <see cref="Wall"/>.</summary>
    public (WallSegment First, WallSegment Second)? Corner(Vec2 at, double reach)
    {
        var walls = WallsByDistance(at, reach);
        for (var i = 0; i < walls.Count; i++)
            for (var j = i + 1; j < walls.Count; j++)
                if (Math.Abs(walls[i].Wall.Direction.Dot(walls[j].Wall.Direction)) <= 0.5) // 60 graus ou mais
                    return (walls[i].Wall, walls[j].Wall);
        return null;
    }

    // Do mais perto ao mais longe; empates (a menos de um milésimo de milésimo) pela posição.
    private List<(WallSegment Wall, int Index)> WallsByDistance(Vec2 at, double reach) => Map.WallsNear(at, reach)
        .Select(i => (Wall: Map.Walls[i], Index: i))
        .OrderBy(w => Math.Round(Geo.DistanceToSegment(at, w.Wall.A, w.Wall.B), 6))
        .ThenBy(w => w.Wall.A.X).ThenBy(w => w.Wall.A.Y)
        .ThenBy(w => w.Wall.B.X).ThenBy(w => w.Wall.B.Y)
        .ToList();

    /// <summary>
    /// O eixo das paredes em volta, em graus (-45 a 45). O raio cresce até alcançar a parede mais
    /// próxima: no meio de uma sala grande e torta o eixo continua sendo o dela.
    /// </summary>
    public double RoomAxis(Vec2 at)
    {
        var wall = Map.DistanceToWall(at, 18);
        return Map.Alignment(at, Math.Min(20, Math.Max(4, wall + 2)));
    }

    /// <summary>A passagem pelo ponto, até a largura dada; null em sala aberta.</summary>
    public Chord? Passage(Vec2 at, double maxWidth) => MayBePassage(at, maxWidth) ? Map.CrossSection(at, maxWidth) : null;

    /// <summary>
    /// A passagem pelo ponto, a esquadro com a parede mais próxima. Onde o corredor se abre numa sala
    /// (uma torre), a corda mais curta sai torta, da quina da abertura; a barreira fica reta, da
    /// largura do corredor, mesmo que uma das pontas fique no ar.
    /// </summary>
    public Chord? SquarePassage(Vec2 at, double maxWidth)
    {
        if (Passage(at, maxWidth) is not { } chord) return null;
        if (Wall(at, maxWidth) is not { } wall) return chord;
        var across = wall.Inward.Dot(chord.Direction) < 0 ? -wall.Inward : wall.Inward;
        var skew = BarrierMath.AngleBetween(across, chord.Direction);
        if (skew is <= 10 or > 40) return chord;

        var width = chord.Width * Math.Cos(skew * Math.PI / 180);
        if (Map.Raycast(at, -wall.Inward, width + 0.35) is not { } near) return chord;
        var rest = width - near.Distance;
        if (rest <= 0.2) return chord;
        var far = Map.Raycast(at, wall.Inward, rest + 0.35);
        var other = far?.Point ?? at + wall.Inward * rest;
        if (far is null && !Map.IsFloor(other)) return chord;
        return (other - near.Point).Dot(chord.Direction) < 0
            ? new Chord(other, near.Point)
            : new Chord(near.Point, other);
    }

    // Um teste barato antes do caro: sem duas paredes opostas perto, não há passagem.
    private bool MayBePassage(Vec2 at, double maxWidth)
    {
        if (!Map.IsFloor(at)) return false;
        var reach = maxWidth * 1.2;
        if (Map.DistanceToWall(at, maxWidth / 2 + 0.05) > maxWidth / 2) return false;
        for (var k = 0; k < 6; k++)
        {
            var direction = Vec2.FromAngle(k * 30);
            if (Map.Raycast(at, direction, reach) is not { } near) continue;
            if (Map.Raycast(at, -direction, reach - near.Distance) is not null) return true;
        }
        return false;
    }

    /// <summary>O vão mais próximo, até a distância dada (como <see cref="PlacementContext.MouthNear"/>).</summary>
    public Opening? MouthNear(Vec2 at, double radius)
    {
        Opening? best = null;
        var closest = double.MaxValue;
        foreach (var i in _mouthGrid.Near(at, radius))
        {
            var distance = Map.Openings[i].DistanceTo(at);
            if (distance > radius || distance >= closest) continue;
            closest = distance;
            best = Map.Openings[i];
        }
        return best;
    }

    /// <summary>
    /// Para onde está quem vem: a porta ou o vão mais próximo à vista, até 6 quadrados. Null se não
    /// houver nenhum.
    /// </summary>
    public Vec2? Threat(Vec2 at)
    {
        var targets = _doorGrid.Near(at, 6).Select(i => _doors[i].Middle)
            .Concat(_mouthGrid.Near(at, 6).Select(i => Map.Openings[i].Chord.Middle))
            .Where(p => Vec2.Distance(p, at) is > 0.5 and <= 6)
            .OrderBy(p => Vec2.Distance(p, at))
            .ThenBy(p => p.X)
            .ThenBy(p => p.Y);
        foreach (var target in targets)
            if (Map.Visible(at, target)) return (target - at).Unit;
        return null;
    }

    // ---------- Os outros objetos ----------

    /// <summary>Se há um baú dentro do contorno.</summary>
    public bool ChestInside(IReadOnlyList<Vec2> outline)
    {
        if (outline.Count < 3) return false;
        var bounds = Geo.Bounds(outline);
        return _chestGrid.Query(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom)
            .Any(i => Geo.PointInPolygon(outline, _chests[i]));
    }

    /// <summary>
    /// Até onde vai a ponta que sai de <paramref name="from"/> no rumo dado: até a parede, se ela
    /// estiver a no máximo <paramref name="wallReach"/> (o poste entra nela); até o batente de uma
    /// porta logo à frente; senão, <paramref name="free"/>, parando antes de portas e de objetos.
    /// </summary>
    /// <param name="headOn">Quão de frente a ponta precisa bater para entrar na parede (cosseno).</param>
    public BarrierEnd EndOf(
        Vec2 from, Vec2 direction, double free, double wallReach = WallReach, double headOn = 0.35)
    {
        var d = direction.Unit;
        if (d == default) return new BarrierEnd(from, 0, false);
        // Um poste já na linha da parede, indo para dentro dela, não avança: já está embutido.
        // (Um raio que sai de cima da parede não a enxerga, e iria rocha adentro.)
        if (Map.DistanceToWall(from, 0.02) < 0.02 && !Map.IsFloor(from + d * 0.03))
            return new BarrierEnd(from, 0, true);

        // O batente de uma porta logo à frente: a cerca encosta nele (um portão na cerca).
        (Vec2 Point, double Along)? jamb = null;
        foreach (var i in _doorGrid.Near(from, from + d * JambReach, 0.35))
        {
            foreach (var end in (ReadOnlySpan<Vec2>)[_doors[i].A, _doors[i].B])
            {
                var along = (end - from).Dot(d);
                var off = Math.Abs((end - from).Dot(d.Perp));
                if (along > 0.05 && along <= JambReach && off <= 0.3 && (jamb is null || along < jamb.Value.Along) &&
                    Map.Visible(from, end))
                    jamb = (end, along);
            }
        }
        if (jamb is { } post && !CrossesDoor(from, Vec2.Lerp(from, post.Point, 0.97)))
            return new BarrierEnd(post.Point, Vec2.Distance(from, post.Point), true);
        if (GatePost(from, d) is { } gate) return new BarrierEnd(gate, Vec2.Distance(from, gate), true);

        var reach = free;
        var built = false;
        if (Map.Raycast(from, d, wallReach + 1e-6) is { } hit)
        {
            if (-d.Dot(hit.Inward) >= headOn)
            {
                reach = hit.Distance;
                built = true;
            }
            else if (hit.Distance < free + 0.1) reach = Math.Max(0, hit.Distance - 0.1); // de raspão
        }

        // Nunca passa de uma porta, nem cola nela.
        while (reach > 0.01 && CrossesDoor(from, from + d * (reach + 0.2)))
        {
            reach -= 0.05;
            built = false;
        }
        reach = Math.Max(0, reach);
        if (built && DoorNear(from + d * reach, 0.2) is not null)
        {
            reach = Math.Max(0, reach - 0.25);
            built = false;
        }

        if (!built && reach > 0.01)
        {
            // Uma ponta solta não passa por cima de um baú, de um fosso nem de outra armadilha.
            foreach (var i in _objectGrid.Near(from, from + d * (reach + 0.4), 0.45))
            {
                var along = (_objects[i] - from).Dot(d);
                var off = Math.Abs((_objects[i] - from).Dot(d.Perp));
                if (along > 0.15 && along < reach + 0.4 && off < 0.45)
                    reach = Math.Min(reach, Math.Max(0.15, along - 0.4));
            }
            while (reach > 0.1 && _context.Solids.Count > 0 && InSolid(from + d * reach, 0.05)) reach -= 0.1;
        }
        // Nenhuma ponta atravessa rocha, venha o caso que vier.
        if (reach > 0 && !Map.Visible(from, from + d * reach)) return new BarrierEnd(from, 0, false);
        return new BarrierEnd(from + d * reach, reach, built);
    }

    /// <summary>O poste de portão mais próximo que a ponta pode alcançar; null se não houver.</summary>
    private Vec2? GatePost(Vec2 from, Vec2 direction)
    {
        Vec2? best = null;
        var closest = GateReach;
        foreach (var post in _gatePosts)
        {
            var distance = Vec2.Distance(from, post);
            if (distance > closest || distance < 0.02 ||
                BarrierMath.AngleBetween(post - from, direction) > GateTurn || !Map.Visible(from, post) ||
                CrossesDoor(from, Vec2.Lerp(from, post, 0.97))) continue;
            (best, closest) = (post, distance);
        }
        return best;
    }

    private bool InSolid(Vec2 at, double margin)
    {
        var solids = _context.Solids;
        for (var i = 0; i < solids.Count; i++)
            if (solids[i].Contains(at, margin)) return true;
        return false;
    }
}
