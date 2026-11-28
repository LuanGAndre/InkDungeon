namespace DungeonPainter.Core;

/// <summary>Uma barra pintada (ou várias no mesmo ponto): onde fica um poste.</summary>
internal sealed class BarNode
{
    public required int Id { get; init; }
    public required FenceStyle Style { get; init; }

    /// <summary>Onde foi pintada, já trazida para o chão e para fora das portas.</summary>
    public required Vec2 Anchor { get; set; }

    /// <summary>Onde foi pintada de fato: os empurrões contam a partir daqui.</summary>
    public required Vec2 Painted { get; set; }

    /// <summary>No fundo da rocha: fica no desenho, mas a arte não a pinta.</summary>
    public bool InRock { get; init; }

    public List<TrapEntry> Entries { get; } = [];
    public int Order => Entries[0].Order;

    public List<int> Links { get; } = [];
    public int Degree => Links.Count;

    /// <summary>O bloco de barras paralelas a que pertence; -1 se não for de um bloco.</summary>
    public int Panel { get; set; } = -1;

    /// <summary>Onde o poste ficou, depois que o trecho foi arrumado.</summary>
    public Vec2 At { get; set; }

    /// <summary>A posição já foi decidida por um trecho: os outros que passam aqui partem dela.</summary>
    public bool Placed { get; set; }
}

/// <summary>
/// Quem se liga com quem. Primeiro, os blocos apertados viram painéis; depois cada arraste vira uma
/// linha na ordem em que foi pintado; o resto se liga pelos vizinhos mais próximos, sem virar mais
/// de 120 graus, sem cruzar nem passar por cima de outra barra, e fechando a volta quando as pontas
/// se encontram. Por fim, ramos em T e emendas entre tipos diferentes.
/// </summary>
internal sealed class BarrierGraph
{
    /// <summary>Barras mais afastadas que isto nunca se ligam: é um portão.</summary>
    public const double Reach = 1.5;

    private const double Slack = 1e-3;
    private const double SameSpot = 0.4;   // mais juntas que isto são o mesmo poste
    private const double CrossReach = 1.3; // entre tipos diferentes, só quem está bem junto
    private const double Crowd = 1.3;      // vizinhança de um bloco apertado

    private readonly BarrierFloor _floor;
    private readonly List<BarNode> _nodes = [];
    private readonly BarrierGrid _nodeGrid = new(1.5);
    private readonly BarrierGrid _linkGrid = new(1.5);
    private readonly List<(int A, int B)> _links = [];
    private readonly List<int> _parent = [];
    private readonly List<List<double>> _lengths = []; // por grupo: comprimentos das ligações
    private readonly List<int> _sizes = [];
    private readonly List<List<int>> _panels = [];
    private readonly SortedDictionary<int, List<int>> _strokes = []; // arraste -> nós, na ordem pintada
    private List<int>[] _near = [];

    private BarrierGraph(BarrierFloor floor) => _floor = floor;

    public IReadOnlyList<BarNode> Nodes => _nodes;
    public IReadOnlyList<List<int>> Panels => _panels;
    public BarNode this[int id] => _nodes[id];

    public static FenceStyle StyleOf(TrapBehavior behavior) => behavior switch
    {
        TrapBehavior.Grate => FenceStyle.Grate,
        TrapBehavior.Barricade => FenceStyle.Stakes,
        _ => FenceStyle.Spikes,
    };

    public static BarrierGraph Build(BarrierFloor floor, IReadOnlyList<TrapEntry> entries)
    {
        var graph = new BarrierGraph(floor);
        graph.CreateNodes(entries);
        var candidates = graph.Candidates();
        graph.FindPanels(candidates);
        graph.LinkStrokes();

        var same = candidates.Where(c => graph[c.A].Style == graph[c.B].Style).ToList();
        graph.Join(same);
        graph.Tee(same);

        // Entre tipos diferentes: uma fileira misturada continua sendo uma linha só. No mesmo ponto
        // (um tipo pintado em cima do outro), cada um fica por si.
        var mixed = candidates
            .Where(c => graph[c.A].Style != graph[c.B].Style && c.D >= SameSpot && c.D <= CrossReach + Slack)
            .ToList();
        graph.Join(mixed);
        graph.Tee(mixed);
        return graph;
    }

