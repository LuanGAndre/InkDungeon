namespace DungeonPainter.Core.Generation;

/// <summary>Como uma armadilha se comporta, para o gerador saber onde ela faz sentido.</summary>
internal enum TrapRole { Fence, Blade, Crossbow, Pool, Cloud, Web, Scatter, Mark, Single }

/// <summary>Entrada e saída, portas, baús, armadilhas e móveis, iguais para todos os formatos.</summary>
internal sealed class Dressing
{
    private readonly SketchGeneratorOptions _o;
    private readonly Layout _layout;
    private readonly Floorplan _plan;
    private readonly int _seed;
    private readonly int _attempt;

    private readonly List<SketchItem> _items = [];
    private int _strokes;                          // o último número de arraste usado (grades e jaulas)
    private readonly HashSet<int> _taken = [];     // quadrados com objeto ou móvel
    private readonly HashSet<int> _blocked = [];   // quadrados que não se atravessa
    private readonly HashSet<int> _reserved = [];  // na frente de portas e entradas
    private readonly HashSet<int> _nearDoor = [];
    private readonly HashSet<int> _important = []; // entrada, saída, baús: precisam continuar alcançáveis
    private readonly HashSet<int> _guarded = [];
    private readonly HashSet<int> _guards = [];   // salas de guarda, no caminho até a saída
    private readonly Dictionary<string, int> _used = [];
    private readonly Dictionary<int, List<int>> _chestRooms = [];
    private readonly List<(Vec2 At, int Room, double Angle)> _doors = [];

    private int _entranceRoom = -1;
    private int _exitRoom = -1;
    private int _entranceCell = -1;
    private int _exitCell = -1;
    private int[] _depth = [];
    private readonly FloorMap _walls;

    private const double MountReach = 1.3; // quadrado mais longe que isto de uma parede não serve para besta

    public Dressing(SketchGeneratorOptions o, Layout layout, Floorplan plan, FloorMap walls, int seed, int attempt)
    {
        _o = o;
        _layout = layout;
        _plan = plan;
        _walls = walls;
        _seed = seed;
        _attempt = attempt;
    }

    /// <summary>Se dá para encostar na parede a partir deste quadrado (besta, escada).</summary>
    private bool Mountable(int c) =>
        _walls.DistanceToWall(_plan.Center(c), MountReach + 1) <= MountReach && Mount(_plan.Center(c)) is not null;

    /// <summary>
    /// Bestas e escadas encostam na parede de verdade, a meio quadrado dela. Nas cavernas e nas
    /// curvas o contorno passa por dentro dos quadrados vizinhos, então o centro do quadrado não basta.
    /// </summary>
    private Vec2? Mount(Vec2 p)
    {
        if (_walls.NearestWall(p, MountReach + 0.5) is not { } hit) return null;
        // Num canto agudo (cavernas), 0,5 de uma parede pode ser dentro de outra: procura ali perto um
        // lugar com folga de todas as paredes, em que o grupo consiga pisar.
        if (_walls.MoveOntoFloor(hit.Point + hit.Inward * 0.5, 0.48, 0.6) is not { } at ||
            Vec2.Distance(at, p) > 1.2 || _walls.DistanceToWall(at, 1) > 0.72 || _plan.At(at) < 0 ||
            !_plan.Eroded[_plan.SubAt(at)] || _items.Any(i => Vec2.Distance(new Vec2(i.X, i.Y), at) < 0.6))
            return null;
        return at;
    }

    public IReadOnlyList<SketchItem> Items => _items;
    public IReadOnlySet<int> Guarded => _guarded;
    public int EntranceRoom => _entranceRoom;
    public int ExitRoom => _exitRoom;

    private GenRng Rng(string step) => GenRng.Stream(_seed, step, _attempt);

    private IEnumerable<GenRoom> RealRooms =>
        _layout.Rooms.Where(r => !r.IsJunction && !r.Outdoor && _plan.Cells[r.Id].Count >= 4);

    public bool Run()
    {
        Reserve();
        if (!EntranceAndExit(Rng("entrada"))) return false;
        if (_o.Doors) PlaceDoors(Rng("portas"));
        Treasure(Rng("tesouro"));
        if (_o.TrapKinds.Count > 0)
        {
            RoomTraps(Rng("armadilhas-salas"));
            CorridorTraps(Rng("armadilhas-corredores"));
        }
        return true;
    }

