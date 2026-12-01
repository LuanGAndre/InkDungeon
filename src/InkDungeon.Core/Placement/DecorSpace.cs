namespace InkDungeon.Core;

/// <summary>Como um móvel convive com os outros.</summary>
internal enum DecorKind
{
    /// <summary>Não se atravessa: conta no teste de passagem.</summary>
    Solid,

    /// <summary>Passa-se por cima (cadeira, saco de dormir), mas não fica em cima de outro móvel.</summary>
    Passable,

    /// <summary>Rente ao chão (tapete, pedriscos): pode ficar embaixo dos outros.</summary>
    Decal,

    /// <summary>Preso na parede (tocha, estandarte).</summary>
    Mount,

    /// <summary>Teia num canto.</summary>
    Web,
}

/// <summary>Um móvel que se quer pôr.</summary>
internal sealed record DecorSpot(DecorRole Role, Vec2 Center, double Angle)
{
    /// <summary>
    /// As peças do mesmo grupo saem iguais (o par de estátuas, as colunas de bancos): ganham o mesmo
    /// número de arraste.
    /// </summary>
    public int? Match { get; init; }

    /// <summary>Peças do mesmo ajuntamento podem se encostar (barris, cadeiras na mesa).</summary>
    public int Cluster { get; init; }

    /// <summary>Folga mínima das paredes para os soltos; null usa a do tipo.</summary>
    public double? WallClearance { get; init; }

    /// <summary>A peça principal da sala: não conta para o limite de aperto.</summary>
    public bool Essential { get; init; }

    public DecorKind Kind => Role.Anchor switch
    {
        DecorAnchor.CornerWeb => DecorKind.Web,
        DecorAnchor.WallMount => DecorKind.Mount,
        _ => Role.Solid ? DecorKind.Solid : Role.Flat ? DecorKind.Decal : DecorKind.Passable,
    };

    /// <summary>
    /// O giro da caixa de uma peça redonda (barril, mesa redonda), que pode ser pintada em qualquer giro:
    /// o das paredes vizinhas.
    /// </summary>
    public double BoxTurn { get; init; }

    private bool Round => Role.Shape is DecorShape.Round or DecorShape.Fire || Role.Id is "sack";

    /// <summary>A maior pegada que o móvel pode ter (qualquer variação).</summary>
    public OrientedBox Box
    {
        get
        {
            if (Kind == DecorKind.Web) return new OrientedBox(Center, 0.7, 0.7, 0);
            var (w, h) = Role.MaxSize;
            return new OrientedBox(Center, w, h, Round && Role.Anchor == DecorAnchor.Free ? BoxTurn : Angle);
        }
    }
}

/// <summary>Um móvel já aceito.</summary>
internal sealed record DecorPlaced(DecorSpot Spot, OrientedBox Box, DecorKind Kind, DecorRoom? Room);

/// <summary>
/// As regras que valem para todo móvel: nada na frente de portas e entradas, nada junto dos objetos
/// de jogo (nem dentro de um anel de armadilhas), sem se sobrepor, sem sair da sala e sem fechar
/// passagem nenhuma.
/// </summary>
internal sealed class DecorSpace
{
    private const double WalkInflate = 0.38;     // quanto um sólido tira em volta para quem anda
    private const double ItemKeep = 0.85;        // de um baú ou armadilha até a borda do móvel
    private const double StairsKeepSolid = 2.0;  // móvel sólido longe da escada
    private const double ShapeKeep = 0.25;       // folga das pegadas das outras peças
    private const double ClusterKeep = 1.0;      // em volta de anéis de armadilhas e montes de baús
    private const double ClusterLink = 1.6;
    private const int PocketLimit = 14;          // pontos (de 1/16) que podem virar um bolsão fechado
    private const double ItemReach = 1.0;        // até onde se alcança um objeto de jogo

    private readonly DecorAnalysis _a;
    private readonly Buckets<OrientedBox> _zones;
    private readonly Buckets<(Vec2 At, Tile Type)> _points;
    private readonly Buckets<Vec2[]> _shapes;
    private readonly Buckets<Vec2[]> _hulls;
    private readonly Buckets<DecorPlaced> _placed;
    private readonly bool[] _walk;
    private readonly int[] _blocked;
    private readonly Dictionary<int, double> _solidArea = [];
    private readonly Dictionary<int, RoomWalk> _walks = [];
    private int _version; // muda a cada sólido posto ou tirado

