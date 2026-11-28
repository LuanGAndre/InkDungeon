namespace DungeonPainter.Core;

/// <summary>As portas e os trechos de cerca já postos, num quadriculado: quem não pode atravessá-los.</summary>
internal sealed class AreaBarriers
{
    private const double Bucket = 2;
    private const double NearAnchor = 1.5;  // só uma âncora a esta distância diz de que lado a área fica
    private const double CutDepth = 1.2;    // mais fundo que isto nenhuma área chega

    private const double DividingLength = 1.8; // uma cerca deste comprimento já separa um lado do outro

    private readonly List<(Vec2 A, Vec2 B, bool Door, bool Cuts)> _segments = [];
    private readonly Dictionary<(int, int), List<int>> _buckets = [];

    public AreaBarriers(PlacementContext context)
    {
        foreach (var door in context.Doors) Add(door.Chord.A, door.Chord.B, true, true);
        foreach (var fence in context.Pieces.OfType<FencePiece>())
            foreach (var run in fence.Runs)
            {
                var divides = Divides(context.Map, run);
                var count = run.Closed ? run.Points.Count : run.Points.Count - 1;
                for (var i = 0; i < count; i++)
                    Add(run.Points[i], run.Points[(i + 1) % run.Points.Count], false, divides);
            }
    }

    /// <summary>
    /// Se a cerca separa mesmo o chão: fechada, comprida ou de parede a parede. Uma barra sozinha não
    /// recorta a poça ao lado (a poça passa por baixo dela), só não une o que está dos dois lados.
    /// </summary>
    private static bool Divides(FloorMap map, FenceRun run)
    {
        if (run.Closed) return true;
        if (run.Points.Count < 2) return false;
        var length = 0.0;
        for (var i = 1; i < run.Points.Count; i++) length += Vec2.Distance(run.Points[i - 1], run.Points[i]);
        bool AtWall(Vec2 end) => !map.IsFloor(end) || map.DistanceToWall(end, 0.4) <= 0.3;
        return length >= DividingLength || (AtWall(run.Points[0]) && AtWall(run.Points[^1]));
    }

    private void Add(Vec2 a, Vec2 b, bool door, bool cuts)
    {
        var index = _segments.Count;
        _segments.Add((a, b, door, cuts));
        foreach (var key in Keys(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)))
        {
            if (!_buckets.TryGetValue(key, out var list)) _buckets[key] = list = [];
            list.Add(index);
        }
    }

    private static IEnumerable<(int, int)> Keys(double left, double top, double right, double bottom)
    {
        for (var y = (int)Math.Floor(top / Bucket); y <= (int)Math.Floor(bottom / Bucket); y++)
            for (var x = (int)Math.Floor(left / Bucket); x <= (int)Math.Floor(right / Bucket); x++)
                yield return (x, y);
    }

    private SortedSet<int> Near(double left, double top, double right, double bottom)
    {
        var found = new SortedSet<int>();
        if (_segments.Count == 0) return found;
        foreach (var key in Keys(left, top, right, bottom))
            if (_buckets.TryGetValue(key, out var list))
                found.UnionWith(list);
        return found;
    }

    /// <summary>Se o segmento atravessa uma porta ou uma cerca.</summary>
    public bool Crosses(Vec2 a, Vec2 b)
    {
        if (_segments.Count == 0) return false;
        foreach (var i in Near(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)))
            if (Geo.SegmentsCross(a, b, _segments[i].A, _segments[i].B))
                return true;
        return false;
    }

    /// <summary>A porta mais perto do ponto, até a distância dada.</summary>
    public (Vec2 A, Vec2 B)? DoorNear(Vec2 at, double reach)
    {
        (Vec2, Vec2)? best = null;
        var distance = reach;
        foreach (var i in Near(at.X - reach, at.Y - reach, at.X + reach, at.Y + reach))
        {
            var (a, b, door, _) = _segments[i];
            if (!door || Geo.DistanceToSegment(at, a, b) is var d && d > distance) continue;
            distance = d;
            best = (a, b);
        }
        return best;
    }

    /// <summary>
    /// As faixas aonde uma área destes pontos não vai: do outro lado de cada porta ou cerca ao lado
    /// dela. A faixa só tem o comprimento da porta ou do trecho, então o que dá a volta numa ponta
    /// solta de cerca continua. Com pontos dos dois lados (ou em cima da linha), nada é cortado.
    /// </summary>
    /// <param name="doorMargin">Quanto antes da linha da porta a área para.</param>
    public List<AreaPrimitive> Cuts(IReadOnlyList<Vec2> anchors, double doorMargin = 0.02, bool fences = true)
    {
        var cuts = new List<AreaPrimitive>();
        if (_segments.Count == 0 || anchors.Count == 0) return cuts;
        double left = anchors.Min(p => p.X), top = anchors.Min(p => p.Y);
        double right = anchors.Max(p => p.X), bottom = anchors.Max(p => p.Y);
        foreach (var i in Near(left - NearAnchor, top - NearAnchor, right + NearAnchor, bottom + NearAnchor))
        {
            var (a, b, door, cutting) = _segments[i];
            if (!cutting || (!door && !fences)) continue;
            var direction = (b - a).Unit;
            if (direction == default) continue;
            var normal = direction.Perp;
            var tolerance = door ? 0.02 : 0.15;
            int side = 0, other = 0;
            foreach (var p in anchors)
            {
                if (Geo.DistanceToSegment(p, a, b) > NearAnchor) continue;
                var offset = (p - a).Dot(normal);
                if (Math.Abs(offset) <= tolerance) continue;
                if (offset > 0) side++;
                else other++;
            }
            if ((side == 0) == (other == 0)) continue; // ninguém por perto, ou gente dos dois lados
            var kept = side > 0 ? 1 : -1;
            var margin = door ? doorMargin : 0.02;
            var length = Vec2.Distance(a, b) + (door ? 0.2 : 0.12);
            var center = Vec2.Lerp(a, b, 0.5) - normal * (kept * (CutDepth / 2 - margin));
            cuts.Add(AreaPrimitive.Box(center, length, CutDepth, direction.AngleDeg));
        }
        return cuts;
    }
}

