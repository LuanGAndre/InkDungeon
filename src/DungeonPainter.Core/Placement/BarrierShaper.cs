namespace DungeonPainter.Core;

/// <summary>Um poste (ou um ponto por onde o trecho passa).</summary>
internal sealed class BarVertex(Vec2 at, FenceStyle style, BarNode? node)
{
    public Vec2 At { get; set; } = at;
    public FenceStyle Style { get; set; } = style;

    /// <summary>A barra pintada que está aqui; null num poste de ponta ou de quina.</summary>
    public BarNode? Node { get; } = node;
}

/// <summary>Um trecho contínuo já com a geometria final.</summary>
internal sealed class BarRun
{
    public required int Group { get; init; }
    /// <summary>Uma fileira de um bloco de barras paralelas: as pontas dela não saem do lugar.</summary>
    public bool Block { get; init; }
    public List<BarVertex> Points { get; } = [];
    public bool Closed { get; init; }

    /// <summary>Pontas que não entraram em parede nem batente: podem se encostar em outra cerca.</summary>
    public bool FreeStart { get; set; }
    public bool FreeEnd { get; set; }

    /// <summary>Para onde as estacas apontam, quando já se sabe (bloco, barra sozinha).</summary>
    public Vec2? Face { get; set; }

    /// <summary>+1: estacas à esquerda de quem anda do primeiro ao último ponto; -1: à direita.</summary>
    public int Side { get; set; } = 1;

    /// <summary>A barra pintada de uma barra sozinha, cujas pontas não são postes dela.</summary>
    public BarNode? Single { get; init; }

    /// <summary>No fundo da rocha: aparece no desenho, mas a arte não pinta.</summary>
    public bool Hidden { get; init; }
}

/// <summary>
/// Dá a forma de cada grupo: barreiras atravessando passagens de parede a parede, trechos
/// endireitados, pontas que entram nas paredes, barras sozinhas que se orientam pelo lugar.
/// </summary>
internal sealed class BarrierShaper
{
    private const double DoubleBar = 0.7;       // duas barras assim juntas viram uma barra dupla
    private const double LonePassage = 2.6;     // uma barra sozinha atravessa corredores até esta largura
    private const double GratePassage = 5.05;   // uma grade sozinha fecha vãos mais largos, como uma porta
    private const double WideCorridor = 1.8;    // daqui para cima, uma barricada sozinha não fecha tudo
    private const double BarricadePiece = 1.1;  // o tamanho de uma barricada de um clique
    private const double NearWall = 0.9;        // uma barra sozinha tão perto de uma parede deita junto dela
    private const double ArcWallReach = 1.0;    // uma curva de frente para a parede fecha nela até aqui
    private const double DragWallReach = 1.4;   // um arraste atravessado fecha na parede até aqui

    private readonly BarrierFloor _floor;
    private readonly BarrierGraph _graph;
    private readonly List<BarRun> _runs = [];
    private readonly List<(Vec2 A, Vec2 B)> _segments = []; // das cercas de várias barras e dos blocos
    private readonly BarrierGrid _segmentGrid = new(2);
    private readonly BarrierGrid _lonelyGrid = new(2);

    private BarrierShaper(BarrierFloor floor, BarrierGraph graph)
    {
        _floor = floor;
        _graph = graph;
    }

    private FloorMap Map => _floor.Map;

    /// <summary>Os trechos finais; cada nó recebe o grupo em <paramref name="groups"/>.</summary>
    public static List<BarRun> Shape(BarrierFloor floor, BarrierGraph graph, int[] groups)
    {
        var shaper = new BarrierShaper(floor, graph);
        shaper.ShapeAll(groups);
        return shaper._runs;
    }