    /// <summary>A frente de cada entrada de sala fica livre.</summary>
    private void Reserve()
    {
        foreach (var mouths in _plan.Mouths)
            foreach (var m in mouths)
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        int x = _plan.X(m) + dx, y = _plan.Y(m) + dy;
                        if (x >= 0 && y >= 0 && x < _plan.W && y < _plan.H) _reserved.Add(y * _plan.W + x);
                    }
    }

    private bool Free(int c, bool allowReserved = false) =>
        c >= 0 && _plan.Full(c) && !_taken.Contains(c) && (allowReserved || !_reserved.Contains(c)) &&
        !_nearDoor.Contains(c);

    /// <summary>Quadrados com o centro a menos de 1,3 de uma porta: nada vai neles.</summary>
    private void KeepClearOfDoor(Vec2 at)
    {
        for (var y = (int)at.Y - 2; y <= (int)at.Y + 2; y++)
            for (var x = (int)at.X - 2; x <= (int)at.X + 2; x++)
                if (x >= 0 && y >= 0 && x < _plan.W && y < _plan.H &&
                    Vec2.Distance(at, new Vec2(x + 0.5, y + 0.5)) < 1.3)
                    _nearDoor.Add(y * _plan.W + x);
    }

    private void AddItem(SketchItem item)
    {
        _items.Add(item);
        var c = _plan.At(new Vec2(item.X, item.Y));
        if (c >= 0) _taken.Add(c);
    }

    // ---------- Entrada e saída ----------

    private bool EntranceAndExit(GenRng rng)
    {
        var candidates = RealRooms.ToList();
        if (candidates.Count == 0) candidates = _layout.Rooms.Where(r => _plan.Cells[r.Id].Count > 0).ToList();
        if (candidates.Count == 0) return false;

        int Farthest(int[] distances) => candidates
            .Where(r => distances[r.Id] != int.MaxValue)
            .OrderByDescending(r => distances[r.Id]).ThenBy(r => r.Id).Select(r => r.Id).FirstOrDefault(candidates[0].Id);

        double ToBorder(int room)
        {
            var c = _plan.Center(_plan.Anchor(room));
            return Math.Min(Math.Min(c.X, _plan.W - c.X), Math.Min(c.Y, _plan.H - c.Y));
        }

        if (_layout.EntranceRoom is { } hinted && _plan.Cells[hinted].Count > 0) _entranceRoom = hinted;
        else
        {
            // Dois saltos: a sala mais longe de uma qualquer, e a mais longe dela.
            var first = candidates[rng.Next(candidates.Count)].Id;
            var a = Farthest(_plan.RoomDistances(_plan.Anchor(first), null, false));
            var b = Farthest(_plan.RoomDistances(_plan.Anchor(a), null, false));
            _entranceRoom = ToBorder(a) <= ToBorder(b) ? a : b;
        }

        _entranceCell = StairsCell(_entranceRoom, towardsBack: false, -1);
        if (_entranceCell < 0) return false;

        // As distâncias partem da escada: num salão comprido, o meio dele pode enganar.
        var fromEntrance = _plan.RoomDistances(_entranceCell, null, false);
        _exitRoom = _layout.ExitRoom is { } exit && _plan.Cells[exit].Count > 0 ? exit : Farthest(fromEntrance);
        var longest = Math.Max(1, candidates.Max(r => fromEntrance[r.Id] == int.MaxValue ? 0 : fromEntrance[r.Id]));
        _depth = _layout.Rooms.Select(r => fromEntrance[r.Id] == int.MaxValue ? 0 : fromEntrance[r.Id] * 100 / longest)
            .ToArray();

        // Numa casa, o alçapão de saída não fica num quarto: o quarto escolhido vira um depósito.
        if (_layout.Style == LayoutStyle.Building && _layout.Rooms[_exitRoom].Role == RoomRole.Bedroom)
            _layout.Rooms[_exitRoom].Role = RoomRole.Storage;

        _exitCell = StairsCell(_exitRoom, towardsBack: true, _entranceCell);
        if (_exitCell >= 0) MarkGuards(fromEntrance);
        if (_exitCell < 0) return false;

        AddItem(Stairs(Tile.Entrance, _entranceCell));
        AddItem(Stairs(Tile.Exit, _exitCell));
        // A escada pode ter andado até a parede: o quadrado de onde saiu continua ocupado.
        _taken.Add(_entranceCell);
        _taken.Add(_exitCell);
        _important.Add(_entranceCell);
        _important.Add(_exitCell);
        foreach (var c in new[] { _entranceCell, _exitCell })
            foreach (var n in _plan.Neighbors(c)) _reserved.Add(n);
        return true;
    }

    /// <summary>As salas da segunda metade do caminho até a saída: é onde a guarda espera o grupo.</summary>
    private void MarkGuards(int[] fromEntrance)
    {
        var fromExit = _plan.RoomDistances(_exitCell, null, false);
        var total = _plan.Grid.Distances(_plan.SubOf(_entranceCell), _plan.Grid.Set)[_plan.SubOf(_exitCell)];
        foreach (var room in RealRooms
                     .Where(r => r.Id != _entranceRoom && r.Id != _exitRoom && _depth[r.Id] >= 45 &&
                                 fromEntrance[r.Id] != int.MaxValue && fromExit[r.Id] != int.MaxValue &&
                                 fromEntrance[r.Id] + (long)fromExit[r.Id] <= total)
                     .OrderByDescending(r => _depth[r.Id]).ThenBy(r => r.Id)
                     .Take(Math.Max(1, RealRooms.Count() / 4)))
            _guards.Add(room.Id);
    }

    private SketchItem Stairs(Tile type, int cell)
    {
        var at = Mount(_plan.Center(cell)) ?? _plan.Center(cell);
        return new SketchItem(type, GenGeometry.Round3(at.X), GenGeometry.Round3(at.Y));
    }

    /// <summary>Um quadrado encostado numa parede, centrado nela e longe das entradas da sala.</summary>
    private int StairsCell(int room, bool towardsBack, int avoid)
    {
        var cells = _plan.Cells[room];
        if (cells.Count == 0) return -1;
        var mouths = _plan.Mouths[room];
        var bounds = _layout.Rooms[room].Bounds;
        // Num salão-corredor, a escada só serve encostada na parede de uma das duas pontas: no meio ela
        // fica solta no caminho.
        var corridor = _layout.Rooms[room].IsJunction && _layout.Rooms[room].Shape == "corredor";
        var alongX = bounds.W >= bounds.H;
        Vec2? EndNormal(int c) =>
            alongX
                ? _plan.X(c) == bounds.X0 ? new Vec2(1, 0) : _plan.X(c) == bounds.X1 - 1 ? new Vec2(-1, 0) : null
                : _plan.Y(c) == bounds.Y0 ? new Vec2(0, 1) : _plan.Y(c) == bounds.Y1 - 1 ? new Vec2(0, -1) : null;

        // Só quadrados em que a escada encosta numa parede; sem nenhum, qualquer um serve.
        var usable = cells.Where(c => c != avoid && Mountable(c) && !mouths.Contains(c)).ToList();
        var atEnds = false;
        if (corridor)
        {
            bool AtEnd(int c) => c != avoid && Mountable(c) && EndNormal(c) is { } e &&
                                 _plan.BackedByRock(_plan.X(c) - (int)e.X, _plan.Y(c) - (int)e.Y);
            // Um vão na parede do lado, junto da ponta, pesa menos que a escada solta no meio.
            var ends = cells.Where(AtEnd).ToList();
            if (ends.Count > 0) (usable, atEnds) = (ends, true);
        }

        var best = -1;
        var bestScore = double.MinValue;
        foreach (var c in usable.Count > 0 ? usable : cells)
        {
            if (c == avoid) continue;
            var p = _plan.Center(c);
            var normal = atEnds ? EndNormal(c) : _plan.WallNormal(c);
            var away = mouths.Count == 0 ? 8 : mouths.Min(m => Vec2.Distance(_plan.Center(m), p));
            // Em cima de uma entrada da sala, não; só perto dela pesa pouco (o fim de um salão estreito).
            var score = Math.Min(away, 6) * 1.0 + (mouths.Contains(c) ? -8 : _reserved.Contains(c) ? -2 : 0);
            // Nunca em cima de um vão (a porta vem depois e ficaria debaixo da escada).
            if (_layout.Doorways.Any(d => Vec2.Distance(d.At, p) < 1.2)) score -= 12;
            if (normal is { } n && _plan.BackedByRock(_plan.X(c) - (int)n.X, _plan.Y(c) - (int)n.Y))
            {
                score += 5;
                // Centrado na parede em que encosta.
                var lateral = Math.Abs(n.X) > 0 ? Math.Abs(p.Y - bounds.Cy) : Math.Abs(p.X - bounds.Cx);
                score -= lateral * 0.7;
                var outward = n * -1;
                if (_layout.Axis is { } axis)
                {
                    var dot = outward.X * axis.X + outward.Y * axis.Y;
                    score += (towardsBack ? dot : -dot) * 6;
                }
                else
                {
                    // De preferência a parede voltada para a borda do mapa.
                    var edge = outward.X < 0 ? p.X : outward.X > 0 ? _plan.W - p.X : outward.Y < 0 ? p.Y : _plan.H - p.Y;
                    score -= edge * 0.05;
                }
            }
            if (!atEnds && _plan.IsCorner(c)) score -= 2;
            if (avoid >= 0) score += Math.Min(8, Vec2.Distance(p, _plan.Center(avoid))) * 0.5;
            if (score <= bestScore) continue;
            best = c;
            bestScore = score;
        }
        return best;
    }

    // ---------- Portas ----------

    /// <summary>Um corredor mais comprido que isto pode ter porta nas duas pontas.</summary>
    private const double LongLink = 10;

    private void PlaceDoors(GenRng rng)
    {
        // Os dois vãos de um corredor são uma ligação só: a decisão é uma por ligação, não por vão.
        var groups = new List<List<Doorway>>();
        var byLink = new Dictionary<int, List<Doorway>>();
        foreach (var d in _layout.Doorways)
        {
            if (d.Link < 0) groups.Add([d]);
            else if (byLink.TryGetValue(d.Link, out var list)) list.Add(d);
            else groups.Add(byLink[d.Link] = [d]);
        }

        // Num templo, um vão e o seu espelho são decididos juntos: porta nos dois lados ou em nenhum.
        var paired = new HashSet<List<Doorway>>();
        foreach (var group in groups)
        {
            if (paired.Contains(group)) continue;
            var twin = Twin(group, groups);
            if (twin is not null) paired.Add(twin);

            var chance = group.Concat(twin ?? []).Max(d => d.Chance >= 0 ? d.Chance : _layout.DoorChance);
            if (!rng.Chance(chance)) continue;
            // A porta fica do lado de quem mais pede: saída, tesouro, sala sem saída... a entrada por último.
            var ordered = group.Select(d => (Door: d, Key: Priority(d, twin) + rng.NextDouble() * 0.5))
                .OrderBy(x => x.Key).Select(x => x.Door).ToList();
            var both = group.Count > 1 && Vec2.Distance(group[0].At, group[1].At) >= LongLink && rng.Chance(0.35);
            var placed = false;
            foreach (var d in ordered)
            {
                if (twin is null)
                {
                    if (TryDoor(d) && !both) break;
                    continue;
                }
                var other = Image(d, twin);
                if (Vec2.Distance(d.At, other.At) < 2.6 || !CanDoor(d) || !CanDoor(other)) continue;
                TryDoor(d);
                TryDoor(other);
                placed = true;
                if (!both) break;
            }
            // O tesouro tem porta mesmo que o lado espelhado não possa ter.
            if (twin is null || placed) continue;
            foreach (var d in ordered.Concat(twin))
                if (_layout.Rooms[d.Room].Role == RoomRole.Treasury && TryDoor(d)) break;
        }
    }

    private int Priority(Doorway d, List<Doorway>? twin) =>
        twin is null ? DoorPriority(d.Room) : Math.Min(DoorPriority(d.Room), DoorPriority(Image(d, twin).Room));

    /// <summary>O ponto do outro lado do eixo do templo, que corta o mapa ao meio.</summary>
    private Vec2 Mirrored(Vec2 p) =>
        Math.Abs(_layout.Axis!.Value.Y) > 0 ? new Vec2(_plan.W - p.X, p.Y) : new Vec2(p.X, _plan.H - p.Y);

    private Doorway Image(Doorway d, List<Doorway> twin) => twin.First(t => Vec2.Distance(t.At, Mirrored(d.At)) < 0.3);

    private List<Doorway>? Twin(List<Doorway> group, List<List<Doorway>> groups)
    {
        if (_layout.Style != LayoutStyle.Temple || _layout.Axis is null) return null;
        return groups.FirstOrDefault(other => other != group && other.Count == group.Count &&
            group.All(d => other.Any(t => Vec2.Distance(t.At, Mirrored(d.At)) < 0.3)));
    }

    private int DoorPriority(int room) =>
        room == _exitRoom ? 0
        : _layout.Rooms[room].Role == RoomRole.Treasury ? 1
        : room == _entranceRoom ? 4
        : _layout.Rooms[room].IsJunction || _layout.Rooms[room].Outdoor ? 5
        : _plan.Degree(room) <= 1 ? 2 : 3;

    private bool CanDoor(Doorway d) =>
        Framed(d) && !_doors.Any(other => Vec2.Distance(other.At, d.At) < 2.6) &&
        !_items.Any(i => Vec2.Distance(new Vec2(i.X, i.Y), d.At) < 1.0);

    private bool TryDoor(Doorway d)
    {
        if (!CanDoor(d)) return false;
        // A barra da porta vem deitada: atravessada no caminho é a direção dele mais 90 graus.
        var angle = Math.Round((Math.Atan2(d.Out.Y, d.Out.X) * 180 / Math.PI + 90 + 360) % 180, 2);
        _doors.Add((d.At, d.Room, angle));
        KeepClearOfDoor(d.At);
        _items.Add(new SketchItem(Tile.Door, GenGeometry.Round3(d.At.X), GenGeometry.Round3(d.At.Y), Angle: angle));
        return true;
    }

    /// <summary>Porta de verdade: chão dos dois lados do vão e rocha logo ao lado dele (parede a parede).</summary>
    private bool Framed(Doorway d)
    {
        var side = new Vec2(-d.Out.Y, d.Out.X);
        var half = d.Width / 2;
        if (!_plan.FloorAt(d.At + d.Out * 0.3) || !_plan.FloorAt(d.At - d.Out * 0.3)) return false;
        foreach (var s in new[] { 1.0, -1.0 })
        {
            if (!_plan.FloorAt(d.At + side * (s * (half - 0.2)) + d.Out * 0.2)) return false;
            if (_plan.FloorAt(d.At + side * (s * (half + 0.3)) + d.Out * 0.2)) return false;
        }
        return true;
    }

    // ---------- Tesouro ----------

    private void Treasure(GenRng rng)
    {
        if (_o.TreasureChance <= 0) return;
        var eligible = RealRooms.Where(r => r.Id != _entranceRoom).ToList();
        if (eligible.Count == 0) return;
        var wanted = rng.Round(_o.TreasureChance * eligible.Count);
        if (wanted == 0 && _o.TreasureChance >= 0.05) wanted = 1;

        var degree = eligible.ToDictionary(r => r.Id, r => _plan.Degree(r.Id));
        var ranked = eligible
            .Select(r => (Room: r, Score: (r.Role == RoomRole.Treasury ? 1000.0 : 0) + (degree[r.Id] <= 1 ? 100 : 0) +
                                          (r.Id == _exitRoom ? 30 : 0) + _depth[r.Id] * 0.5 + rng.Uniform(0, 30)))
            .OrderByDescending(x => x.Score).ThenBy(x => x.Room.Id)
            .Select(x => x.Room).ToList();

        var placed = 0;
        var deepest = true;
        foreach (var room in ranked)
        {
            if (placed >= wanted) break;
            int size;
            if (room.Role == RoomRole.Treasury) size = rng.Between(4, 6);
            else if (degree[room.Id] <= 1)
            {
                size = 2 + (_depth[room.Id] > 60 ? 1 : 0) + (rng.Chance(0.3) ? 1 : 0);
                if (deepest) size += 2; // o grande tesouro do mapa
                deepest = false;
            }
            else size = rng.Chance(0.2) ? 2 : 1;
            size = Math.Min(size, Math.Max(1, _plan.Cells[room.Id].Count / 5));
            if (Hoard(room.Id, size, rng)) placed++;
        }
    }

    // Posições do monte, em passos de (ao longo da parede, para dentro da sala): perto o bastante
    // para o programa juntar os baús num tesouro.
    private static readonly (double T, double N)[] HoardSpots =
    [
        (0, 0), (-0.72, 0), (0.72, 0), (-0.36, 0.66), (0.36, 0.66), (0, 1.32), (-0.72, 1.32), (0.72, 1.32),
    ];

    private bool Hoard(int room, int size, GenRng rng)
    {
        var mouths = _plan.Mouths[room];
        var bounds = _layout.Rooms[room].Bounds;
        var best = -1;
        var normal = new Vec2(0, 1);
        var bestScore = double.MinValue;
        foreach (var c in _plan.Cells[room])
        {
            if (!Free(c) || _plan.WallNormal(c) is not { } n) continue;
            var p = _plan.Center(c);
            var away = mouths.Count == 0 ? 6 : mouths.Min(m => Vec2.Distance(_plan.Center(m), p));
            var lateral = Math.Abs(n.X) > 0 ? Math.Abs(p.Y - bounds.Cy) : Math.Abs(p.X - bounds.Cx);
            var score = away - lateral * 0.8 - (_plan.IsCorner(c) ? 1.5 : 0) + rng.Uniform(0, 0.4);
            if (score <= bestScore) continue;
            (best, normal, bestScore) = (c, n, score);
        }
        if (best < 0) return false;

        var tangent = new Vec2(-normal.Y, normal.X);
        var anchor = _plan.Center(best) + normal * 0.12;
        var spots = new List<Vec2>();
        foreach (var (t, n) in HoardSpots)
        {
            if (spots.Count >= size) break;
            var p = anchor + tangent * t + normal * n;
            var cell = _plan.At(p);
            if (cell < 0 || _plan.Room[cell] != room || !_plan.Clearance(p, 0.34)) continue;
            if (cell != best && (_taken.Contains(cell) || _reserved.Contains(cell))) continue;
            if (_items.Any(i => Vec2.Distance(new Vec2(i.X, i.Y), p) < 0.6)) continue;
            spots.Add(p);
        }
        if (spots.Count == 0) return false;
        foreach (var p in spots)
        {
            var item = new SketchItem(Tile.Treasure, GenGeometry.Round3(p.X), GenGeometry.Round3(p.Y));
            _items.Add(item);
            var cell = _plan.At(p);
            _taken.Add(cell);
            _important.Add(cell);
            if (!_chestRooms.TryGetValue(room, out var list)) _chestRooms[room] = list = [];
            list.Add(cell);
        }
        return true;
    }

    // ---------- Armadilhas ----------

    internal static TrapRole RoleOf(string kind) => kind switch
    {
        "Barra com espinhos" or "Barricada de estacas" or "Grade de ferro" => TrapRole.Fence,
        "Guilhotina" => TrapRole.Blade,
        "Besta" => TrapRole.Crossbow,
        "Lava" or "Ácido" or "Espinhos" or "Fosso aberto (metal)" or "Fosso aberto (madeira)" => TrapRole.Pool,
        "Fogo" or "Gás venenoso" or "Raio" => TrapRole.Cloud,
        "Teia de aranha" => TrapRole.Web,
        "Estrepes" => TrapRole.Scatter,
        "Runa mágica" or "Explosão" or "Rede" => TrapRole.Mark,
        _ => TrapRole.Single,
    };

    /// <summary>
    /// O que não se atravessa: poças e fossos, cercas, a guilhotina (ocupa o corredor) e o fosso com
    /// escada (o motor o desenha como um buraco inteiro).
    /// </summary>
    internal static bool Blocks(string kind) =>
        kind == "Fosso com escada" || RoleOf(kind) is TrapRole.Pool or TrapRole.Fence or TrapRole.Blade;

    /// <summary>Lugares de morar: ninguém abre uma poça ao lado da cama ou no meio da cozinha.</summary>
    private static bool Domestic(GenRoom room) =>
        room.Role is RoomRole.Bedroom or RoomRole.CommonRoom or RoomRole.Kitchen or RoomRole.Study;

    private List<string> Kinds(TrapRole role) => _o.TrapKinds.Where(k => RoleOf(k) == role).ToList();

    // Quem já apareceu perde a vez: assim todos os tipos marcados entram no mapa.
    private double Fresh(string kind) => 1 / Math.Pow(1 + _used.GetValueOrDefault(kind), 1.4);
    private void Used(string kind) => _used[kind] = _used.GetValueOrDefault(kind) + 1;
    private string PickKind(GenRng rng, IReadOnlyList<string> kinds) => rng.Weighted(kinds.Select(k => (k, Fresh(k))).ToList());

    /// <param name="stroke">Os pedaços de uma mesma grade levam o mesmo número, em ordem ao longo dela.</param>
    private void Trap(string kind, Vec2 at, int? stroke = null)
    {
        if (RoleOf(kind) == TrapRole.Crossbow)
        {
            if (_plan.At(at) is var from && from >= 0) _taken.Add(from);
            at = Mount(at) ?? at;
        }
        var item = new SketchItem(Tile.Trap, GenGeometry.Round3(at.X), GenGeometry.Round3(at.Y), kind, Stroke: stroke);
        _items.Add(item);
        var c = _plan.At(at);
        if (c >= 0)
        {
            _taken.Add(c);
            if (Blocks(kind)) Close(c);
        }
    }

    private void Close(int cell)
    {
        _blocked.Add(cell);
        _reach = null;
    }

    private void RoomTraps(GenRng rng)
    {
        if (_o.RoomTrapChance <= 0) return;
        // O grupo começa em paz: nem na sala da entrada, nem em alas abertas para ela (torres da portaria).
        var start = _plan.Center(_entranceCell);
        bool Calm(GenRoom r) => _plan.Cells[r.Id].Any(c =>
            Vec2.Distance(_plan.Center(c), start) < 6 && _walls.Visible(start, _plan.Center(c)));
        var eligible = RealRooms.Where(r => r.Id != _entranceRoom && !Calm(r)).ToList();
        var wanted = rng.Round(_o.RoomTrapChance * eligible.Count);
        // Salas com tesouro, de guarda e a da saída vêm antes na fila.
        var order = eligible.Select(r => (Room: r, Key: rng.NextDouble() * (_chestRooms.ContainsKey(r.Id) ? 0.5 : 1) *
                (_guards.Contains(r.Id) ? 0.5 : 1) * (r.Id == _exitRoom ? 0.6 : 1)))
            .OrderBy(x => x.Key).ThenBy(x => x.Room.Id).Select(x => x.Room).ToList();

        var done = 0;
        foreach (var room in order)
        {
            if (done >= wanted) break;
            if (TrapRoom(room, rng)) done++;
        }
    }

    private bool TrapRoom(GenRoom room, GenRng rng)
    {
        var cells = _plan.Cells[room.Id].Count;
        var treasure = _chestRooms.ContainsKey(room.Id);
        var ritual = room.Role is RoomRole.Ritual or RoomRole.Sanctum or RoomRole.Rotunda ||
                     room.Shape is "redonda" or "octogonal";
        var guard = _guards.Contains(room.Id);
        var exit = room.Id == _exitRoom;

        var options = new List<(string, double)>();
        var kindsOf = new Dictionary<string, List<string>>();
        void Offer(string theme, double weight, params TrapRole[] roles)
        {
            var kinds = roles.SelectMany(Kinds).ToList();
            if (kinds.Count == 0 || weight <= 0) return;
            kindsOf[theme] = kinds;
            options.Add((theme, weight * kinds.Max(Fresh)));
        }
        // Os pesos dizem onde cada armadilha faz sentido: tesouro ganha grade, a saída ganha ritual e
        // poça, a guarda ganha besta e estrepes.
        Offer("jaula", treasure && cells >= 25 ? 3 : 0, TrapRole.Fence);
        Offer("grade", treasure && !exit && _plan.Degree(room.Id) == 1 ? 1.5 : 0, TrapRole.Fence);
        Offer("poça", cells < 12 || Domestic(room) ? 0 : (cells >= 30 ? 4 : 2) * (exit ? 1.5 : 1), TrapRole.Pool);
        Offer("nuvem", cells >= 8 ? 2 : 0, TrapRole.Cloud);
        Offer("círculo", cells < 9 ? 0 : ritual ? 7 : exit ? 4 : 1, TrapRole.Mark);
        Offer("teias", (cells <= 20 ? 3 : 1.2) * (guard ? 0.5 : 1), TrapRole.Web);
        Offer("estrepes", guard ? 3 : 1.5, TrapRole.Scatter);
        Offer("bestas", 2 * (guard ? 2.5 : exit ? 1.5 : 1), TrapRole.Crossbow);
        Offer("soltas", 3, TrapRole.Single, TrapRole.Blade);

        for (var attempt = 0; attempt < 4 && options.Count > 0; attempt++)
        {
            var theme = rng.Weighted(options);
            var kind = PickKind(rng, kindsOf[theme]);
            var ok = theme switch
            {
                "jaula" => Cage(room.Id, kind, rng),
                "grade" => Guard(room.Id, kind),
                "poça" => Patch(room, kind, blocking: true, rng),
                "nuvem" => Patch(room, kind, blocking: false, rng),
                "círculo" => Mark(room.Id, kind),
                "teias" => Webs(room.Id, kind, rng),
                "estrepes" => Caltrops(room.Id, kind, rng),
                "bestas" => Crossbows(room.Id, kind, rng),
                _ => Singles(room.Id, kind, rng),
            };
            if (ok)
            {
                Used(kind);
                return true;
            }
            options.RemoveAll(x => x.Item1 == theme);
        }
        // Sobrou só um tipo que não combina com esta sala: uma ou duas soltas.
        if (options.Count > 0) return false;
        var fitting = _o.TrapKinds.Where(k => !Domestic(room) || RoleOf(k) != TrapRole.Pool).ToList();
        if (fitting.Count == 0) return false;
        var any = PickKind(rng, fitting);
        if (!Singles(room.Id, any, rng)) return false;
        Used(any);
        return true;
    }

    private bool Patch(GenRoom room, string kind, bool blocking, GenRng rng)
    {
        var id = room.Id;
        var free = _plan.Cells[id].Where(c => Free(c)).ToList();
        if (free.Count < 2) return false;
        var target = Math.Clamp((int)Math.Round(_plan.Cells[id].Count * rng.Uniform(0.1, 0.2)), 2, 14);

        // Na nave de um templo, duas poças espelhadas ao longo das colunas.
        var mirror = _layout.Style == LayoutStyle.Temple && room.Role == RoomRole.Nave && _layout.Axis is not null;
        int Mirrored(int c)
        {
            var axis = _layout.Axis!.Value;
            return Math.Abs(axis.Y) > 0 ? _plan.Y(c) * _plan.W + (_plan.W - 1 - _plan.X(c))
                : (_plan.H - 1 - _plan.Y(c)) * _plan.W + _plan.X(c);
        }

        for (var attempt = 0; attempt < 7; attempt++)
        {
            var seed = rng.Pick(free);
            var blob = new List<int> { seed };
            var set = new HashSet<int> { seed };
            while (blob.Count < target)
            {
                var frontier = blob.SelectMany(_plan.Neighbors).Distinct()
                    .Where(n => !set.Contains(n) && _plan.Room[n] == id && Free(n)).ToList();
                if (frontier.Count == 0) break;
                // Prefere os quadrados com mais vizinhos já na poça: manchas arredondadas.
                var weights = frontier.Select(n => (n, Math.Pow(_plan.Neighbors(n).Count(set.Contains), 2.5))).ToList();
                var next = rng.Weighted(weights);
                blob.Add(next);
                set.Add(next);
            }
            if (mirror)
            {
                var twin = blob.Select(Mirrored).ToList();
                if (twin.Any(c => !Free(c) || set.Contains(c) || _plan.Room[c] != id)) continue;
                blob.AddRange(twin);
                set.UnionWith(twin);
            }
            if (blob.Count < 2) continue;
            if (blocking && (!_plan.KeepsRoomOpen(id, _blocked, set, _important) || !StillPlayable(set)))
            {
                target = Math.Max(2, target - 1);
                continue;
            }
            foreach (var c in blob) Trap(kind, _plan.Center(c));
            return true;
        }
        return false;
    }

    private bool Mark(int room, string kind)
    {
        var anchor = _plan.Anchor(room);
        if (anchor < 0) return false;
        var bounds = _layout.Rooms[room].Bounds;
        // No meio exato da sala, para o desenho ficar centrado.
        var center = bounds.Center;
        if (!_plan.Clearance(center, 0.4)) center = _plan.Center(anchor);
        var diameter = kind == "Runa mágica" ? Math.Clamp(Math.Min(bounds.W, bounds.H) - 3, 1, 4) : kind == "Explosão" ? 2 : 1;
        // Até 3 de ponta a ponta: com mais que isso o motor desenha uma fileira de círculos, e não um grande.
        var reach = Math.Min((diameter - 0.95) / 2, 1.5);
        // O círculo inteiro não passa por baixo das escadas nem dos baús, que são maiores que um ponto.
        var radius = diameter / 2.0;
        if (_items.Any(i => i.Type is Tile.Entrance or Tile.Exit or Tile.Treasure &&
                            Vec2.Distance(new Vec2(i.X, i.Y), center) < radius + (i.Type == Tile.Treasure ? 0.5 : 0.8)))
            return false;
        var spots = new List<Vec2>();
        if (reach < 0.3) spots.Add(center);
        else
        {
            var steps = (int)Math.Ceiling(2 * reach / 1.4);
            for (var i = 0; i <= steps; i++) spots.Add(center + new Vec2(-reach + 2 * reach * i / steps, 0));
        }
        if (spots.Any(p => !_plan.Clearance(p, 0.3) || !Free(_plan.At(p), allowReserved: true) ||
                           _items.Any(i => Vec2.Distance(new Vec2(i.X, i.Y), p) < 0.8))) return false;
        foreach (var p in spots) Trap(kind, p);
        return true;
    }

    private bool Webs(int room, string kind, GenRng rng)
    {
        var corners = _plan.Cells[room].Where(c => _plan.IsCorner(c) && Free(c)).ToList();
        if (corners.Count == 0) return false;
        rng.Shuffle(corners);
        var count = Math.Min(corners.Count, rng.Between(1, 3));
        var placed = new List<int>();
        foreach (var corner in corners)
        {
            if (placed.Count >= count) break;
            if (placed.Any(p => Vec2.Distance(_plan.Center(p), _plan.Center(corner)) < 2)) continue;
            Trap(kind, _plan.Center(corner));
            placed.Add(corner);
            if (!rng.Chance(0.5)) continue;
            var beside = _plan.Neighbors(corner).Where(n => _plan.Room[n] == room && Free(n) && _plan.WallNormal(n) is not null)
                .ToList();
            if (beside.Count > 0) Trap(kind, _plan.Center(rng.Pick(beside)));
        }
        return placed.Count > 0;
    }

    private bool Caltrops(int room, string kind, GenRng rng)
    {
        // Estrepes guardam a chegada: um punhado a 2 quadrados de uma entrada.
        var mouths = _plan.Mouths[room];
        if (mouths.Count == 0) return Singles(room, kind, rng);
        var mouth = _plan.Center(rng.Pick(mouths));
        var near = _plan.Cells[room].Where(c => Free(c) && Vec2.Distance(_plan.Center(c), mouth) is >= 1.5 and <= 3.2)
            .OrderBy(c => Vec2.Distance(_plan.Center(c), mouth)).ThenBy(c => c).Take(rng.Between(2, 5)).ToList();
        foreach (var c in near) Trap(kind, _plan.Center(c));
        return near.Count > 0;
    }

    /// <summary>Bestas presas na parede mirando o caminho de quem entra.</summary>
    private bool Crossbows(int room, string kind, GenRng rng)
    {
        var mouths = _plan.Mouths[room].Select(_plan.Center).ToList();
        var center = _layout.Rooms[room].Bounds.Center;
        var scored = new List<(int Cell, double Score)>();
        foreach (var c in _plan.Cells[room])
        {
            if (!Free(c) || _plan.WallNormal(c) is not { } n || _plan.IsCorner(c) || !Mountable(c)) continue;
            var p = _plan.Center(c);
            var best = 0.0;
            foreach (var target in mouths.Append(center))
            {
                var to = target - p;
                var along = to.X * n.X + to.Y * n.Y;
                var off = Math.Abs(to.X * -n.Y + to.Y * n.X);
                if (along >= 2 && off <= 0.75) best = Math.Max(best, 1 + Math.Min(along, 8) * 0.1);
            }
            if (best > 0) scored.Add((c, best + rng.Uniform(0, 0.3)));
        }
        if (scored.Count == 0) return false;
        var chosen = scored.OrderByDescending(s => s.Score).ThenBy(s => s.Cell).First().Cell;
        Trap(kind, _plan.Center(chosen));
        if (rng.Chance(0.5))
        {
            // O par na parede da frente, quando dá.
            var other = scored.Select(s => s.Cell).Where(c => c != chosen && Free(c) &&
                    Vec2.Distance(_plan.Center(c), _plan.Center(chosen)) > 3)
                .OrderBy(c => Math.Min(Math.Abs(_plan.X(c) - _plan.X(chosen)), Math.Abs(_plan.Y(c) - _plan.Y(chosen))))
                .ThenBy(c => c).FirstOrDefault(-1);
            if (other >= 0) Trap(kind, _plan.Center(other));
        }
        return true;
    }

    private bool Singles(int room, string kind, GenRng rng)
    {
        var free = _plan.Cells[room].Where(c => Free(c)).ToList();
        if (free.Count == 0) return false;
        rng.Shuffle(free);
        var count = rng.Between(1, Math.Min(3, 1 + free.Count / 12));
        var blocking = Blocks(kind);
        var mounted = RoleOf(kind) == TrapRole.Crossbow;
        var placed = new List<int>();
        foreach (var c in free)
        {
            if (placed.Count >= count) break;
            if (mounted && !Mountable(c)) continue;
            if (placed.Any(p => Vec2.Distance(_plan.Center(p), _plan.Center(c)) < 2.2)) continue;
            var covered = RoleOf(kind) == TrapRole.Blade ? BladeCells(room, c) : [c];
            if (blocking && (!_plan.KeepsRoomOpen(room, _blocked, covered, _important) || !StillPlayable(covered))) continue;
            Trap(kind, _plan.Center(c));
            if (blocking)
                foreach (var x in covered) Close(x);
            placed.Add(c);
        }
        return placed.Count > 0;
    }

    /// <summary>Encostada numa parede, a guilhotina avança mais um quadrado para dentro da sala.</summary>
    private HashSet<int> BladeCells(int room, int c)
    {
        var cells = new HashSet<int> { c };
        if (_plan.WallNormal(c) is not { } n) return cells;
        var inward = _plan.At(_plan.Center(c) + n);
        if (inward >= 0 && _plan.Room[inward] == room && _plan.Full(inward)) cells.Add(inward);
        return cells;
    }

    /// <summary>Uma jaula em volta do tesouro: a parede fecha o fundo e fica uma abertura.</summary>
    private bool Cage(int room, string kind, GenRng rng)
    {
        var chests = _items.Where(i => i.Type == Tile.Treasure && _plan.Room[_plan.At(new Vec2(i.X, i.Y))] == room).ToList();
        if (chests.Count == 0) return false;
        var center = new Vec2(chests.Average(i => i.X), chests.Average(i => i.Y));
        var radius = chests.Max(i => Vec2.Distance(new Vec2(i.X, i.Y), center)) + 1.35;
        var mouths = _plan.Mouths[room].Select(_plan.Center).ToList();
        if (mouths.Count == 0 || mouths.Min(m => Vec2.Distance(m, center)) < radius + 1.8) return false;

        var count = (int)Math.Ceiling(2 * Math.PI * radius / 0.98);
        var toDoor = mouths.MinBy(m => Vec2.Distance(m, center)) - center;
        var doorAngle = Math.Atan2(toDoor.Y, toDoor.X);
        var spots = new List<(Vec2 P, double Angle)>();
        for (var k = 0; k < count; k++)
        {
            var a = doorAngle + Math.PI / count + k * 2 * Math.PI / count;
            var p = center + new Vec2(Math.Cos(a), Math.Sin(a)) * radius;
            var c = _plan.At(p);
            if (c < 0 || _plan.Room[c] != room || !_plan.Clearance(p, 0.3)) continue; // a parede fecha este trecho
            if (_taken.Contains(c) || _reserved.Contains(c)) return false;
            spots.Add((p, a));
        }
        if (spots.Count < count * 0.55) return false;
        // A abertura: dois pedaços numa ponta do arco, a que fica mais perto da entrada, junto à
        // parede. (Tirá-los do meio deixava dois arcos soltos que liam como cerca quebrada.)
        // O arco começa depois do maior vão, o trecho que a parede fecha.
        var around = spots.OrderBy(s => (s.Angle + 4 * Math.PI) % (2 * Math.PI)).ToList();
        var split = Enumerable.Range(0, around.Count).MaxBy(k =>
            (around[(k + 1) % around.Count].Angle - around[k].Angle + 4 * Math.PI) % (2 * Math.PI));
        var arc = Enumerable.Range(1, around.Count).Select(k => around[(split + k) % around.Count]).ToList();
        double Off(double angle) => Math.Abs(Math.IEEERemainder(angle - doorAngle, 2 * Math.PI));
        spots = (Off(arc[0].Angle) <= Off(arc[^1].Angle) ? arc.Skip(2) : arc.SkipLast(2)).ToList();
        if (spots.Count < 4) return false;
        // A jaula nunca separa as entradas da sala nem tranca os baús: o portão tem de dar passagem.
        var ringCells = spots.Select(s => _plan.At(s.P)).ToHashSet();
        if (!_plan.KeepsRoomOpen(room, _blocked, ringCells, _important) || !StillPlayable(ringCells)) return false;
        // Um arraste só, em ordem à volta da jaula, de um lado do portão ao outro.
        var stroke = ++_strokes;
        foreach (var (p, _) in spots) // já na ordem do arco
            Trap(kind, p, stroke);
        return true;
    }

    /// <summary>Quanto a grade de guarda fica para fora do vão, já no corredor.</summary>
    private const double GuardOffset = 0.6;

    /// <summary>
    /// Uma grade fechando a entrada de uma sala sem saída com tesouro (de propósito). Fica no corredor,
    /// logo antes do vão: ali há rocha dos dois lados, e ela fecha de parede a parede (dentro da sala,
    /// quase sempre mais larga que o vão, ficaria torta e daria para contornar).
    /// </summary>
    private bool Guard(int room, string kind)
    {
        var door = _layout.Doorways.FirstOrDefault(d => d.Room == room && d.Width <= 2.01 && Framed(d) &&
                                                        Framed(d with { At = d.At + d.Out * GuardOffset }));
        if (door is null) return false;
        var side = new Vec2(-door.Out.Y, door.Out.X);
        var spots = new List<Vec2>();
        var width = (int)Math.Round(door.Width);
        for (var k = 0; k < width; k++)
            spots.Add(door.At + door.Out * GuardOffset + side * (k - (width - 1) / 2.0));
        if (spots.Any(p => !_plan.FloorAt(p) ||
                           _items.Any(i => i.Type != Tile.Door && Vec2.Distance(new Vec2(i.X, i.Y), p) < 0.6)))
            return false;
        // Só vale se atrás da grade não ficar a saída, a entrada nem o caminho para outra sala.
        var cells = spots.Select(_plan.At).ToHashSet();
        if (cells.Any(c => c < 0) || !StillPlayable(cells, sealing: room)) return false;
        // E se ela fechar mesmo a sala: duas aberturas junto do mesmo canto contam como uma entrada só.
        var past = _plan.SubDistances(_entranceCell, cells, false);
        if (_plan.Cells[room].Any(c => past[_plan.SubOf(c)] >= 0)) return false;
        var stroke = ++_strokes;
        foreach (var p in spots) Trap(kind, p, stroke);
        // O grupo abre esta grade: para o que vem depois ela conta como passagem, e a sala de trás
        // continua precisando de um caminho até ela.
        _blocked.ExceptWith(cells);
        _reach = null;
        _guarded.Add(room);
        return true;
    }

    private int[]? _reach; // alcance atual (malha fina); null = recalcular
    private (HashSet<int> Blocked, int[] Reach)? _tried; // o último fechamento conferido

    /// <summary>
    /// A regra de ouro das barreiras: com estes quadrados também fechados, o que se alcançava continua
    /// alcançável: cada sala, a escada de saída e cada baú. Só a grade de guarda fecha, de propósito,
    /// a própria sala (<paramref name="sealing"/>), e só ela: o resto conta a grade como um portão.
    /// </summary>
    private bool StillPlayable(IReadOnlyCollection<int> extra, int sealing = -1)
    {
        if (extra.Contains(_entranceCell) || extra.Contains(_exitCell)) return false;
        // O que acabou de ser conferido e posto não precisa ser medido de novo.
        var now = _reach ??= _tried is { } last && last.Blocked.SetEquals(_blocked)
            ? last.Reach
            : _plan.SubDistances(_entranceCell, _blocked, true);
        var blocked = _blocked.Concat(extra).ToHashSet();
        var then = _plan.SubDistances(_entranceCell, blocked, true);
        _tried = (blocked, then);
        bool Lost(int sub) => now[sub] >= 0 && then[sub] < 0;
        bool Excused(int room) => room >= 0 && room == sealing;

        var exit = _items.First(i => i.Type == Tile.Exit);
        if (!Excused(_exitRoom) && (Lost(_plan.SubAt(new Vec2(exit.X, exit.Y))) || Lost(_plan.SubOf(_exitCell))))
            return false;
        foreach (var (room, chests) in _chestRooms)
            if (!Excused(room) && chests.Any(c => Lost(_plan.SubOf(c))))
                return false;
        foreach (var room in RealRooms)
        {
            if (Excused(room.Id)) continue;
            var cells = _plan.Cells[room.Id];
            if (cells.Any(c => now[_plan.SubOf(c)] >= 0) && !cells.Any(c => !blocked.Contains(c) && then[_plan.SubOf(c)] >= 0))
                return false;
        }
        return true;
    }

    private void CorridorTraps(GenRng rng)
    {
        if (_o.TrapChance <= 0) return;
        var corridor = Enumerable.Range(0, _plan.W * _plan.H)
            .Where(c => _plan.Full(c) && (_plan.Room[c] == Floorplan.Hall ||
                                          _plan.Room[c] >= 0 && _layout.Rooms[_plan.Room[c]].IsJunction))
            .ToList();
        if (corridor.Count == 0) return;
        var wanted = rng.Round(_o.TrapChance * corridor.Count);
        rng.Shuffle(corridor);
        var entranceMouths = _plan.Mouths[_entranceRoom].Select(_plan.Center).ToList();
        var chosen = new List<Vec2>();
        var barriers = 0;

        foreach (var c in corridor)
        {
            if (chosen.Count >= wanted) break;
            var p = _plan.Center(c);
            if (_taken.Contains(c) || _doors.Any(d => Vec2.Distance(d.At, p) < 1.6)) continue;
            // O salão de entrada (corredor de uma taverna) também fica em paz.
            if (_plan.Room[c] == _entranceRoom || Vec2.Distance(p, _plan.Center(_entranceCell)) < 6) continue;
            if (chosen.Any(q => Vec2.Distance(p, q) < 3)) continue;
            if (entranceMouths.Any(m => Vec2.Distance(m, p) < 4)) continue;
            if (_plan.Neighbors(c).Any(n => _plan.Room[n] >= 0 && !_layout.Rooms[_plan.Room[n]].IsJunction)) continue;

            var (across, direction) = CrossSection(c);
            var options = new List<(TrapRole, double)>();
            void Offer(TrapRole role, double weight)
            {
                var kinds = Kinds(role);
                if (kinds.Count > 0) options.Add((role, weight * kinds.Max(Fresh)));
            }
            if (across is not null)
            {
                // Num trecho reto: grade ou lâmina atravessada, ou algo no chão.
                if (barriers < 24) Offer(TrapRole.Fence, 2.5);
                if (barriers < 24) Offer(TrapRole.Pool, 1);
                if (barriers < 24) Offer(TrapRole.Blade, 2);
                Offer(TrapRole.Single, 3);
                Offer(TrapRole.Cloud, 1.2);
                Offer(TrapRole.Scatter, 1.2);
                Offer(TrapRole.Mark, 0.5);
                Offer(TrapRole.Web, 0.8);
            }
            else
            {
                // Numa curva ou cruzamento: besta no fim do trecho, teia no canto.
                if (Mountable(c)) Offer(TrapRole.Crossbow, _plan.IsCorner(c) ? 4 : 1);
                Offer(TrapRole.Web, _plan.IsCorner(c) ? 2.5 : 0.5);
                Offer(TrapRole.Single, 2);
                Offer(TrapRole.Cloud, 1);
                Offer(TrapRole.Mark, 0.8);
            }
            if (options.Count == 0) options.Add((TrapRole.Single, 1));

            var role = rng.Weighted(options);
            var list = Kinds(role);
            var kind = PickKind(rng, list.Count > 0 ? list : _o.TrapKinds);
            role = RoleOf(kind);
            if (role == TrapRole.Crossbow && !Mountable(c)) continue;

            if (Blocks(kind))
            {
                // Grades e poças vão de parede a parede, e a guilhotina atravessa o corredor sozinha; o
                // fosso com escada ocupa um quadrado.
                var wall = role is TrapRole.Fence or TrapRole.Pool;
                var cells = (wall || role == TrapRole.Blade ? across ?? [c] : [c]).ToHashSet();
                // Barreira só onde há outro caminho (nunca fecha o mapa) e, fora as grades, longe das
                // portas: um buraco ali inutiliza o vão.
                if (cells.Any(x => _taken.Contains(x)) || barriers >= 24 ||
                    role != TrapRole.Fence && cells.Any(NearDoorway) || !StillPlayable(cells))
                {
                    var soft = _o.TrapKinds.Where(k => !Blocks(k) &&
                                                       (RoleOf(k) != TrapRole.Crossbow || Mountable(c))).ToList();
                    if (soft.Count == 0) continue;
                    kind = PickKind(rng, soft);
                    Trap(kind, p);
                }
                else if (wall)
                {
                    barriers++;
                    int? stroke = role == TrapRole.Fence ? ++_strokes : null;
                    foreach (var x in cells.Order()) Trap(kind, _plan.Center(x), stroke); // de parede a parede
                }
                else
                {
                    Trap(kind, p);
                    barriers++;
                    foreach (var x in cells)
                    {
                        _taken.Add(x);
                        Close(x);
                    }
                }
            }
            else Trap(kind, p);
            Used(kind);
            chosen.Add(p);
        }
    }

    /// <summary>Distância (do meio do quadrado ao vão) dentro da qual um buraco inutiliza a passagem.</summary>
    private const double DoorwayMargin = 2.0;

    private bool NearDoorway(int c)
    {
        var p = _plan.Center(c);
        return _layout.Doorways.Any(d => Vec2.Distance(d.At, p) < DoorwayMargin) ||
               RealRooms.Any(r => _plan.Mouths[r.Id].Any(m => Vec2.Distance(_plan.Center(m), p) < DoorwayMargin));
    }

    /// <summary>Num trecho reto de até 3 de largura, os quadrados que o atravessam de parede a parede.</summary>
    private (List<int>? Across, Vec2 Direction) CrossSection(int c)
    {
        int x = _plan.X(c), y = _plan.Y(c);
        foreach (var along in new[] { new Vec2(1, 0), new Vec2(0, 1) })
        {
            var side = new Vec2(along.Y, along.X);
            bool Open(int cx, int cy) => !_plan.IsRock(cx, cy);
            if (!Open(x - (int)along.X, y - (int)along.Y) || !Open(x + (int)along.X, y + (int)along.Y)) continue;
            var cells = new List<int> { c };
            foreach (var s in new[] { 1, -1 })
                for (var k = 1; k <= 3; k++)
                {
                    int cx = x + (int)side.X * s * k, cy = y + (int)side.Y * s * k;
                    if (!Open(cx, cy)) break;
                    cells.Add(cy * _plan.W + cx);
                }
            if (cells.Count > 3) continue;
            if (cells.All(q => _plan.Full(q) && (_plan.Room[q] == Floorplan.Hall ||
                               _plan.Room[q] >= 0 && _layout.Rooms[_plan.Room[q]].IsJunction) &&
                           Open(_plan.X(q) - (int)along.X, _plan.Y(q) - (int)along.Y) &&
                           Open(_plan.X(q) + (int)along.X, _plan.Y(q) + (int)along.Y)))
                return (cells, along);
        }
        return (null, new Vec2(0, 0));
    }
}