/// <summary>O que as áreas precisam saber do mapa e do que já foi posto.</summary>
internal sealed class AreaScene
{
    public AreaScene(PlacementContext context)
    {
        Context = context;
        Barriers = new AreaBarriers(context);
        // Rente à parede, o que fica por baixo dela entra um pouco sob a faixa, e a beirada aparece.
        Under = Math.Clamp(context.WallHalf - 0.04, 0.07, 0.19);
        // O véu (gás, teia) é pintado por cima das paredes: para na face delas.
        Veil = Math.Max(0.08, context.WallHalf - 0.015);

        var obstacles = context.Solids
            .Where((_, i) => !context.IsLow(i))
            .Select(s => AreaPrimitive.Box(s.Center, s.Width + 0.1, s.Height + 0.1, s.AngleDeg))
            .ToList();
        foreach (var piece in context.Pieces)
        {
            if (piece is StairsPiece stairs)
                obstacles.Add(AreaPrimitive.Box(stairs.Center, stairs.Width + 0.1, stairs.Height + 0.1, stairs.AngleDeg));
            else if (piece is PitPiece pit)
                obstacles.AddRange(pit.Flat.SelectMany(f => f.Contours)
                    .Where(c => c.Count >= 3)
                    .Select(AreaPrimitive.Polygon));
        }
        Obstacles = obstacles;
    }

    public PlacementContext Context { get; }
    public FloorMap Map => Context.Map;
    public double WallHalf => Context.WallHalf;
    public double Under { get; }
    public double Veil { get; }
    public AreaBarriers Barriers { get; }

    /// <summary>
    /// Escadas, fossos e o que já ocupa o chão (<see cref="PlacementContext.Solids"/>, menos cercas e
    /// guilhotinas, que ficam por cima): poças e espinhos
    /// não passam por cima.
    /// </summary>
    public IReadOnlyList<AreaPrimitive> Obstacles { get; }

    /// <summary>
    /// O eixo das paredes em volta (<see cref="PlacementContext.RoomAxis"/>). No meio de uma sala grande,
    /// sem parede a 4 quadrados, procura mais longe, para uma sala inclinada não ganhar o eixo da imagem.
    /// </summary>
    public double Axis(Vec2 at)
    {
        var wall = Map.DistanceToWall(at, 12);
        return wall < 3.5 ? Context.RoomAxis(at) : Map.Alignment(at, wall + 2.5);
    }