    private void ShapeAll(int[] groups)
    {
        var group = 0;
        foreach (var panel in _graph.Panels)
        {
            foreach (var id in panel) groups[id] = group;
            Keep(BarrierPanels.Build(_floor, _graph, panel, group++), index: true);
        }

        var components = _graph.Components();
        var lone = components.Where(c => c.Count == 1).Select(c => c[0]).ToList();
        foreach (var id in lone) _lonelyGrid.Add(id, _graph[id].Anchor);

        foreach (var component in components.Where(c => c.Count > 1))
        {
            foreach (var id in component) groups[id] = group;
            Keep(ShapeComponent(component, group++), index: true);
        }

        // As sozinhas vêm por último: olham as cercas já postas.
        foreach (var id in lone)
        {
            groups[id] = group;
            Keep([Lone(_graph[id], group++)], index: false);
        }

        foreach (var node in _graph.Nodes.Where(n => n.InRock))
        {
            groups[node.Id] = group;
            var stub = new BarRun { Group = group++, Hidden = true };
            stub.Points.Add(new BarVertex(node.Anchor - new Vec2(0.25, 0), node.Style, node));
            stub.Points.Add(new BarVertex(node.Anchor + new Vec2(0.25, 0), node.Style, null));
            _runs.Add(stub);
        }

        BarrierJoints.CrossingPosts(_runs);
        BarrierJoints.JoinLooseEnds(_floor, _runs);
        BarrierJoints.SplitLongSides(_runs);
        BarrierFacing.Orient(_floor, _runs);
    }

    private void Keep(IEnumerable<BarRun> runs, bool index)
    {
        foreach (var run in runs)
        {
            _runs.Add(run);
            if (!index) continue;
            var count = run.Closed ? run.Points.Count : run.Points.Count - 1;
            for (var i = 0; i < count; i++)
            {
                var segment = (run.Points[i].At, run.Points[(i + 1) % run.Points.Count].At);
                _segmentGrid.Add(_segments.Count, segment.Item1, segment.Item2);
                _segments.Add(segment);
            }
        }
    }

    // ---------- Grupos ligados ----------

    private List<BarRun> ShapeComponent(List<int> component, int group)
    {
        if (component.Count == 2) return Pair(_graph[component[0]], _graph[component[1]], group);

        var runs = new List<BarRun>();
        // Primeiro as voltas, depois as linhas mais compridas: os ramos partem de onde elas passam.
        foreach (var (path, closed) in Decompose(component)
                     .OrderByDescending(r => r.Closed)
                     .ThenByDescending(r => r.Path.Count)
                     .ThenBy(r => r.Path.Min(i => _graph[i].Order)))
            runs.Add(ShapeRun(path.Select(i => _graph[i]).ToList(), closed, group));
        return runs;
    }

    /// <summary>Parte um grupo em trechos: nas junções, a linha que segue reto passa e os ramos param.</summary>
    private List<(List<int> Path, bool Closed)> Decompose(List<int> component)
    {
        var partner = new Dictionary<(int Node, int From), int>();
        foreach (var id in component)
        {
            var node = _graph[id];
            var links = node.Links;
            void Pairs(int a, int b)
            {
                partner[(id, a)] = b;
                partner[(id, b)] = a;
            }
            if (links.Count == 2) Pairs(links[0], links[1]);
            else if (links.Count > 2)
            {
                var (i, j) = LoopPair(node) ?? _graph.MostOpposite(node);
                Pairs(links[i], links[j]);
                var rest = Enumerable.Range(0, links.Count).Where(k => k != i && k != j).ToList();
                if (rest.Count == 2 && BarrierMath.AngleBetween(
                        _graph[links[rest[0]]].Anchor - node.Anchor, _graph[links[rest[1]]].Anchor - node.Anchor) >= 150)
                    Pairs(links[rest[0]], links[rest[1]]);
            }
        }

        var seen = new HashSet<(int, int)>();
        static (int, int) Edge(int a, int b) => a < b ? (a, b) : (b, a);
        var ordered = component.OrderBy(i => _graph[i].Order).ThenBy(i => i).ToList();
        List<int> Neighbours(int id) => _graph[id].Links.OrderBy(i => _graph[i].Order).ThenBy(i => i).ToList();

        var runs = new List<(List<int>, bool)>();
        foreach (var id in ordered)
        {
            foreach (var next in Neighbours(id))
            {
                if (partner.ContainsKey((id, next)) || !seen.Add(Edge(id, next))) continue;
                var path = new List<int> { id, next };
                var (previous, current) = (id, next);
                while (partner.TryGetValue((current, previous), out var onward) && seen.Add(Edge(current, onward)))
                {
                    (previous, current) = (current, onward);
                    path.Add(current);
                }
                if (_graph[path[^1]].Order < _graph[path[0]].Order) path.Reverse();
                runs.Add((path, false));
            }
        }

        // O que sobrou são voltas.
        foreach (var id in ordered)
        {
            foreach (var next in Neighbours(id))
            {
                if (!seen.Add(Edge(id, next))) continue;
                var path = new List<int> { id };
                var (previous, current) = (id, next);
                while (current != id)
                {
                    path.Add(current);
                    if (!partner.TryGetValue((current, previous), out var onward) || !seen.Add(Edge(current, onward)))
                    {
                        if (partner.GetValueOrDefault((current, previous), -1) != id) break;
                        onward = id;
                    }
                    (previous, current) = (current, onward);
                }
                runs.Add((path, current == id && path.Count > 2));
            }
        }
        return runs;
    }