    // ---------- Nós ----------

    private void CreateNodes(IReadOnlyList<TrapEntry> entries)
    {
        var last = new Dictionary<int, Vec2>(); // arraste -> a barra anterior
        var spots = new BarrierGrid(1.5);       // onde cada nó começou
        var settled = new List<Vec2>();         // por nó: a soma das posições juntadas nele
        foreach (var entry in entries)
        {
            var style = StyleOf(entry.Behavior!.Value);
            var (at, rock) = Settle(entry.At, style, last.TryGetValue(entry.Stroke, out var previous) ? previous : null);
            last[entry.Stroke] = entry.At;

            BarNode? node = null;
            var closest = SameSpot;
            foreach (var i in spots.Near(at, SameSpot))
            {
                var other = _nodes[i];
                var distance = Vec2.Distance(other.Anchor, at);
                if (other.Style != style || other.InRock != rock || distance >= closest) continue;
                node = other;
                closest = distance;
            }
            if (node is null)
            {
                node = new BarNode
                {
                    Id = _nodes.Count, Style = style, Anchor = at, Painted = entry.At, InRock = rock, At = at,
                };
                _nodes.Add(node);
                spots.Add(node.Id, at);
                settled.Add(at);
                _parent.Add(node.Id);
                _lengths.Add([]);
                _sizes.Add(1);
            }
            else settled[node.Id] += at;
            node.Entries.Add(entry);

            if (!_strokes.TryGetValue(entry.Stroke, out var stroke)) _strokes[entry.Stroke] = stroke = [];
            if (stroke.Count == 0 || stroke[^1] != node.Id) stroke.Add(node.Id);
        }

        foreach (var node in _nodes)
        {
            if (node.Entries.Count > 1 && !node.InRock) Center(node, settled[node.Id] / node.Entries.Count);
            _nodeGrid.Add(node.Id, node.Anchor);
        }
    }

    // Várias barras no mesmo lugar: o poste fica no meio delas, para nenhuma ficar longe dele.
    private void Center(BarNode node, Vec2 middle)
    {
        if (!_floor.Map.IsFloor(middle) || !_floor.Map.Visible(node.Anchor, middle) ||
            _floor.DoorNear(middle, BarrierFloor.DoorKeepOff(node.Style) - 1e-6) is { Interior: true }) return;
        node.Anchor = node.At = middle;
        node.Painted = BarrierMath.Centroid(node.Entries.Select(e => e.At).ToList());
    }

    /// <summary>Traz para o chão o que ficou um pouco na rocha e tira de cima das portas.</summary>
    private (Vec2 At, bool InRock) Settle(Vec2 at, FenceStyle style, Vec2? previous)
    {
        var map = _floor.Map;
        if (!map.IsFloor(at))
        {
            if ((map.MoveOntoFloor(at, 0.2, 0.55) ?? map.MoveOntoFloor(at, 0.03, 0.55)) is { } moved) at = moved;
            else return (at, true);
        }
        else if (map.DistanceToWall(at, 0.04) < 0.04 && map.MoveOntoFloor(at, 0.05, 0.1) is { } off)
        {
            at = off; // na linha da parede: só o bastante para ficar no chão
        }
        return (AwayFromDoor(at, style, previous), false);
    }

    /// <summary>Nunca em cima de uma porta: vai para o lado em que foi pintada.</summary>
    private Vec2 AwayFromDoor(Vec2 at, FenceStyle style, Vec2? previous)
    {
        var keep = BarrierFloor.DoorKeepOff(style);
        if (_floor.DoorNear(at, keep - 1e-6) is not { Interior: true } near) return at;

        var normal = near.Door.Normal;
        var offset = (at - near.Foot).Dot(normal);
        var side = Math.Sign(offset);
        if (Math.Abs(offset) < 0.03)
            side = previous is { } p && Math.Abs((p - near.Foot).Dot(normal)) > 0.05
                ? Math.Sign((p - near.Foot).Dot(normal))
                : 1;
        foreach (var s in (ReadOnlySpan<int>)[side, -side])
        {
            var moved = near.Foot + normal * (s * keep);
            if (_floor.Map.IsFloor(moved) && _floor.Map.Visible(near.Foot + normal * (s * 0.05), moved)) return moved;
        }
        return at;
    }