    public DecorSpace(DecorAnalysis analysis, MapLayout layout)
    {
        _a = analysis;
        int w = analysis.Width, h = analysis.Height;
        _zones = new Buckets<OrientedBox>(w, h);
        _points = new Buckets<(Vec2, Tile)>(w, h);
        _shapes = new Buckets<Vec2[]>(w, h);
        _hulls = new Buckets<Vec2[]>(w, h);
        _placed = new Buckets<DecorPlaced>(w, h);
        _walk = (bool[])analysis.Eroded.Clone();
        _blocked = new int[_walk.Length];

        DoorZones(layout);
        MouthZones();
        GameItems(layout);
        Clusters();
    }

    public List<DecorPlaced> Placed { get; } = [];

    public IReadOnlyList<bool> Walk => _walk;

    // ---------- Obstáculos fixos ----------

    /// <summary>Na frente das portas (dos dois lados): a largura mais meio quadrado, por 1,5 de fundo.</summary>
    private void DoorZones(MapLayout layout)
    {
        foreach (var door in layout.Pieces.OfType<DoorPiece>())
        {
            var chord = door.Chord;
            var zone = new OrientedBox(chord.Middle, chord.Width + 1.0, 3.2, chord.AngleDeg);
            AddZone(zone);
        }
    }

    private void MouthZones()
    {
        foreach (var room in _a.Rooms)
            foreach (var mouth in room.Mouths)
            {
                var middle = mouth.Center + mouth.Inward * 0.75;
                AddZone(new OrientedBox(middle, mouth.Width + 1.0, 1.55, mouth.Inward.AngleDeg + 90));
            }
    }

    private void AddZone(OrientedBox zone)
    {
        var (min, max) = Bounds(zone);
        _zones.Add(zone, min, max);
    }

    private void GameItems(MapLayout layout)
    {
        foreach (var item in _a.Sketch.Items)
        {
            if (item.Type is Tile.Decor or Tile.Door) continue;
            var at = new Vec2(item.X, item.Y);
            _points.Add((at, item.Type), at, at);
            if (item.Type != Tile.Trap) continue;
            // Armadilhas que não se atravessam bloqueiam o quadrado delas.
            var behavior = item.TrapKind is { } kind ? TrapProfiles.Named(kind)?.Behavior : null;
            if (behavior is TrapBehavior.Pool or TrapBehavior.SpikePit or TrapBehavior.OpenPit or
                TrapBehavior.LadderPit or TrapBehavior.Fence or TrapBehavior.Grate or TrapBehavior.Barricade)
                BlockSquare((int)Math.Floor(at.X), (int)Math.Floor(at.Y));
        }

        // As pegadas das peças como elas aparecem (marcas que crescem, montes de tesouro, cercas).
        foreach (var piece in layout.Pieces)
        {
            if (piece is DoorPiece or DecorPiece) continue;
            foreach (var part in piece.Flat)
                foreach (var contour in part.Contours)
                {
                    if (contour.Count < 3) continue;
                    var polygon = contour.ToArray();
                    _shapes.Add(polygon, Min(polygon), Max(polygon));
                }
            if (piece is FencePiece fence)
                foreach (var (from, to) in fence.Segments)
                    BlockAlong(from, to, 0.3);
            // O lago desenhado é maior que os quadrados dos objetos: ninguém passa por dentro dele.
            if (piece is AreaPiece { Profile.Behavior: TrapBehavior.Pool })
                foreach (var part in piece.Flat)
                    foreach (var contour in part.Contours)
                        if (contour.Count >= 3)
                            BlockPool(contour);
        }

        // Móveis que já estavam no desenho contam como obstáculos.
        foreach (var piece in layout.Pieces.OfType<DecorPiece>())
        {
            if (piece.Definition is not { } role || piece.Buried) continue;
            var spot = new DecorSpot(role, piece.Center, piece.AngleDeg);
            var box = spot.Kind == DecorKind.Web
                ? spot.Box
                : new OrientedBox(piece.Center, piece.Width, piece.Height, piece.AngleDeg);
            Register(new DecorPlaced(spot, box, spot.Kind, _a.RoomAt(piece.Center)));
        }
    }