    /// <param name="across">A barreira atravessada, quando quem chama já a calculou.</param>
    private BarRun ShapeRun(List<BarNode> nodes, bool closed, int group, List<BarVertex>? across = null)
    {
        var run = new BarRun { Group = group, Closed = closed };
        if (!closed && nodes.All(n => !n.Placed)) across ??= AcrossPassage(nodes);
        if (across is not null) run.Points.AddRange(across);
        else run.Points.AddRange(Straightened(nodes, closed));

        PushOffWalls(run);
        var spots = new Dictionary<BarNode, Vec2>(); // uma barra por onde o trecho passa duas vezes fica num lugar só
        foreach (var vertex in run.Points)
            if (vertex.Node is { } seenNode && !spots.TryAdd(seenNode, vertex.At)) vertex.At = spots[seenNode];
        foreach (var vertex in run.Points)
            if (vertex.Node is { Placed: false } node)
            {
                node.At = vertex.At;
                node.Placed = true;
            }

        if (closed) return run;
        // Um ramo que parte de uma junção é todo do tipo dele, desde o poste de onde sai.
        if (run.Points.Count > 1)
        {
            if (run.Points[0].Node is { Degree: > 2 }) run.Points[0].Style = run.Points[1].Style;
            if (run.Points[^1].Node is { Degree: > 2 }) run.Points[^1].Style = run.Points[^2].Style;
        }
        // Uma barreira atravessada num arraste só vai até as duas paredes, mesmo que o último carimbo
        // tenha caído longe delas.
        var wallReach = across is not null && nodes.SelectMany(n => n.Entries).Select(e => e.Stroke).Distinct().Count() == 1
            ? DragWallReach : BarrierFloor.WallReach;
        ExtendEnd(run, atStart: true, wallReach);
        ExtendEnd(run, atStart: false, wallReach);
        return run;
    }

    // Numa junção que faz parte de uma volta, a volta segue e o ramo para: a linha nunca passa duas
    // vezes pelo mesmo poste.
    private (int, int)? LoopPair(BarNode node)
    {
        (int, int)? best = null;
        var widest = -1.0;
        for (var i = 0; i < node.Links.Count; i++)
            for (var j = i + 1; j < node.Links.Count; j++)
            {
                if (!Connected(node.Links[i], node.Links[j], node.Id)) continue;
                var angle = BarrierMath.AngleBetween(
                    _graph[node.Links[i]].Anchor - node.Anchor, _graph[node.Links[j]].Anchor - node.Anchor);
                if (angle > widest + 1e-6) (best, widest) = ((i, j), angle);
            }
        return best;
    }

    private bool Connected(int from, int to, int without)
    {
        var seen = new HashSet<int> { without, from };
        var stack = new Stack<int>();
        stack.Push(from);
        while (stack.TryPop(out var n))
        {
            if (n == to) return true;
            foreach (var m in _graph[n].Links)
                if (seen.Add(m)) stack.Push(m);
        }
        return false;
    }