    // ---------- Vizinhança ----------

    /// <summary>Os pares que podem se ligar, do mais perto ao mais longe (empates pelo lugar).</summary>
    private List<(double D, int A, int B)> Candidates()
    {
        _near = new List<int>[_nodes.Count];
        for (var i = 0; i < _nodes.Count; i++) _near[i] = [];

        var pairs = new List<(double D, int A, int B)>();
        foreach (var a in _nodes)
        {
            if (a.InRock) continue;
            foreach (var j in _nodeGrid.Near(a.Anchor, Reach + Slack))
            {
                if (j <= a.Id) continue;
                var b = _nodes[j];
                var d = Vec2.Distance(a.Anchor, b.Anchor);
                if (b.InRock || d > Reach + Slack || !_floor.Reaches(a.Anchor, b.Anchor)) continue;
                pairs.Add((d, a.Id, b.Id));
                _near[a.Id].Add(b.Id);
                _near[b.Id].Add(a.Id);
            }
        }

        static (double, double, double, double) Key(Vec2 p, Vec2 q) =>
            p.X < q.X || (p.X == q.X && p.Y <= q.Y) ? (p.X, p.Y, q.X, q.Y) : (q.X, q.Y, p.X, p.Y);

        return pairs
            .OrderBy(c => Math.Round(c.D, 4))
            .ThenBy(c => Key(_nodes[c.A].Anchor, _nodes[c.B].Anchor))
            .ThenBy(c => c.A)
            .ThenBy(c => c.B)
            .ToList();
    }

    // ---------- Blocos ----------

    private void FindPanels(List<(double D, int A, int B)> candidates)
    {
        var parent = Enumerable.Range(0, _nodes.Count).ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        foreach (var (_, a, b) in candidates)
            if (_nodes[a].Style == _nodes[b].Style) parent[Root(a)] = Root(b);

        var groups = _nodes.Where(n => !n.InRock).GroupBy(n => Root(n.Id)).Select(g => g.Select(n => n.Id).ToList());
        var strokesOf = new Dictionary<int, List<List<int>>>();
        foreach (var stroke in _strokes.Values)
        {
            foreach (var part in stroke.Where(i => !_nodes[i].InRock).GroupBy(Root))
            {
                if (!strokesOf.TryGetValue(part.Key, out var list)) strokesOf[part.Key] = list = [];
                list.Add(part.Distinct().ToList());
            }
        }

        foreach (var group in groups)
        {
            if (group.Count < 3) continue;
            FindPanels(group, strokesOf.GetValueOrDefault(Root(group[0])) ?? []);
        }
    }

    private void FindPanels(List<int> group, List<List<int>> strokes)
    {
        var crowded = group.Where(IsCrowded).ToHashSet();

        // Um arraste comprido, quase todo em linha, continua cerca mesmo encostado num bloco.
        var rest = group.ToHashSet();
        foreach (var stroke in strokes)
            if (stroke.Count >= 4 && 2 * stroke.Count(crowded.Contains) < stroke.Count) rest.ExceptWith(stroke);
        var members = group.Where(rest.Contains).ToList();
        if (members.Count < 3) return;

        var points = members.Select(i => _nodes[i].Anchor).ToList();
        if (members.Count >= 4 && 2 * members.Count(crowded.Contains) >= members.Count &&
            BarrierMath.Thickness(points) > 0.6 && !BarrierMath.IsRingLike(points) && !ChestAtHeart(points))
        {
            // Só o miolo apertado e quem está encostado nele.
            var core = members.Where(i => crowded.Contains(i) || _near[i].Any(j =>
                crowded.Contains(j) && rest.Contains(j) && _nodes[j].Style == _nodes[i].Style &&
                Vec2.Distance(_nodes[i].Anchor, _nodes[j].Anchor) <= Crowd + Slack)).ToList();
            foreach (var cluster in Clusters(core, Crowd))
                if (cluster.Count >= 3 && BarrierMath.Thickness(cluster.Select(i => _nodes[i].Anchor).ToList()) > 0.45)
                    AddPanel(cluster);
            return;
        }

        if (IsClump(members, strokes) || IsJumble(members, strokes))
        {
            AddPanel(members);
            return;
        }

        // Um nó apertado continua um bloco mesmo quando muitas barras mais longe, na mesma cadeia,
        // fazem dele menos da metade do grupo.
        foreach (var knot in Clusters(members.Where(crowded.Contains).ToList(), Crowd))
        {
            var knotPoints = knot.Select(i => _nodes[i].Anchor).ToList();
            // só o que é compacto (uma junção em T de barras a 1 uma da outra mede uns 2)
            if (knot.Count < 4 || BarrierMath.Diameter(knotPoints) > 1.5 || BarrierMath.Thickness(knotPoints) <= 0.6 ||
                BarrierMath.IsRingLike(knotPoints) || ChestAtHeart(knotPoints)) continue;
            // um vizinho de dois nós entra num bloco só
            var core = members.Where(i => knot.Contains(i) || _nodes[i].Panel < 0 && _near[i].Any(j =>
                knot.Contains(j) && _nodes[j].Style == _nodes[i].Style &&
                Vec2.Distance(_nodes[i].Anchor, _nodes[j].Anchor) <= Crowd + Slack)).ToList();
            AddPanel(core);
        }
    }

