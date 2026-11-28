namespace DungeonPainter.Core;

/// <summary>Contas de ângulo, sobreposição e agrupamento das peças orientadas.</summary>
internal static class FixtureMath
{
    /// <summary>Áreas de sobreposição menores que isto (em células²) são só um encosto.</summary>
    public const double Touch = 0.008;

    /// <summary>O ângulo entre 0 (inclusive) e 360.</summary>
    public static double Turn360(double degrees)
    {
        var angle = degrees % 360;
        if (angle < 0) angle += 360;
        return angle >= 360 - 1e-9 ? 0 : angle;
    }

    /// <summary>A diferença a - b entre -período/2 e período/2.</summary>
    public static double Diff(double a, double b, double period = 360) => Math.IEEERemainder(a - b, period);

    /// <summary>Um ângulo módulo 90, entre -45 (exclusive) e 45: o eixo de uma peça quadrada.</summary>
    public static double Quarter(double degrees)
    {
        var angle = Math.IEEERemainder(degrees, 90);
        return angle <= -45 + 1e-9 ? angle + 90 : angle;
    }

    /// <summary>Gruda no eixo (ou a um múltiplo de 90 dele) se estiver a no máximo a tolerância.</summary>
    public static double Snap(double degrees, double axis, double tolerance)
    {
        var diff = Math.IEEERemainder(degrees - axis, 90);
        return Math.Abs(diff) <= tolerance ? degrees - diff : degrees;
    }

    /// <summary>Dos ângulos eixo + k * passo, o que aponta mais para a direção pedida.</summary>
    public static double Closest(double axis, Vec2 toward, double step = 90)
    {
        var best = axis;
        var score = double.NegativeInfinity;
        var count = (int)Math.Round(360 / step);
        for (var k = 0; k < count; k++)
        {
            var angle = axis + k * step;
            var value = Vec2.FromAngle(angle).Dot(toward);
            if (value <= score + 1e-9) continue;
            score = value;
            best = angle;
        }
        return best;
    }

    public static double Area(OrientedBox box) => box.Width * box.Height;

    /// <summary>Se os dois retângulos girados se cruzam (eixos separadores, sem alocar nada).</summary>
    public static bool Intersects(in OrientedBox a, in OrientedBox b)
    {
        var reach = Radius(a) + Radius(b);
        if (Vec2.DistanceSquared(a.Center, b.Center) >= reach * reach) return false;

        Vec2 au = a.Along, av = au.Perp, bu = b.Along, bv = bu.Perp, between = b.Center - a.Center;
        return Overlap(au, between, a, au, av, b, bu, bv) && Overlap(av, between, a, au, av, b, bu, bv) &&
               Overlap(bu, between, a, au, av, b, bu, bv) && Overlap(bv, between, a, au, av, b, bu, bv);

        static bool Overlap(
            Vec2 axis, Vec2 between, in OrientedBox a, Vec2 au, Vec2 av, in OrientedBox b, Vec2 bu, Vec2 bv) =>
            Math.Abs(between.Dot(axis)) <
            (Math.Abs(au.Dot(axis)) * a.Width + Math.Abs(av.Dot(axis)) * a.Height +
             Math.Abs(bu.Dot(axis)) * b.Width + Math.Abs(bv.Dot(axis)) * b.Height) / 2;
    }

    /// <summary>
    /// O menor passo que afasta <paramref name="a"/> de <paramref name="b"/>; zero se não se tocam.
    /// (Como <see cref="OrientedBox.Separation"/>, sem alocar.)
    /// </summary>
    public static Vec2 Separation(in OrientedBox a, in OrientedBox b)
    {
        Vec2 au = a.Along, av = au.Perp, bu = b.Along, bv = bu.Perp, between = a.Center - b.Center;
        var best = double.MaxValue;
        var push = Vec2.Zero;
        foreach (var axis in (ReadOnlySpan<Vec2>)[au, av, bu, bv])
        {
            var overlap = (Math.Abs(au.Dot(axis)) * a.Width + Math.Abs(av.Dot(axis)) * a.Height +
                           Math.Abs(bu.Dot(axis)) * b.Width + Math.Abs(bv.Dot(axis)) * b.Height) / 2 -
                          Math.Abs(between.Dot(axis));
            if (overlap <= 1e-9) return Vec2.Zero;
            if (overlap >= best) continue;
            best = overlap;
            push = axis * (between.Dot(axis) >= 0 ? overlap : -overlap);
        }
        return push;
    }