    /// <summary>Anéis, grades e montes: três ou mais armadilhas (ou baús) juntos guardam o que há dentro.</summary>
    private void Clusters()
    {
        foreach (var type in new[] { Tile.Trap, Tile.Treasure })
        {
            var points = _a.Sketch.Items.Where(i => i.Type == type).Select(i => new Vec2(i.X, i.Y)).ToList();
            var parent = Enumerable.Range(0, points.Count).ToArray();
            int Root(int i)
            {
                while (parent[i] != i) i = parent[i] = parent[parent[i]];
                return i;
            }
            var index = new Buckets<int>(_a.Width, _a.Height);
            for (var i = 0; i < points.Count; i++) index.Add(i, points[i], points[i]);
            var near = new List<int>();
            for (var i = 0; i < points.Count; i++)
            {
                var reach = new Vec2(ClusterLink, ClusterLink);
                index.Query(points[i] - reach, points[i] + reach, near);
                foreach (var j in near)
                    if (j > i && Vec2.Distance(points[i], points[j]) <= ClusterLink && _a.Map.Visible(points[i], points[j]))
                        parent[Root(i)] = Root(j);
            }
            foreach (var group in Enumerable.Range(0, points.Count).GroupBy(Root))
            {
                var members = group.Select(i => points[i]).ToList();
                if (members.Count < 3) continue;
                var hull = Hull(members);
                var grow = new Vec2(ClusterKeep, ClusterKeep);
                _hulls.Add(hull, Min(hull) - grow, Max(hull) + grow);
            }
        }
    }

    private void BlockSquare(int x, int y)
    {
        for (var j = y * DecorAnalysis.S; j < (y + 1) * DecorAnalysis.S; j++)
            for (var i = x * DecorAnalysis.S; i < (x + 1) * DecorAnalysis.S; i++)
                if (i >= 0 && j >= 0 && i < _a.Cols && j < _a.Rows) _walk[j * _a.Cols + i] = false;
    }

    /// <summary>Quanto em volta de um lago ainda não é passagem.</summary>
    private const double PoolMargin = 0.2;

    private void BlockPool(IReadOnlyList<Vec2> contour)
    {
        var grow = new Vec2(PoolMargin, PoolMargin);
        ForSamples(Min(contour) - grow, Max(contour) + grow, p =>
        {
            if (!_walk[p]) return;
            var at = _a.PointOf(p);
            if (Geo.PointInPolygon(contour, at)) _walk[p] = false;
            else
                for (var i = 0; i < contour.Count && _walk[p]; i++)
                    if (Geo.DistanceToSegment(at, contour[i], contour[(i + 1) % contour.Count]) <= PoolMargin)
                        _walk[p] = false;
        });
    }

    private void BlockAlong(Vec2 a, Vec2 b, double reach)
    {
        var grow = new Vec2(reach, reach);
        ForSamples(Min([a, b]) - grow, Max([a, b]) + grow, p =>
        {
            if (Geo.DistanceToSegment(_a.PointOf(p), a, b) <= reach) _walk[p] = false;
        });
    }

    private void ForSamples(Vec2 min, Vec2 max, Action<int> visit)
    {
        const int S = DecorAnalysis.S;
        var i0 = Math.Max(0, (int)Math.Floor(min.X * S));
        var i1 = Math.Min(_a.Cols - 1, (int)Math.Ceiling(max.X * S));
        var j0 = Math.Max(0, (int)Math.Floor(min.Y * S));
        var j1 = Math.Min(_a.Rows - 1, (int)Math.Ceiling(max.Y * S));
        for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
                visit(j * _a.Cols + i);
    }

    // ---------- Cabe? ----------

    /// <summary>
    /// Se o móvel pode ficar ali, junto com os outros do mesmo conjunto (<paramref name="together"/>,
    /// que ainda não foram postos). Não olha a passagem: ver <see cref="StaysOpen"/>.
    /// </summary>
    /// <summary>O canal de água das salas que têm um (pelo número da sala): ali não se põe nada no chão.</summary>
    public Dictionary<int, SkiaSharp.SKPath> Water { get; } = [];

    private bool InWater(OrientedBox box, int room)
    {
        if (!Water.TryGetValue(room, out var water)) return false;
        Vec2 along = box.Along * (box.Width / 2), across = box.Across * (box.Height / 2);
        Vec2[] spots =
        [
            box.Center, box.Center + along + across, box.Center + along - across,
            box.Center - along + across, box.Center - along - across,
        ];
        return spots.Any(p => water.Contains((float)p.X, (float)p.Y));
    }