    /// <summary>A folga até a parede (até 1,6); zero fora do chão.</summary>
    public double Clearance(Vec2 at) => Map.IsFloor(at) ? Map.DistanceToWall(at, 1.6) : 0;

    /// <summary>Chão o caminho todo, sem porta nem cerca no meio.</summary>
    public bool Linked(Vec2 a, double clearanceA, Vec2 b, double clearanceB) =>
        !Barriers.Crosses(a, b) &&
        // Um disco sem parede em volta de um dos dois que alcança o outro dispensa a conta.
        (Math.Max(clearanceA, clearanceB) > Vec2.Distance(a, b) + 0.01 || Map.Visible(a, b));

    public bool Linked(Vec2 a, Vec2 b) => Linked(a, Clearance(a), b, Clearance(b));
}

/// <summary>Como um grupo se espalha: sozinho, em linha, em volta de algo ou enchendo uma área.</summary>
internal enum AreaForm
{
    Single,
    Line,
    Ring,
    Blob,
}

/// <summary>Armadilhas do mesmo tipo que formam uma área ou uma marca.</summary>
internal sealed class AreaGroup
{
    /// <summary>Até quanto dentro da rocha um objeto ainda é puxado para o chão.</summary>
    private const double Nudge = 0.5;

    private IReadOnlyList<SketchItem>? _items;

    public required TrapProfile Profile { get; init; }

    /// <summary>Na ordem de pintura.</summary>
    public required IReadOnlyList<TrapEntry> Entries { get; init; }

    /// <summary>Onde cada um está (puxado para o chão, se estava na beirada da rocha).</summary>
    public required IReadOnlyList<Vec2> Points { get; init; }

    /// <summary>Todos os pares ligados a até <see cref="TrapClusters.Reach"/>, como posições.</summary>
    public required IReadOnlyList<(int A, int B)> Links { get; init; }

    /// <summary>Fundo demais na rocha: aparece na tela de desenho, mas não é pintado na rocha.</summary>
    public bool OffFloor { get; init; }

    public TrapBehavior Behavior => Profile.Behavior;
    public int Count => Points.Count;
    public int Order => Entries[0].Order;
    public bool AllRandom => Entries.All(e => e.IsRandom);
    public IReadOnlyList<SketchItem> Items => _items ??= Entries.Select(e => e.Item).ToList();

    public Vec2 Centroid => Points.Aggregate(Vec2.Zero, (sum, p) => sum + p) / Count;

    /// <summary>Se todos vieram do mesmo arraste.</summary>
    public bool OneStroke => Entries.All(e => e.Stroke == Entries[0].Stroke);

    /// <summary>Só os membros dados, com as ligações entre eles.</summary>
    public AreaGroup Subset(IReadOnlyList<int> members)
    {
        var position = new Dictionary<int, int>();
        for (var i = 0; i < members.Count; i++) position[members[i]] = i;
        return new AreaGroup
        {
            Profile = Profile,
            Entries = members.Select(i => Entries[i]).ToList(),
            Points = members.Select(i => Points[i]).ToList(),
            Links = Links.Where(l => position.ContainsKey(l.A) && position.ContainsKey(l.B))
                .Select(l => (position[l.A], position[l.B]))
                .ToList(),
            OffFloor = OffFloor,
        };
    }

    /// <summary>
    /// Os pedaços ligados entre si, cada um com as posições em ordem; na ordem do primeiro de cada. Serve
    /// para um <see cref="Subset"/>, que pode ter ficado partido.
    /// </summary>
    public IEnumerable<List<int>> Parts()
    {
        var parent = Enumerable.Range(0, Count).ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        foreach (var (a, b) in Links) parent[Root(a)] = Root(b);
        return Enumerable.Range(0, Count).GroupBy(Root).Select(part => part.ToList()).ToList();
    }