    /// <summary>A área comum de dois retângulos girados (recorte de um polígono convexo pelo outro).</summary>
    public static double OverlapArea(in OrientedBox a, in OrientedBox b)
    {
        if (!Intersects(a, b)) return 0;

        var polygon = new List<Vec2>(a.Corners());
        var clip = b.Corners(); // no sentido horário na tela: o lado de dentro fica à direita de cada aresta
        var next = new List<Vec2>(8);
        for (var edge = 0; edge < clip.Length && polygon.Count > 0; edge++)
        {
            Vec2 p = clip[edge], q = clip[(edge + 1) % clip.Length];
            var direction = q - p;
            next.Clear();
            for (var i = 0; i < polygon.Count; i++)
            {
                Vec2 current = polygon[i], previous = polygon[(i + polygon.Count - 1) % polygon.Count];
                double inside = direction.Cross(current - p), before = direction.Cross(previous - p);
                if (inside >= 0)
                {
                    if (before < 0) next.Add(Vec2.Lerp(previous, current, before / (before - inside)));
                    next.Add(current);
                }
                else if (before >= 0) next.Add(Vec2.Lerp(previous, current, before / (before - inside)));
            }
            (polygon, next) = (next, polygon);
        }
        return polygon.Count < 3 ? 0 : Math.Abs(Geo.SignedArea(polygon));
    }

    public static double Radius(in OrientedBox box) => Math.Sqrt(box.Width * box.Width + box.Height * box.Height) / 2;

    /// <summary>Quanto do menor dos dois está coberto pelo outro, de 0 a 1.</summary>
    public static double OverlapFraction(in OrientedBox a, in OrientedBox b)
    {
        var area = OverlapArea(a, b);
        var smaller = Math.Min(Area(a), Area(b));
        return smaller < 1e-9 ? 0 : area / smaller;
    }

    /// <summary>Se o segmento passa por dentro do retângulo (só encostar na borda não conta).</summary>
    public static bool CrossesBox(in OrientedBox box, Vec2 a, Vec2 b)
    {
        Vec2 u = box.Along, v = box.Across;
        Vec2 p = a - box.Center, q = b - box.Center;
        double ax = p.Dot(u), ay = p.Dot(v), dx = q.Dot(u) - ax, dy = q.Dot(v) - ay;
        double halfWidth = box.Width / 2 - 1e-6, halfHeight = box.Height / 2 - 1e-6;
        if (halfWidth <= 0 || halfHeight <= 0) return false;
        double t0 = 0, t1 = 1;
        return Cut(-dx, ax + halfWidth) && Cut(dx, halfWidth - ax) &&
               Cut(-dy, ay + halfHeight) && Cut(dy, halfHeight - ay) && t0 < t1;

        bool Cut(double step, double room)
        {
            if (Math.Abs(step) < 1e-15) return room > 0;
            var r = room / step;
            if (step < 0) t0 = Math.Max(t0, r);
            else t1 = Math.Min(t1, r);
            return t0 <= t1;
        }
    }
}

/// <summary>Um grupo de objetos parecidos que se tocam, com os pares vizinhos.</summary>
/// <param name="Members">Na ordem em que foram pintados.</param>
/// <param name="Links">Pares vizinhos, como posições em <paramref name="Members"/>.</param>
internal sealed record FixtureCluster(IReadOnlyList<TrapEntry> Members, IReadOnlyList<(int A, int B)> Links)
{
    private int[][]? _neighbours;

    /// <summary>Os vizinhos de um membro, do mais perto para o mais longe.</summary>
    public IReadOnlyList<int> Neighbours(int member) => (_neighbours ??= Adjacency())[member];

    private int[][] Adjacency()
    {
        var lists = Members.Select(_ => new List<int>()).ToArray();
        foreach (var (a, b) in Links)
        {
            lists[a].Add(b);
            lists[b].Add(a);
        }
        return lists
            .Select((list, member) => list
                .OrderBy(other => Vec2.DistanceSquared(Members[member].At, Members[other].At))
                .ThenBy(other => other)
                .ToArray())
            .ToArray();
    }