    private List<BarVertex> Straightened(List<BarNode> nodes, bool closed)
    {
        var p = nodes.Select(n => n.Placed ? n.At : n.Anchor).ToList();
        var held = nodes.Select(n => n.Placed).ToList();
        List<BarVertex> Raw() => nodes.Select((n, i) => new BarVertex(p[i], n.Style, n)).ToList();

        if (nodes.Count == 2)
        {
            if (held[0] || held[1]) return Raw();
            // Um par quase no eixo da sala fica no eixo.
            var middle = Vec2.Lerp(p[0], p[1], 0.5);
            var theta = _floor.RoomAxis(middle);
            var half = (p[1] - p[0]) / 2;
            foreach (var candidate in (ReadOnlySpan<double>)[theta, theta + 90])
            {
                if (BarrierMath.LineDiff(half.AngleDeg, candidate) > 10) continue;
                var axis = Vec2.FromAngle(candidate);
                if (axis.Dot(half) < 0) axis = -axis;
                Vec2 a = middle - axis * half.Length, b = middle + axis * half.Length;
                if (Vec2.Distance(a, p[0]) <= BarrierStraighten.Budget && _floor.Reaches(a, b))
                    return [new BarVertex(a, nodes[0].Style, nodes[0]), new BarVertex(b, nodes[1].Style, nodes[1])];
            }
            return Raw();
        }

        var shaped = BarrierStraighten.Beautify(_floor, p, held, closed);
        var line = shaped.Select(s => s.At).ToList();
        var fits = StaysClose(p, shaped, closed);
        var count = closed ? line.Count : line.Count - 1;
        for (var i = 0; fits && i < count; i++) fits = _floor.Reaches(line[i], line[(i + 1) % line.Count]);
        if (!fits) return Raw();

        var vertices = new List<BarVertex>(shaped.Count);
        foreach (var (at, index) in shaped)
            vertices.Add(index >= 0
                ? new BarVertex(at, nodes[index].Style, nodes[index])
                : new BarVertex(at, vertices[^1].Style, null));
        return vertices;
    }

    // Cada barra continua a até 0,3 da linha arrumada, olhando os lados em volta do poste dela
    // (a linha anda na mesma ordem; olhar só ali mantém um arraste enorme rápido).
    private static bool StaysClose(List<Vec2> p, List<(Vec2 At, int Index)> shaped, bool closed)
    {
        var n = shaped.Count;
        var sides = closed ? n : n - 1;
        for (var k = 0; k < n; k++)
        {
            var index = shaped[k].Index;
            if (index < 0) continue;
            var best = double.MaxValue;
            for (var s = k - 3; s <= k + 2; s++)
            {
                var from = closed ? (s % n + n) % n : s;
                if (from < 0 || from >= sides) continue;
                best = Math.Min(best, Geo.DistanceToSegment(p[index], shaped[from].At, shaped[(from + 1) % n].At));
            }
            if (best > BarrierStraighten.Budget + 0.01) return false;
        }
        return true;
    }

    /// <summary>
    /// Um grupo curto que atravessa uma passagem (corredor ou vão) vira uma barreira reta, de través.
    /// Um grupo pintado ao longo do corredor não entra aqui.
    /// </summary>
    private List<BarVertex>? AcrossPassage(List<BarNode> nodes)
    {
        if (nodes.Count < 2) return null;
        var p = nodes.Select(n => n.Anchor).ToList();
        var (left, right) = BarrierMath.Extent(p, new Vec2(1, 0));
        var (top, bottom) = BarrierMath.Extent(p, new Vec2(0, 1));
        if (right - left > 7 || bottom - top > 7) return null;

        var centroid = BarrierMath.Centroid(p);
        var middle = p.MinBy(a => Vec2.DistanceSquared(a, centroid));
        if (_floor.SquarePassage(middle, 6.2) is not { } chord) return null;

        Vec2 axis = chord.Normal, across = chord.Direction;
        var along = p.Select(a => (a - chord.Middle).Dot(axis)).ToList();
        var side = p.Select(a => (a - chord.Middle).Dot(across)).ToList();
        // No meio da faixa que as barras ocupam: assim nenhuma anda mais que o orçamento.
        double lowest = along.Min(), highest = along.Max(), level = (lowest + highest) / 2;
        if ((highest - lowest) / 2 > BarrierStraighten.Budget) return null;
        if (side.Max() - side.Min() < 0.55 &&
            !(nodes.Count == 2 && Math.Abs((p[1] - p[0]).Dot(across)) > Math.Abs((p[1] - p[0]).Dot(axis))))
            return null;
        if (side.Any(c => Math.Abs(c) > chord.Width / 2 + 0.15)) return null;

        var vertices = Enumerable.Range(0, nodes.Count)
            .OrderBy(i => side[i])
            .Select(i => new BarVertex(chord.Middle + axis * level + across * side[i], nodes[i].Style, nodes[i]))
            .ToList();
        for (var i = 0; i < vertices.Count; i++)
        {
            if (!Map.IsFloor(vertices[i].At) && Map.DistanceToWall(vertices[i].At, 0.1) >= 0.1) return null;
            if (i > 0 && !_floor.Reaches(vertices[i - 1].At, vertices[i].At)) return null;
        }
        return vertices;
    }