    /// <summary>
    /// Um punhado de cliques sem forma, com ao menos uma barra cercada de outras por todos os lados
    /// (anéis, linhas e Ls nunca têm): ligar pelos vizinhos daria um emaranhado, então vira um bloco.
    /// </summary>
    private bool IsJumble(List<int> members, List<List<int>> strokes)
    {
        // Só num punhado: num desenho grande, um nó apertado não pode virar tudo um bloco.
        if (members.Count is < 5 or > 12 || strokes.Any(s => s.Count >= 3)) return false;
        var points = members.Select(i => _nodes[i].Anchor).ToList();
        var (_, _, major, minor) = BarrierMath.Pca(points);
        if (major >= 2.2 * Math.Max(minor, 1e-6)) return false;

        var set = members.ToHashSet();
        var surrounded = members.Any(i =>
        {
            var angles = _near[i].Where(set.Contains)
                .Select(j => (_nodes[j].Anchor - _nodes[i].Anchor).AngleDeg).Order().ToList();
            if (angles.Count < 4) return false;
            var gap = angles[0] + 360 - angles[^1];
            for (var k = 1; k < angles.Count; k++) gap = Math.Max(gap, angles[k] - angles[k - 1]);
            return gap <= 150;
        });
        return surrounded && !ChestAtHeart(points);
    }

    /// <summary>
    /// Um nó apertado: três ou mais vizinhos a até 1,3, e não enfileirados (em linhas e quinas os
    /// vizinhos ficam numa reta só).
    /// </summary>
    private bool IsCrowded(int id)
    {
        var node = _nodes[id];
        var around = _near[id].Where(j => _nodes[j].Style == node.Style &&
                                          Vec2.Distance(node.Anchor, _nodes[j].Anchor) <= Crowd + Slack)
            .Select(j => _nodes[j].Anchor).ToList();
        if (around.Count < 3) return false;
        around.Add(node.Anchor);
        return BarrierMath.Thickness(around) > 0.5;
    }

    /// <summary>Um punhado de três a seis barras juntas, sem forma clara: vira um bloco de barras paralelas.</summary>
    private bool IsClump(List<int> members, List<List<int>> strokes)
    {
        if (members.Count is < 3 or > 6) return false;
        // Um arraste único com tudo é uma forma desenhada (um L, uma voltinha).
        if (strokes.Any(s => s.Count >= 3 && members.All(s.Contains))) return false;

        var points = members.Select(i => _nodes[i].Anchor).ToList();
        if (BarrierMath.Diameter(points) > 1.8) return false;
        var (_, _, major, minor) = BarrierMath.Pca(points);
        if (major >= (members.Count >= 4 ? 3.5 : 2) * Math.Max(minor, 1e-6)) return false;
        if (major >= 2 * Math.Max(minor, 1e-6) && IsDeliberatePath(points)) return false;
        return !BarrierMath.IsCleanL(points) && !BarrierMath.IsRingLike(points) &&
               !_floor.ChestInside(BarrierMath.Hull(points));
    }