    public bool Fits(DecorSpot spot, DecorRoom? room, IReadOnlyList<DecorSpot>? together = null)
    {
        var kind = spot.Kind;
        var box = spot.Box;
        if (!Inside(spot, kind, box, room)) return false;
        if (room is not null && kind is not (DecorKind.Mount or DecorKind.Web) && InWater(box, room.Id)) return false;
        var (min, max) = Bounds(box);
        var reach = new Vec2(StairsKeepSolid, StairsKeepSolid);

        // Portas e entradas livres (só o que é rente ao chão, as luzes e as teias ficam ali).
        if (kind is DecorKind.Solid or DecorKind.Passable)
        {
            var zones = new List<OrientedBox>();
            _zones.Query(min, max, zones);
            if (zones.Any(z => z.Overlaps(box))) return false;
        }

        var points = new List<(Vec2 At, Tile Type)>();
        _points.Query(min - reach, max + reach, points);
        foreach (var (at, type) in points)
        {
            var distance = DistanceTo(box, at);
            var stairs = type is Tile.Entrance or Tile.Exit;
            var keep = (kind, stairs) switch
            {
                (DecorKind.Solid, true) => StairsKeepSolid - 0.45,
                (_, true) => 1.0,
                (DecorKind.Mount, _) => 0.72,
                (DecorKind.Web, _) => 0.6,
                (DecorKind.Decal, _) => 0.65,
                _ => ItemKeep,
            };
            if (distance < keep) return false;
        }

        if (kind is not (DecorKind.Mount or DecorKind.Web))
        {
            var keep = kind == DecorKind.Decal ? 0.05 : ShapeKeep;
            var shapes = new List<Vec2[]>();
            var grow = new Vec2(keep, keep);
            _shapes.Query(min - grow, max + grow, shapes);
            if (shapes.Any(s => Touches(box, s, keep))) return false;

            var hulls = new List<Vec2[]>();
            _hulls.Query(min, max, hulls);
            if (hulls.Any(h => Touches(box, h, ClusterKeep))) return false;
        }

        var others = new List<DecorPlaced>();
        var pad = new Vec2(1.2, 1.2);
        _placed.Query(min - pad, max + pad, others);
        foreach (var other in others)
            if (!Compatible(spot, kind, box, other.Spot, other.Kind, other.Box)) return false;
        if (together is not null)
            foreach (var other in together)
                if (!ReferenceEquals(other, spot) && !Compatible(spot, kind, box, other, other.Kind, other.Box))
                    return false;
        return true;
    }

    /// <summary>Dentro do chão (com a folga das paredes de cada tipo) e dentro da sala certa.</summary>
    private bool Inside(DecorSpot spot, DecorKind kind, OrientedBox box, DecorRoom? room)
    {
        var map = _a.Map;
        var owner = room?.Id ?? DecorAnalysis.Hall;
        if (_a.OwnerAt(spot.Center) != owner && kind is not DecorKind.Web) return false;
        switch (spot.Role.Anchor)
        {
            case DecorAnchor.CornerWeb:
                return map.IsFloor(spot.Center);
            case DecorAnchor.WallMount:
                if (!map.RectOnFloor(box.Center, box.Width, box.Height - 0.05, box.AngleDeg)) return false;
                break;
            case DecorAnchor.Wall:
                // Os lados ficam fora da faixa das paredes vizinhas; o que entra na parede das costas
                // não conta.
                var sunk = spot.Role.Overlap + 0.02;
                var front = Vec2.FromAngle(box.AngleDeg + 90);
                if (!map.RectOnFloor(box.Center + front * (sunk / 2), box.Width + 0.24, box.Height - sunk, box.AngleDeg))
                    return false;
                break;
            default:
                if (kind == DecorKind.Decal)
                {
                    // Um tapete cabe inteiro, longe da faixa das paredes: não passa por baixo de um pilar.
                    // As outras marcas podem chegar até a beirada.
                    var rug = spot.Role.Shape == DecorShape.Rug;
                    var share = rug ? 1 : 0.55;
                    if (!map.RectOnFloor(
                            box.Center, box.Width * share, box.Height * share, box.AngleDeg, rug ? 0.18 : 0))
                        return false;
                }
                else if (!map.RectOnFloor(
                             box.Center, box.Width, box.Height, box.AngleDeg, spot.WallClearance ?? 0.2))
                    return false;
                break;
        }

        if (kind is DecorKind.Decal or DecorKind.Mount) return true;
        // Não vaza para o corredor nem para a sala vizinha.
        var inner = box with { Width = box.Width * 0.8, Height = box.Height * 0.8 };
        return inner.Corners().All(c => _a.OwnerAt(c) is var o && (o == owner || o == DecorAnalysis.Rock));
    }