    /// <summary>Uma barra deitada junto à parede fica toda no chão.</summary>
    private void PushOffWalls(BarRun run)
    {
        var gap = _floor.WallGap;
        var n = run.Points.Count;
        for (var i = 0; i < n; i++)
        {
            var vertex = run.Points[i];
            if (vertex.Node is { Placed: true } || Map.DistanceToWall(vertex.At, gap) >= gap - 0.02) continue;
            if (_floor.Wall(vertex.At, gap + 0.1) is not { } wall) continue;

            var tangent = wall.Inward.Perp;
            var parallel = true;
            if (run.Closed || i > 0)
                parallel &= Math.Abs((vertex.At - run.Points[(i + n - 1) % n].At).Unit.Dot(tangent)) >= 0.85;
            if (run.Closed || i < n - 1)
                parallel &= Math.Abs((run.Points[(i + 1) % n].At - vertex.At).Unit.Dot(tangent)) >= 0.85;
            if (!parallel) continue;

            var moved = wall.Point + wall.Inward * gap;
            var reference = vertex.Node?.Painted ?? vertex.At;
            if (Vec2.Distance(moved, reference) <= BarrierStraighten.Budget && Map.Visible(vertex.At, moved))
                vertex.At = moved;
        }
    }

    /// <summary>A ponta avança: até a parede ou o batente ali perto, ou um pouco além da última barra.</summary>
    private void ExtendEnd(BarRun run, bool atStart, double wallReach = BarrierFloor.WallReach)
    {
        var points = run.Points;
        if (points.Count < 2) return;
        var e = atStart ? 0 : points.Count - 1;
        var vertex = points[e];
        if (vertex.Node is { Degree: > 1 }) return; // uma junção, ou o meio de uma volta

        var inner = points[atStart ? 1 : points.Count - 2];
        var direction = (vertex.At - inner.At).Unit;
        if (direction == default) return;
        var end = _floor.EndOf(vertex.At, direction, BarrierFloor.FreeEnd, wallReach);
        // Uma jaula em curva que vai de frente para a parede fecha nela de um pouco mais longe.
        if (!end.Built && Curves(points))
        {
            var closing = _floor.EndOf(vertex.At, direction, BarrierFloor.FreeEnd, ArcWallReach, headOn: 0.85);
            if (closing.Built) end = closing;
        }
        if (atStart) run.FreeStart = !end.Built;
        else run.FreeEnd = !end.Built;
        if (end.Reach < 0.05) return;

        // O poste vai para a ponta, se a barra dele continuar perto; senão fica, e a ponta sai dele.
        if (end.Reach <= 0.55 && BarrierJoints.KeepsBar(vertex, run.Single, inner.At, end.Point)) vertex.At = end.Point;
        else
        {
            var tip = new BarVertex(end.Point, vertex.Style, null);
            if (atStart) points.Insert(0, tip);
            else points.Add(tip);
        }
    }

    // Se o trecho faz uma curva de pelo menos 45 graus ao todo, para um lado só.
    private static bool Curves(List<BarVertex> points)
    {
        var turning = 0.0;
        for (var i = 1; i + 1 < points.Count; i++)
            turning += Geo.Turn(points[i - 1].At, points[i].At, points[i + 1].At);
        return points.Count >= 3 && Math.Abs(turning) >= 45;
    }

    // ---------- Pares ----------