    // Um caminho desenhado de propósito: a árvore mais curta é uma linha que curva para um lado só,
    // sem virar bruscamente, ou que tem uma única quina limpa (um L apertado).
    private static bool IsDeliberatePath(IReadOnlyList<Vec2> points)
    {
        var links = Enumerable.Range(0, points.Count).Select(_ => new List<int>()).ToArray();
        var inside = new List<int> { 0 };
        while (inside.Count < points.Count)
        {
            var best = (A: -1, B: -1, D: double.MaxValue);
            foreach (var a in inside)
                for (var b = 0; b < points.Count; b++)
                {
                    if (inside.Contains(b)) continue;
                    var d = Vec2.Distance(points[a], points[b]);
                    if (d < best.D - 1e-9) best = (a, b, d);
                }
            links[best.A].Add(best.B);
            links[best.B].Add(best.A);
            inside.Add(best.B);
        }
        if (links.Any(l => l.Count > 2)) return false;
        var path = new List<int> { Array.FindIndex(links, l => l.Count == 1) };
        var previous = -1;
        while (path.Count < points.Count)
        {
            var next = links[path[^1]].First(n => n != previous);
            previous = path[^1];
            path.Add(next);
        }
        var turns = Enumerable.Range(1, path.Count - 2)
            .Select(i => Geo.Turn(points[path[i - 1]], points[path[i]], points[path[i + 1]])).ToList();
        var corners = turns.Count(t => Math.Abs(t) is >= 60 and <= 120);
        if (corners == 1 && turns.All(t => Math.Abs(t) <= 25 || Math.Abs(t) is >= 60 and <= 120)) return true;
        return turns.All(t => Math.Abs(t) <= 65) && (turns.All(t => t >= -10) || turns.All(t => t <= 10));
    }

    /// <summary>Um bloco em volta de um baú é uma jaula, não um painel por cima dele.</summary>
    private bool ChestAtHeart(IReadOnlyList<Vec2> points)
    {
        var hull = BarrierMath.Hull(points);
        if (!_floor.ChestInside(hull)) return false;
        // Só vale se o miolo estiver vazio: ninguém perto do meio.
        var center = BarrierMath.Centroid(points);
        return points.All(p => Vec2.Distance(p, center) > 0.6);
    }

    private IEnumerable<List<int>> Clusters(List<int> members, double reach)
    {
        var left = members.ToHashSet();
        foreach (var start in members)
        {
            if (!left.Remove(start)) continue;
            var cluster = new List<int> { start };
            for (var k = 0; k < cluster.Count; k++)
                foreach (var j in _near[cluster[k]])
                    if (Vec2.Distance(_nodes[cluster[k]].Anchor, _nodes[j].Anchor) <= reach + Slack && left.Remove(j))
                        cluster.Add(j);
            cluster.Sort();
            yield return cluster;
        }
    }

    private void AddPanel(List<int> members)
    {
        foreach (var id in members) _nodes[id].Panel = _panels.Count;
        _panels.Add(members);
    }

    // ---------- Ligações ----------

    private void LinkStrokes()
    {
        foreach (var stroke in _strokes.Values)
        {
            for (var i = 1; i < stroke.Count; i++)
            {
                BarNode a = _nodes[stroke[i - 1]], b = _nodes[stroke[i]];
                if (a.Id == b.Id || a.Style != b.Style || a.InRock || b.InRock || a.Panel >= 0 || b.Panel >= 0 ||
                    a.Degree >= 2 || b.Degree >= 2 || a.Links.Contains(b.Id) ||
                    Vec2.Distance(a.Anchor, b.Anchor) > Reach + Slack || !_floor.Reaches(a.Anchor, b.Anchor))
                    continue;
                if (Find(a.Id) == Find(b.Id) && _sizes[Find(a.Id)] < 4) continue;
                Link(a.Id, b.Id);
            }
        }
    }