    private static bool Compatible(
        DecorSpot a, DecorKind ka, OrientedBox boxA, DecorSpot b, DecorKind kb, OrientedBox boxB)
    {
        var cluster = a.Cluster != 0 && a.Cluster == b.Cluster;
        double gap;
        switch (ka, kb)
        {
            case (DecorKind.Web, DecorKind.Web):
                return Vec2.Distance(a.Center, b.Center) >= 1.3;
            case (DecorKind.Web, DecorKind.Mount) or (DecorKind.Mount, DecorKind.Web):
                gap = 0.15;
                break;
            case (DecorKind.Web, _) or (_, DecorKind.Web):
                return true;
            case (DecorKind.Decal, DecorKind.Decal):
                gap = 0;
                break;
            case (DecorKind.Decal, _) or (_, DecorKind.Decal):
                // Um tapete passa por baixo de uma cama ou de uma mesa, mas não de um armário.
                if (!(a.Role.Shape == DecorShape.Rug && b.Role.Id == "wardrobe" ||
                      b.Role.Shape == DecorShape.Rug && a.Role.Id == "wardrobe"))
                    return true;
                gap = 0;
                break;
            case (DecorKind.Mount, DecorKind.Mount):
                gap = 0.25;
                break;
            case (DecorKind.Mount, _) or (_, DecorKind.Mount):
                gap = 0.04;
                break;
            case (DecorKind.Solid, DecorKind.Solid):
                gap = 0.14;
                break;
            default:
                gap = 0.05;
                break;
        }
        if (cluster) gap = a.Kind == DecorKind.Passable || b.Kind == DecorKind.Passable ? -0.28 : -0.2;
        return !boxA.Overlaps(boxB, gap);
    }

    // ---------- Passagem ----------

    /// <summary>
    /// Com os móveis sólidos novos, tudo o que se alcançava continua se alcançando: a beirada de fora
    /// do colar da sala, cada entrada e cada objeto de jogo, sem criar bolsões fechados.
    /// </summary>
    public bool StaysOpen(DecorRoom room, IReadOnlyList<DecorSpot> adding)
    {
        var solids = adding.Where(s => s.Kind == DecorKind.Solid).ToList();
        if (solids.Count == 0) return true;
        var walk = WalkOf(room);
        var extra = new List<int>();
        foreach (var spot in solids)
            extra.AddRange(BlockedBy(spot.Box));
        if (walk.Current is null || walk.CurrentVersion != _version)
        {
            walk.Current = walk.Label(p => _walk[p] && _blocked[p] == 0);
            walk.CurrentVersion = _version;
        }
        var before = walk.Current;
        foreach (var p in extra) _blocked[p]++;
        var after = walk.Label(p => _walk[p] && _blocked[p] == 0);
        foreach (var p in extra) _blocked[p]--;

        // A beirada de fora: cada ponto dela que estava ligado a outro continua ligado a ele (é o que
        // garante que nenhum caminho do mapa se fecha).
        var kept = new Dictionary<int, int>();
        foreach (var point in walk.Edge)
        {
            var was = before.At(point);
            if (was == 0) continue;
            var now = after.At(point);
            if (now == 0 || (kept.TryGetValue(was, out var expected) && expected != now)) return false;
            kept[was] = now;
        }

        // Entradas e objetos: continuam alcançáveis, do mesmo lado de fora (ou, numa sala sem saída
        // para fora, juntos uns dos outros).
        var together = new Dictionary<int, HashSet<int>>();
        foreach (var target in walk.Targets)
        {
            var was = before.Of(target);
            if (was.Count == 0) continue;
            var now = after.Of(target);
            if (now.Count == 0) return false;
            foreach (var label in was)
            {
                if (kept.TryGetValue(label, out var outside))
                {
                    if (!now.Contains(outside)) return false;
                    continue;
                }
                if (!together.TryGetValue(label, out var common)) together[label] = new HashSet<int>(now);
                else common.IntersectWith(now);
                if (together[label].Count == 0) return false;
            }
        }

        // O limite vale para a soma de todos os móveis, não para cada um: bolsões pequenos se acumulam.
        return after.Pocket(walk) <= walk.Pristine + PocketLimit;
    }