    private List<BarRun> Pair(BarNode a, BarNode b, int group)
    {
        if (a.Style == b.Style && Vec2.Distance(a.Anchor, b.Anchor) <= DoubleBar)
        {
            // Num corredor, as duas formam uma barreira de través.
            if (AcrossPassage([a, b]) is { } barrier) return [ShapeRun([a, b], false, group, barrier)];

            // Duas barras quase juntas: uma barra dupla, paralela, de través à linha entre elas.
            var offset = b.Anchor - a.Anchor;
            var direction = offset.Perp.Unit;
            var theta = _floor.RoomAxis(Vec2.Lerp(a.Anchor, b.Anchor, 0.5));
            foreach (var candidate in (ReadOnlySpan<double>)[theta, theta + 90])
                if (BarrierMath.LineDiff(direction.AngleDeg, candidate) <= 15)
                    direction = Vec2.FromAngle(candidate);
            var face = Toward(a, Vec2.Lerp(a.Anchor, b.Anchor, 0.5));
            return [Straight(a, a.Anchor, direction, face, group), Straight(b, b.Anchor, direction, face, group)];
        }
        return [ShapeRun([a, b], false, group)];
    }

    // Para onde vem quem a barricada encara; barras e grades não têm frente.
    private Vec2? Toward(BarNode node, Vec2 at) => node.Style == FenceStyle.Stakes ? _floor.Threat(at) : null;

    // ---------- Barras sozinhas ----------

    private BarRun Lone(BarNode node, int group)
    {
        var p = node.Anchor;
        var stakes = node.Style == FenceStyle.Stakes;

        // 1) numa passagem, atravessada de parede a parede
        var widest = node.Style == FenceStyle.Grate ? GratePassage : LonePassage;
        if (_floor.SquarePassage(p, widest) is { Width: >= 0.3 } chord && !_floor.CrossesDoor(chord.A, chord.B) &&
            (chord.Width <= LonePassage || RunsOn(p, chord)))
        {
            if (stakes && chord.Width >= WideCorridor && Math.Abs((p - chord.Middle).Dot(chord.Direction)) > 0.25)
                return Against(node, chord, group);
            return Span(node, chord.A, chord.B, Toward(node, chord.Middle), group);
        }

        // 2) na boca de um corredor, atravessada no vão
        if (_floor.MouthNear(p, 0.75) is { } mouth && mouth.Chord.Width <= Math.Max(3.2, widest))
        {
            var along = mouth.Chord.Direction;
            var reach = mouth.Chord.Width + 0.5;
            if (Map.Raycast(p, along, reach) is { } one && Map.Raycast(p, -along, reach) is { } other &&
                one.Distance + other.Distance <= mouth.Chord.Width + 0.7 &&
                !_floor.CrossesDoor(other.Point, one.Point))
                return Span(node, other.Point, one.Point, Toward(node, p), group);
            return Straight(node, p, along, Toward(node, p), group);
        }

        // 3) junto de uma porta, paralela a ela (a barricada aponta para a porta)
        if (_floor.DoorNear(p, 1.0) is { Interior: true } close)
            return Straight(node, p, close.Door.Direction, (close.Foot - p).Unit, group);

        // 4) num canto
        if (_floor.Corner(p, NearWall) is { } corner &&
            _floor.Wall(p, NearWall) is { } nearest)
        {
            if (stakes)
            {
                var bisector = (corner.First.Inward + corner.Second.Inward).Unit;
                if (bisector != default)
                    return Straight(
                        node, ClearOf(node, corner.First, corner.Second, _floor.WallGap + 0.1), bisector.Perp,
                        bisector, group);
            }
            return Straight(
                node, ClearOf(node, corner.First, corner.Second, _floor.WallGap), nearest.Inward.Perp,
                nearest.Inward, group);
        }

        // 5) junto a uma parede, deitada junto dela
        if (_floor.Wall(p, NearWall) is { } wall)
        {
            var at = wall.Distance < _floor.WallGap ? Budgeted(node, wall.Point + wall.Inward * _floor.WallGap) : p;
            return Straight(node, at, wall.Inward.Perp, wall.Inward, group);
        }

        // 6) acompanhando uma cerca ou grade ao lado
        if (AlongNeighbour(p) is { } along2) return Straight(node, p, along2, Toward(node, p), group);

        // 7) numa fileira espaçada demais para se ligar, na linha da fileira
        if (SparseRow(node) is { } row) return Straight(node, p, row, Toward(node, p), group);

        // 8) paralela a uma porta perto
        if (_floor.DoorNear(p, 2.5) is { } door && Map.Visible(p, door.Foot))
            return Straight(node, p, door.Door.Direction, (door.Door.Middle - p).Unit, group);

        // 9) no meio do chão, no eixo da sala (a barricada de frente para quem vem)
        var theta = _floor.RoomAxis(p);
        if (stakes && _floor.Threat(p) is { } threat)
        {
            var snapped = threat;
            foreach (var candidate in (ReadOnlySpan<double>)[theta, theta + 90, theta + 180, theta + 270])
                if (BarrierMath.AngleBetween(threat, Vec2.FromAngle(candidate)) <= 25)
                    snapped = Vec2.FromAngle(candidate);
            return Straight(node, p, snapped.Perp, snapped, group);
        }
        // Num corredor largo sem ninguém à vista, a barricada de um clique ainda fica de través.
        if (stakes && _floor.SquarePassage(p, GratePassage) is { } hall)
            return Straight(node, p, hall.Direction, null, group);
        var axis = Vec2.FromAngle(theta);
        if (_floor.Wall(p, 6) is { } far && Math.Abs(far.Inward.Perp.Dot(axis.Perp)) >
            Math.Abs(far.Inward.Perp.Dot(axis)))
            axis = axis.Perp;
        return Straight(node, p, axis, null, group);
    }