    /// <summary>
    /// Os grupos: armadilhas do mesmo tipo a até 1,5 uma da outra, com chão no caminho todo e sem porta
    /// nem cerca no meio. Quem está fundo na rocha fica sozinho. Em ordem de pintura do primeiro de cada.
    /// </summary>
    public static List<AreaGroup> Find(AreaScene scene, IEnumerable<TrapEntry> entries)
    {
        var groups = new List<AreaGroup>();
        var kinds = new List<TrapProfile>();
        var byKind = new Dictionary<TrapProfile, (List<TrapEntry> Entries, List<Vec2> Points)>();
        foreach (var entry in entries)
        {
            var profile = entry.Profile!;
            var at = entry.At;
            if (!scene.Map.IsFloor(at))
            {
                if (scene.Map.MoveOntoFloor(at, 0.05, Nudge) is { } moved) at = moved;
                else
                {
                    groups.Add(new AreaGroup
                    {
                        Profile = profile, Entries = [entry], Points = [at], Links = [], OffFloor = true,
                    });
                    continue;
                }
            }
            if (!byKind.TryGetValue(profile, out var list))
            {
                byKind[profile] = list = ([], []);
                kinds.Add(profile);
            }
            list.Entries.Add(entry);
            list.Points.Add(at);
        }

        foreach (var profile in kinds)
        {
            var (members, points) = byKind[profile];
            var clearance = points.Select(scene.Clearance).ToArray();
            foreach (var (found, links) in TrapClusters.Components(
                         points, TrapClusters.Reach,
                         (a, b) => scene.Linked(points[a], clearance[a], points[b], clearance[b])))
                groups.Add(new AreaGroup
                {
                    Profile = profile,
                    Entries = found.Select(i => members[i]).ToList(),
                    Points = found.Select(i => points[i]).ToList(),
                    Links = links,
                });
        }
        return groups.OrderBy(g => g.Order).ToList();
    }
}

/// <summary>Contas sobre os pontos de um grupo e as ligações entre eles.</summary>
internal static class AreaGraph
{
    private const double ShortLink = 1.2;

    /// <summary>
    /// Tira a ligação comprida quando um canto já liga os dois pontos: senão a diagonal chanfra os
    /// cantos de dentro de uma forma em L.
    /// </summary>
    public static List<(int A, int B)> Pruned(IReadOnlyList<Vec2> points, IReadOnlyList<(int A, int B)> links)
    {
        var next = Neighbours(points.Count, links);
        return links.Where(link =>
        {
            Vec2 a = points[link.A], b = points[link.B];
            var length = Vec2.Distance(a, b);
            if (length <= ShortLink) return true;
            foreach (var c in next[link.A])
            {
                if (c == link.B || !next[link.B].Contains(c)) continue;
                var corner = points[c];
                if (Vec2.Distance(a, corner) < length - 0.05 && Vec2.Distance(corner, b) < length - 0.05 &&
                    (a - corner).Unit.Dot((b - corner).Unit) <= 0.5)
                    return false;
            }
            return true;
        }).ToList();
    }

    public static List<int>[] Neighbours(int count, IEnumerable<(int A, int B)> links)
    {
        var next = new List<int>[count];
        for (var i = 0; i < count; i++) next[i] = [];
        foreach (var (a, b) in links)
        {
            next[a].Add(b);
            next[b].Add(a);
        }
        return next;
    }

    /// <summary>O eixo principal (graus) e o quanto os pontos se estendem nele e atravessado.</summary>
    public static (double AngleDeg, double Long, double Short) Axes(IReadOnlyList<Vec2> points)
    {
        var middle = points.Aggregate(Vec2.Zero, (sum, p) => sum + p) / points.Count;
        double xx = 0, xy = 0, yy = 0;
        foreach (var p in points)
        {
            var d = p - middle;
            xx += d.X * d.X;
            xy += d.X * d.Y;
            yy += d.Y * d.Y;
        }
        var angle = 0.5 * Math.Atan2(2 * xy, xx - yy) * 180 / Math.PI;
        Vec2 u = Vec2.FromAngle(angle), v = u.Perp;
        var along = points.Max(p => p.Dot(u)) - points.Min(p => p.Dot(u));
        var across = points.Max(p => p.Dot(v)) - points.Min(p => p.Dot(v));
        return along >= across ? (angle, along, across) : (angle + 90, across, along);
    }

    /// <summary>A maior distância entre dois pontos do grupo.</summary>
    public static double Span(IReadOnlyList<Vec2> points)
    {
        var hull = points.Count > 8 ? AreaPrimitive.Hull(points) : points.ToList();
        var best = 0.0;
        for (var i = 0; i < hull.Count; i++)
            for (var j = i + 1; j < hull.Count; j++)
                best = Math.Max(best, Vec2.DistanceSquared(hull[i], hull[j]));
        return Math.Sqrt(best);
    }