    private IEnumerable<int> BlockedBy(OrientedBox box)
    {
        var (min, max) = Bounds(box);
        var grow = new Vec2(WalkInflate, WalkInflate);
        var found = new List<int>();
        ForSamples(min - grow, max + grow, p =>
        {
            if (DistanceTo(box, _a.PointOf(p)) < WalkInflate) found.Add(p);
        });
        return found;
    }

    /// <summary>De quantos pontos (quartos de quadrado) é o colar de chão em volta de cada sala.</summary>
    private const int Collar = 6;

    /// <summary>
    /// A sala com um colar de chão de fora em volta. Todo caminho que passa por perto de um móvel novo
    /// entra e sai pela beirada de fora do colar: se tudo o que se ligava ali continua ligado, nada se
    /// fecha no mapa inteiro.
    /// </summary>
    private RoomWalk WalkOf(DecorRoom room)
    {
        if (_walks.TryGetValue(room.Id, out var walk)) return walk;
        var ring = new Dictionary<int, int>();
        var frontier = room.Samples;
        for (var step = 1; step <= Collar; step++)
        {
            var next = new List<int>();
            foreach (var p in frontier)
                foreach (var q in _a.Neighbors4(p))
                {
                    if (_a.Owner[q] == room.Id || _a.Owner[q] == DecorAnalysis.Rock || !ring.TryAdd(q, step)) continue;
                    next.Add(q);
                }
            frontier = next;
        }
        var cells = new List<int>(room.Samples);
        cells.AddRange(ring.Keys.Order());
        var inside = new HashSet<int>(cells);
        var edge = ring.Keys.Where(p => _walk[p] &&
            _a.Neighbors4(p).Any(q => _a.Owner[q] != DecorAnalysis.Rock && !inside.Contains(q)))
            .Order()
            .ToList();

        // Cada entrada, mesmo as que não saem do colar (um corredor curto sem saída).
        var targets = new List<List<int>>();
        foreach (var mouth in room.Mouths)
        {
            var group = new HashSet<int>(mouth.Samples);
            foreach (var p in mouth.Samples)
                foreach (var q in _a.Neighbors4(p))
                    if (inside.Contains(q) && _a.Owner[q] != room.Id) group.Add(q);
            targets.Add(group.Order().ToList());
        }

        var exits = targets.Count;
        foreach (var item in room.Items.Where(i => i.Type is not (Tile.Door or Tile.Decor)))
        {
            var at = new Vec2(item.X, item.Y);
            var near = new List<int>();
            // De um quadrado encostado se abre o baú (a conferência final aceita um pouco mais longe).
            ForSamples(at - new Vec2(ItemReach, ItemReach), at + new Vec2(ItemReach, ItemReach), p =>
            {
                if (_a.Owner[p] == room.Id && Vec2.Distance(_a.PointOf(p), at) <= ItemReach) near.Add(p);
            });
            targets.Add(near);
        }
        walk = _walks[room.Id] = new RoomWalk(_a, cells, targets, edge) { Exits = exits };
        // O que já era bolsão antes dos móveis novos (a medida contra a qual se conta).
        walk.Pristine = walk.Label(p => _walk[p]).Pocket(walk);
        return walk;
    }

    /// <summary>Os pontos de uma sala (e das saídas dela) e o que precisa continuar ligado.</summary>
    private sealed class RoomWalk
    {
        private readonly List<int> _cells;
        private readonly Dictionary<int, int> _index;
        private readonly int[] _neighbours; // 4 por ponto; -1 = fora

        public RoomWalk(DecorAnalysis a, List<int> cells, List<List<int>> targets, List<int> edge)
        {
            _cells = cells;
            Targets = targets;
            _index = new Dictionary<int, int>(cells.Count);
            for (var i = 0; i < cells.Count; i++) _index[cells[i]] = i;
            Edge = edge.Select(p => _index[p]).ToArray();
            _neighbours = new int[cells.Count * 4];
            Array.Fill(_neighbours, -1);
            for (var i = 0; i < cells.Count; i++)
            {
                var k = 0;
                foreach (var q in a.Neighbors4(cells[i]))
                    if (_index.TryGetValue(q, out var n))
                        _neighbours[i * 4 + k++] = n;
            }
        }