    /// <summary>Emenda pontas, das ligações mais curtas às mais longas.</summary>
    private void Join(List<(double D, int A, int B)> candidates)
    {
        foreach (var (d, ia, ib) in candidates)
        {
            BarNode a = _nodes[ia], b = _nodes[ib];
            if (a.Panel >= 0 || b.Panel >= 0 || a.Degree >= 2 || b.Degree >= 2 || a.Links.Contains(ib)) continue;
            double turnA = Turn(a, b), turnB = Turn(b, a);
            if (turnA > 120.5 || turnB > 120.5) continue;

            int rootA = Find(ia), rootB = Find(ib);
            if (rootA == rootB)
            {
                if (!ClosesRing(a, b, d, turnA, turnB)) continue;
            }
            else if (turnA >= 60 && turnB >= 60 && _sizes[rootA] >= 3 && _sizes[rootB] >= 3 &&
                     d > Math.Max(1.2, 1.35 * Median(rootA, rootB)))
            {
                continue; // duas fileiras paralelas não viram um U
            }
            if (Crosses(a, b) || PassesOverNode(a, b)) continue;
            Link(ia, ib);
        }
    }

    /// <summary>Quanto a linha vira em <paramref name="from"/> se ela seguir até <paramref name="to"/>.</summary>
    private double Turn(BarNode from, BarNode to) => from.Degree == 0
        ? 0
        : BarrierMath.AngleBetween(from.Anchor - _nodes[from.Links[0]].Anchor, to.Anchor - from.Anchor);

    private double Median(int rootA, int rootB)
    {
        var all = _lengths[rootA].Concat(_lengths[rootB]).Order().ToList();
        return all.Count == 0 ? 1 : all[(all.Count - 1) / 2];
    }

    /// <summary>
    /// Fecha a volta com quatro barras ou mais, quando as pontas estão a até 1,25 (ou até 1,5 se o
    /// desenho já deu quase a volta toda e as pontas se apontam) e o contorno não se cruza.
    /// </summary>
    private bool ClosesRing(BarNode a, BarNode b, double d, double turnA, double turnB)
    {
        if (d > Reach + Slack) return false;
        var path = Walk(a);
        if (path.Count < 4 || path[^1] != b.Id) return false;
        var loop = path.Select(i => _nodes[i].Anchor).ToList();
        if (d > 1.25 + Slack)
        {
            if (turnA > 100 || turnB > 100) return false;
            var turning = 0.0;
            for (var i = 1; i + 1 < loop.Count; i++) turning += Geo.Turn(loop[i - 1], loop[i], loop[i + 1]);
            if (Math.Abs(turning) < 200) return false;
        }
        return BarrierMath.IsSimple(loop) && Math.Abs(Geo.SignedArea(loop)) >= 0.6;
    }

    /// <summary>De uma ponta até a outra, num trecho sem ramos.</summary>
    private List<int> Walk(BarNode start)
    {
        var path = new List<int> { start.Id };
        var previous = -1;
        var current = start;
        while (path.Count <= _nodes.Count)
        {
            var next = -1;
            foreach (var n in current.Links)
                if (n != previous) next = n;
            if (next < 0 || next == start.Id) break;
            path.Add(next);
            previous = current.Id;
            current = _nodes[next];
        }
        return path;
    }

    /// <summary>Ramos em T (e o quarto braço de um cruzamento).</summary>
    private void Tee(List<(double D, int A, int B)> candidates)
    {
        foreach (var (d, a, b) in candidates)
            if (!TryTee(_nodes[a], _nodes[b], d)) TryTee(_nodes[b], _nodes[a], d);
    }

    private bool TryTee(BarNode stem, BarNode trunk, double d)
    {
        if (stem.Panel >= 0 || trunk.Panel >= 0 || stem.Degree > 1 || trunk.Degree is < 2 or > 3 ||
            stem.Links.Contains(trunk.Id)) return false;
        // O ramo tem de apontar para o tronco: a ponta de uma fileira paralela não vira T.
        if (stem.Degree == 1 && Turn(stem, trunk) > 45) return false;
        if (stem.Degree == 0 && d > 1.25 + Slack) return false;

        var toStem = stem.Anchor - trunk.Anchor;
        var angles = trunk.Links.Select(n => BarrierMath.AngleBetween(toStem, _nodes[n].Anchor - trunk.Anchor)).ToList();
        if (trunk.Degree == 2)
        {
            if (angles.Any(x => x < 69.5)) return false;
        }
        else
        {
            var (i, j) = MostOpposite(trunk);
            var k = 3 - i - j;
            if (angles[k] < 150 || angles[i] < 60 || angles[j] < 60) return false;
        }
        if (Find(stem.Id) == Find(trunk.Id) && Hops(stem.Id, trunk.Id, 4) < 4) return false;
        if (Crosses(stem, trunk) || PassesOverNode(stem, trunk)) return false;
        Link(stem.Id, trunk.Id);
        return true;
    }