    // Afasta o ponto das duas paredes de um canto até a folga pedida, andando no máximo o orçamento.
    private Vec2 ClearOf(BarNode node, WallSegment first, WallSegment second, double gap)
    {
        var moved = node.Anchor;
        foreach (var wall in (ReadOnlySpan<WallSegment>)[first, second])
        {
            var distance = Geo.DistanceToSegment(moved, wall.A, wall.B);
            if (distance < gap) moved += wall.Inward * (gap - distance);
        }
        return Budgeted(node, moved);
    }

    /// <summary>Um empurrão: no máximo 0,3 de onde a barra foi pintada.</summary>
    private Vec2 Budgeted(BarNode node, Vec2 wanted)
    {
        var from = node.Anchor;
        if (Vec2.Distance(node.Painted, wanted) > BarrierStraighten.Budget)
        {
            if (Vec2.Distance(node.Painted, from) >= BarrierStraighten.Budget) return from; // já andou o que podia
            wanted = node.Painted + (wanted - node.Painted).Unit * BarrierStraighten.Budget;
        }
        return Map.Visible(from, wanted) ? wanted : from;
    }

    private Vec2? AlongNeighbour(Vec2 p)
    {
        (Vec2 A, Vec2 B)? best = null;
        var closest = 1.2;
        foreach (var i in _segmentGrid.Near(p, 1.2))
        {
            var (a, b) = _segments[i];
            var d = Geo.DistanceToSegment(p, a, b);
            if (d >= closest - 1e-9 || Vec2.Distance(a, b) < 0.2) continue;
            var foot = Geo.ClosestOnSegment(p, a, b).Point;
            if (!Map.Visible(p, foot)) continue;
            closest = d;
            best = (a, b);
        }
        return best is { } s ? (s.B - s.A).Unit : null;
    }

    /// <summary>Barras sozinhas enfileiradas (a mais de 1,5 uma da outra) seguem a fileira.</summary>
    private Vec2? SparseRow(BarNode node)
    {
        List<BarNode> Around(BarNode center) => _lonelyGrid.Near(center.Anchor, 2.2)
            .Where(i => i != center.Id)
            .Select(i => _graph[i])
            .Where(other => other.Style == center.Style &&
                            Vec2.Distance(other.Anchor, center.Anchor) is > BarrierGraph.Reach and <= 2.2 &&
                            Map.Visible(center.Anchor, other.Anchor))
            .OrderBy(other => Vec2.Distance(other.Anchor, center.Anchor))
            .ThenBy(other => other.Anchor.X)
            .ThenBy(other => other.Anchor.Y)
            .ToList();
        static bool InLine(Vec2 a, Vec2 middle, Vec2 b) => BarrierMath.AngleBetween(a - middle, b - middle) >= 165;

        var near = Around(node);
        for (var i = 0; i < near.Count; i++)
            for (var j = i + 1; j < near.Count; j++)
                if (InLine(near[i].Anchor, node.Anchor, near[j].Anchor))
                    return (near[j].Anchor - near[i].Anchor).Unit;
        foreach (var next in near)
            if (Around(next).Any(far => far.Id != node.Id && InLine(node.Anchor, next.Anchor, far.Anchor)))
                return (next.Anchor - node.Anchor).Unit;
        return null;
    }