    /// <summary>
    /// Liga os que estão a no máximo <paramref name="reach"/> e que podem se juntar, e devolve os
    /// grupos, na ordem do primeiro pintado de cada um. Uma grade evita comparar todos com todos.
    /// </summary>
    public static List<FixtureCluster> Find(
        IReadOnlyList<TrapEntry> entries, double reach, Func<TrapEntry, TrapEntry, bool> canLink)
    {
        var ordered = entries.OrderBy(e => e.Order).ToList();
        var grid = new Dictionary<(int, int), List<int>>();
        (int, int) Cell(Vec2 p) => ((int)Math.Floor(p.X / reach), (int)Math.Floor(p.Y / reach));
        var links = new List<(int A, int B)>();
        for (var b = 0; b < ordered.Count; b++)
        {
            var (cx, cy) = Cell(ordered[b].At);
            for (var x = cx - 1; x <= cx + 1; x++)
                for (var y = cy - 1; y <= cy + 1; y++)
                {
                    if (!grid.TryGetValue((x, y), out var near)) continue;
                    foreach (var a in near)
                        if (Vec2.Distance(ordered[a].At, ordered[b].At) <= reach + 1e-9 &&
                            canLink(ordered[a], ordered[b]))
                            links.Add((a, b));
                }
            if (!grid.TryGetValue((cx, cy), out var cell)) grid[(cx, cy)] = cell = [];
            cell.Add(b);
        }

        var parent = Enumerable.Range(0, ordered.Count).ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        foreach (var (a, b) in links) parent[Root(a)] = Root(b);

        var groups = new Dictionary<int, List<int>>();
        var order = new List<int>();
        for (var i = 0; i < ordered.Count; i++)
        {
            var root = Root(i);
            if (!groups.TryGetValue(root, out var group))
            {
                groups[root] = group = [];
                order.Add(root);
            }
            group.Add(i);
        }

        var position = new int[ordered.Count];
        foreach (var group in groups.Values)
            for (var i = 0; i < group.Count; i++) position[group[i]] = i;
        var byRoot = links.GroupBy(l => Root(l.A)).ToDictionary(g => g.Key, g => g.ToList());

        return order.Select(root => new FixtureCluster(
            groups[root].Select(i => ordered[i]).ToList(),
            byRoot.TryGetValue(root, out var inside)
                ? inside.Select(l => (position[l.A], position[l.B])).ToList()
                : [])).ToList();
    }

    /// <summary>
    /// O ângulo (módulo 90) em que o grupo se alinha: as ligações curtas entre vizinhos. Se elas
    /// concordam entre si, valem; quando concordam com o eixo da sala (até 15 graus), vale o da sala.
    /// Sem concordância (uma mancha), o eixo da sala.
    /// </summary>
    public double Frame(double roomAxis, double snap = 15)
    {
        var shortLinks = Links.Where(l => Length(l) <= 1.2).ToList();
        var use = shortLinks.Count > 0 ? shortLinks : Links.ToList();
        double x = 0, y = 0, total = 0;
        foreach (var l in use)
        {
            var d = Members[l.B].At - Members[l.A].At;
            if (d.Length < 0.2) continue;
            var angle = 4 * d.AngleDeg * (Math.PI / 180);
            x += Math.Cos(angle);
            y += Math.Sin(angle);
            total += 1;
        }
        if (total <= 0) return roomAxis;
        if (Math.Sqrt(x * x + y * y) < 0.75 * total) return roomAxis;
        var found = FixtureMath.Quarter(Math.Atan2(y, x) * (180 / Math.PI) / 4);
        return Math.Abs(FixtureMath.Diff(found, roomAxis, 90)) <= snap ? roomAxis : found;

        double Length((int A, int B) l) => Vec2.Distance(Members[l.A].At, Members[l.B].At);
    }

    /// <summary>
    /// Os valores com os parecidos (a até <paramref name="tolerance"/> do primeiro do grupo)
    /// trocados pela média: fileiras e colunas quase alinhadas ficam alinhadas de vez.
    /// </summary>
    public static double[] Align(IReadOnlyList<double> values, double tolerance)
    {
        var sorted = Enumerable.Range(0, values.Count).OrderBy(i => values[i]).ThenBy(i => i).ToList();
        var result = new double[values.Count];
        for (var start = 0; start < sorted.Count;)
        {
            var end = start + 1;
            while (end < sorted.Count && values[sorted[end]] - values[sorted[start]] <= tolerance) end++;
            var mean = 0.0;
            for (var i = start; i < end; i++) mean += values[sorted[i]];
            mean /= end - start;
            for (var i = start; i < end; i++) result[sorted[i]] = mean;
            start = end;
        }
        return result;
    }
}