    /// <summary>As duas ligações de um nó que mais seguem em frente (posições em Links).</summary>
    public (int First, int Second) MostOpposite(BarNode node)
    {
        var best = (0, 1, -1.0);
        for (var i = 0; i < node.Links.Count; i++)
            for (var j = i + 1; j < node.Links.Count; j++)
            {
                var angle = BarrierMath.AngleBetween(
                    _nodes[node.Links[i]].Anchor - node.Anchor, _nodes[node.Links[j]].Anchor - node.Anchor);
                if (angle > best.Item3 + 1e-6) best = (i, j, angle);
            }
        return (best.Item1, best.Item2);
    }

    private int Hops(int from, int to, int limit)
    {
        var frontier = new List<int> { from };
        var seen = new HashSet<int> { from };
        for (var hop = 1; hop < limit && frontier.Count > 0; hop++)
        {
            var next = new List<int>();
            foreach (var n in frontier)
                foreach (var m in _nodes[n].Links)
                {
                    if (m == to) return hop;
                    if (seen.Add(m)) next.Add(m);
                }
            frontier = next;
        }
        return limit;
    }

    private bool Crosses(BarNode a, BarNode b)
    {
        foreach (var i in _linkGrid.Near(a.Anchor, b.Anchor, 0.05))
        {
            var (c, d) = _links[i];
            if (c == a.Id || c == b.Id || d == a.Id || d == b.Id) continue;
            if (Geo.SegmentsCross(a.Anchor, b.Anchor, _nodes[c].Anchor, _nodes[d].Anchor)) return true;
        }
        return false;
    }

    /// <summary>Se há outra barra no meio do caminho: é com ela que a ligação deve ser.</summary>
    private bool PassesOverNode(BarNode a, BarNode b)
    {
        foreach (var i in _nodeGrid.Near(a.Anchor, b.Anchor, 0.3))
        {
            var c = _nodes[i];
            if (c.Id == a.Id || c.Id == b.Id || c.InRock) continue;
            var (foot, t) = Geo.ClosestOnSegment(c.Anchor, a.Anchor, b.Anchor);
            if (t is > 0.15 and < 0.85 && Vec2.Distance(foot, c.Anchor) < 0.3) return true;
        }
        return false;
    }

    private void Link(int a, int b)
    {
        _nodes[a].Links.Add(b);
        _nodes[b].Links.Add(a);
        _links.Add((a, b));
        _linkGrid.Add(_links.Count - 1, _nodes[a].Anchor, _nodes[b].Anchor);

        var length = Vec2.Distance(_nodes[a].Anchor, _nodes[b].Anchor);
        int rootA = Find(a), rootB = Find(b);
        if (rootA != rootB)
        {
            if (_sizes[rootA] < _sizes[rootB]) (rootA, rootB) = (rootB, rootA);
            _parent[rootB] = rootA;
            _sizes[rootA] += _sizes[rootB];
            _lengths[rootA].AddRange(_lengths[rootB]);
            _lengths[rootB] = [];
        }
        _lengths[rootA].Add(length);
    }

    private int Find(int i)
    {
        while (_parent[i] != i) i = _parent[i] = _parent[_parent[i]];
        return i;
    }

    /// <summary>Os grupos ligados (fora dos blocos e da rocha), na ordem em que foram pintados.</summary>
    public List<List<int>> Components() => _nodes
        .Where(n => !n.InRock && n.Panel < 0)
        .GroupBy(n => Find(n.Id))
        .Select(g => g.Select(n => n.Id).ToList())
        .OrderBy(g => g.Min(i => _nodes[i].Order))
        .ToList();
}