        public List<List<int>> Targets { get; }

        /// <summary>Os pontos andáveis da beirada de fora do colar (posições na lista da sala).</summary>
        public int[] Edge { get; }

        public Labels? Current { get; set; }
        public int CurrentVersion { get; set; }

        /// <summary>O tamanho dos bolsões antes dos móveis, em pontos.</summary>
        public int Pristine { get; set; }

        /// <summary>Quantos dos primeiros alvos são saídas (a beirada do colar e as entradas).</summary>
        public int Exits { get; set; }

        public Labels Label(Func<int, bool> pass)
        {
            var open = new bool[_cells.Count];
            for (var i = 0; i < _cells.Count; i++) open[i] = pass(_cells[i]);
            var labels = new int[_cells.Count];
            var count = 0;
            var stack = new int[_cells.Count];
            var sizes = new List<int> { 0 };
            for (var i = 0; i < _cells.Count; i++)
            {
                if (labels[i] != 0 || !open[i]) continue;
                labels[i] = ++count;
                var size = 0;
                var top = 0;
                stack[top++] = i;
                while (top > 0)
                {
                    var k = stack[--top];
                    size++;
                    for (var e = k * 4; e < k * 4 + 4; e++)
                    {
                        var n = _neighbours[e];
                        if (n < 0) break;
                        if (labels[n] != 0 || !open[n]) continue;
                        labels[n] = count;
                        stack[top++] = n;
                    }
                }
                sizes.Add(size);
            }
            return new Labels(this, labels, sizes);
        }

        public sealed class Labels(RoomWalk walk, int[] labels, List<int> sizes)
        {
            /// <summary>O pedaço de um ponto da sala (pela posição na lista); 0 = não se anda ali.</summary>
            public int At(int index) => labels[index];

            public HashSet<int> Of(List<int> samples)
            {
                var set = new HashSet<int>();
                foreach (var p in samples)
                    if (walk._index.TryGetValue(p, out var i) && labels[i] != 0) set.Add(labels[i]);
                return set;
            }

            /// <summary>
            /// Chão andável que não liga com nenhuma saída da sala (sem saídas: fora do maior pedaço).
            /// Um objeto de jogo dentro do bolsão não o torna útil: não se chega até ele.
            /// </summary>
            public int Pocket(RoomWalk owner)
            {
                var useful = new HashSet<int>();
                foreach (var point in owner.Edge)
                    if (labels[point] != 0) useful.Add(labels[point]);
                foreach (var target in owner.Targets.Take(owner.Exits)) useful.UnionWith(Of(target));
                if (useful.Count == 0 && sizes.Count > 1)
                    useful.Add(Enumerable.Range(1, sizes.Count - 1).MaxBy(k => sizes[k]));
                var pocket = 0;
                for (var k = 1; k < sizes.Count; k++)
                    if (!useful.Contains(k)) pocket += sizes[k];
                return pocket;
            }
        }
    }

    // ---------- Pôr e tirar ----------

    public double SolidArea(DecorRoom room) => _solidArea.GetValueOrDefault(room.Id);

    public DecorPlaced Commit(DecorSpot spot, DecorRoom? room)
    {
        var placed = new DecorPlaced(spot, spot.Box, spot.Kind, room);
        Register(placed);
        Placed.Add(placed);
        return placed;
    }

    private void Register(DecorPlaced placed)
    {
        var (min, max) = Bounds(placed.Box);
        _placed.Add(placed, min, max);
        if (placed.Kind != DecorKind.Solid) return;
        foreach (var p in BlockedBy(placed.Box)) _blocked[p]++;
        _version++;
        if (placed.Room is { } room)
            _solidArea[room.Id] = _solidArea.GetValueOrDefault(room.Id) + placed.Box.Width * placed.Box.Height;
    }

    /// <summary>Tira um móvel já posto (a rede de segurança, se algum caminho se fechar).</summary>
    public void Remove(DecorPlaced placed)
    {
        if (!Placed.Remove(placed)) return;
        _placed.Remove(placed);
        if (placed.Kind != DecorKind.Solid) return;
        foreach (var p in BlockedBy(placed.Box)) _blocked[p]--;
        _version++;
        if (placed.Room is { } room) _solidArea[room.Id] -= placed.Box.Width * placed.Box.Height;
    }