    /// <summary>Uma barra de um quadrado pelo ponto, encurtada ou encaixada nas paredes e portas.</summary>
    private BarRun Straight(BarNode node, Vec2 at, Vec2 direction, Vec2? face, int group)
    {
        var back = _floor.EndOf(at, -direction, 0.5);
        var front = _floor.EndOf(at, direction, 0.5);
        if (Vec2.Distance(back.Point, front.Point) < 0.3)
        {
            // Espremida: de través, se ali couber mais.
            BarrierEnd left = _floor.EndOf(at, -direction.Perp, 0.5), right = _floor.EndOf(at, direction.Perp, 0.5);
            if (Vec2.Distance(left.Point, right.Point) > Vec2.Distance(back.Point, front.Point))
                (back, front, direction) = (left, right, direction.Perp);
        }
        Vec2 a = back.Point, b = front.Point;
        if (Vec2.Distance(a, b) < 0.3)
        {
            // Não cabe nem assim (entre portas e objetos): um toco, sem entrar na rocha.
            a = OnFloor(at, -direction.Unit, 0.2);
            b = OnFloor(at, direction.Unit, 0.2);
        }
        node.At = at;
        node.Placed = true;
        var run = new BarRun
        {
            Group = group, FreeStart = !back.Built, FreeEnd = !front.Built, Face = face, Single = node,
        };
        run.Points.Add(new BarVertex(a, node.Style, null));
        run.Points.Add(new BarVertex(b, node.Style, null));
        return run;
    }

    // Um vão largo só é passagem quando segue bem mais comprido do que largo: um corredor, não uma
    // salinha que a grade partiria ao meio.
    private bool RunsOn(Vec2 at, Chord chord)
    {
        var need = chord.Width * 2;
        double Free(Vec2 direction) => Map.Raycast(at, direction, need)?.Distance ?? need;
        return Free(chord.Normal) + Free(-chord.Normal) >= need;
    }

    // Num corredor largo, uma barricada de um clique encosta na parede do lado em que foi pintada.
    private BarRun Against(BarNode node, Chord chord, int group)
    {
        var p = node.Anchor;
        var side = (p - chord.Middle).Dot(chord.Direction) < 0 ? chord.A : chord.B;
        var other = side == chord.A ? chord.B : chord.A;
        var reach = Math.Clamp(Vec2.Distance(side, p) + 0.5, BarricadePiece, chord.Width);
        return Span(node, side, side + (other - side).Unit * reach, Toward(node, chord.Middle), group);
    }

    // Anda até a distância dada, parando antes da parede.
    private Vec2 OnFloor(Vec2 from, Vec2 direction, double distance) =>
        Map.Raycast(from, direction, distance) is { } hit
            ? from + direction * Math.Max(0, hit.Distance - 0.001)
            : from + direction * distance;

    /// <summary>De uma parede à outra.</summary>
    private BarRun Span(BarNode node, Vec2 a, Vec2 b, Vec2? face, int group)
    {
        node.At = Geo.ClosestOnSegment(node.Anchor, a, b).Point;
        node.Placed = true;
        var run = new BarRun
        {
            Group = group, Face = face, Single = node,
            FreeStart = Map.DistanceToWall(a, 0.1) > 0.05, FreeEnd = Map.DistanceToWall(b, 0.1) > 0.05,
        };
        run.Points.Add(new BarVertex(a, node.Style, null));
        run.Points.Add(new BarVertex(b, node.Style, null));
        return run;
    }
}