    /// <summary>Quase ninguém tem mais de dois vizinhos: um traço, e não uma área cheia.</summary>
    public static bool PathLike(AreaGroup group)
    {
        var next = Neighbours(group.Count, Pruned(group.Points, group.Links));
        return next.Count(n => n.Count > 2) <= 0.2 * group.Count;
    }

    /// <summary>Um traço fechado em volta de um miolo vazio.</summary>
    public static bool IsRing(AreaGroup group)
    {
        if (group.Count < 5) return false;
        var points = group.Points;
        var next = Neighbours(group.Count, Pruned(points, group.Links));
        var ends = Enumerable.Range(0, group.Count).Where(i => next[i].Count == 1).ToList();
        if (next.Any(n => n.Count is 0 or > 2)) return false;
        if (ends.Count > 0 && (ends.Count != 2 || Vec2.Distance(points[ends[0]], points[ends[1]]) > 1.5)) return false;
        var middle = group.Centroid;
        var farthest = points.Max(p => Vec2.Distance(p, middle));
        return points.Min(p => Vec2.Distance(p, middle)) >= 0.45 * farthest &&
               Math.Abs(Geo.SignedArea(AreaPrimitive.Hull(points))) >= 2;
    }

    public static AreaForm Form(AreaGroup group)
    {
        if (group.Count == 1) return AreaForm.Single;
        if (IsRing(group)) return AreaForm.Ring;
        var (_, along, across) = Axes(group.Points);
        if (group.Count >= 3 && along >= 1.5 && ((along + 1) / (across + 1) >= 2.5 || PathLike(group)))
            return AreaForm.Line;
        return AreaForm.Blob;
    }

    /// <summary>
    /// Os pontos na ordem do traço: a ordem de pintura num arraste só; senão, de uma ponta, sempre para o
    /// vizinho livre mais perto.
    /// </summary>
    public static List<int> Walk(AreaGroup group)
    {
        if (group.OneStroke) return Enumerable.Range(0, group.Count).ToList();
        var next = Neighbours(group.Count, Pruned(group.Points, group.Links));
        var start = Enumerable.Range(0, group.Count).OrderBy(i => next[i].Count).ThenBy(i => i).First();
        var visited = new bool[group.Count];
        var order = new List<int> { start };
        visited[start] = true;
        for (var at = start; order.Count < group.Count;)
        {
            var from = group.Points[at];
            var candidates = next[at].Where(i => !visited[i]).ToList();
            if (candidates.Count == 0) candidates = Enumerable.Range(0, group.Count).Where(i => !visited[i]).ToList();
            at = candidates.OrderBy(i => Vec2.DistanceSquared(from, group.Points[i])).ThenBy(i => i).First();
            visited[at] = true;
            order.Add(at);
        }
        return order;
    }

    /// <summary>
    /// As arestas viradas em trechos: cada um vai de uma ponta ou de um entroncamento a outro; o que
    /// sobra são voltas fechadas.
    /// </summary>
    public static List<(List<int> Nodes, bool Closed)> Chains(int count, IReadOnlyList<(int A, int B)> edges)
    {
        var next = Neighbours(count, edges);
        var used = new HashSet<(int, int)>();
        static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);
        var chains = new List<(List<int>, bool)>();

        List<int> Follow(int start, int second)
        {
            var path = new List<int> { start, second };
            used.Add(Key(start, second));
            for (var (before, at) = (start, second); next[at].Count == 2 && at != start;)
            {
                var onward = next[at][0] == before ? next[at][1] : next[at][0];
                if (!used.Add(Key(at, onward))) break;
                path.Add(onward);
                (before, at) = (at, onward);
            }
            return path;
        }

        for (var i = 0; i < count; i++)
        {
            if (next[i].Count is 0 or 2) continue;
            foreach (var j in next[i])
                if (!used.Contains(Key(i, j)))
                    chains.Add((Follow(i, j), false));
        }
        foreach (var (a, b) in edges)
        {
            if (used.Contains(Key(a, b))) continue;
            var loop = Follow(a, b);
            var closed = loop.Count > 2 && loop[^1] == loop[0];
            if (closed) loop.RemoveAt(loop.Count - 1);
            chains.Add((loop, closed));
        }
        return chains;
    }
}