    /// <summary>Se dá para andar por um ponto depois de tudo posto.</summary>
    public bool Open(int p) => _walk[p] && _blocked[p] == 0;

    // ---------- Geometria ----------

    public static double DistanceTo(OrientedBox box, Vec2 point)
    {
        var d = point - box.Center;
        var x = Math.Max(0, Math.Abs(d.Dot(box.Along)) - box.Width / 2);
        var y = Math.Max(0, Math.Abs(d.Dot(box.Across)) - box.Height / 2);
        return Math.Sqrt(x * x + y * y);
    }

    /// <summary>Se o retângulo chega a menos de <paramref name="keep"/> do polígono.</summary>
    private static bool Touches(OrientedBox box, Vec2[] polygon, double keep)
    {
        var corners = box.Corners();
        if (corners.Any(c => Geo.PointInPolygon(polygon, c)) || Geo.PointInPolygon(polygon, box.Center)) return true;
        if (polygon.Any(v => DistanceTo(box, v) < Math.Max(keep, 1e-9))) return true;
        for (var i = 0; i < polygon.Length; i++)
        {
            Vec2 a = polygon[i], b = polygon[(i + 1) % polygon.Length];
            foreach (var c in corners)
                if (Geo.DistanceToSegment(c, a, b) < keep) return true;
            for (var k = 0; k < 4; k++)
                if (Geo.SegmentsCross(a, b, corners[k], corners[(k + 1) % 4])) return true;
        }
        return false;
    }

    private static Vec2[] Hull(List<Vec2> points)
    {
        var sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (sorted.Count < 3) return [.. sorted, .. sorted];
        var hull = new List<Vec2>();
        for (var pass = 0; pass < 2; pass++)
        {
            var start = hull.Count;
            foreach (var p in pass == 0 ? sorted : Enumerable.Reverse(sorted))
            {
                while (hull.Count >= start + 2 && (hull[^1] - hull[^2]).Cross(p - hull[^2]) <= 0) hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        return hull.Count >= 3 ? [.. hull] : [.. sorted];
    }

    private static (Vec2 Min, Vec2 Max) Bounds(OrientedBox box)
    {
        var corners = box.Corners();
        return (Min(corners), Max(corners));
    }

    private static Vec2 Min(IReadOnlyList<Vec2> points) => new(points.Min(p => p.X), points.Min(p => p.Y));
    private static Vec2 Max(IReadOnlyList<Vec2> points) => new(points.Max(p => p.X), points.Max(p => p.Y));

    /// <summary>Uma grade de 4 x 4 quadrados para achar vizinhos sem olhar tudo.</summary>
    private sealed class Buckets<T>(int width, int height)
    {
        private const int Size = 4;
        private readonly int _cols = width / Size + 2;
        private readonly int _rows = height / Size + 2;
        private readonly List<T>?[] _cells = new List<T>?[(width / Size + 2) * (height / Size + 2)];

        public void Add(T item, Vec2 min, Vec2 max)
        {
            var (i0, j0, i1, j1) = Range(min, max);
            for (var j = j0; j <= j1; j++)
                for (var i = i0; i <= i1; i++)
                    (_cells[j * _cols + i] ??= []).Add(item);
        }

        public void Remove(T item)
        {
            foreach (var cell in _cells) cell?.Remove(item);
        }

        /// <summary>Quem toca a área; pode repetir quem está em mais de um quadrado da grade.</summary>
        public void Query(Vec2 min, Vec2 max, List<T> result)
        {
            result.Clear();
            var (i0, j0, i1, j1) = Range(min, max);
            for (var j = j0; j <= j1; j++)
                for (var i = i0; i <= i1; i++)
                    if (_cells[j * _cols + i] is { } cell) result.AddRange(cell);
        }

        private (int, int, int, int) Range(Vec2 min, Vec2 max) =>
        (
            Math.Clamp((int)Math.Floor(min.X / Size), 0, _cols - 1),
            Math.Clamp((int)Math.Floor(min.Y / Size), 0, _rows - 1),
            Math.Clamp((int)Math.Floor(max.X / Size), 0, _cols - 1),
            Math.Clamp((int)Math.Floor(max.Y / Size), 0, _rows - 1)
        );
    }
}
