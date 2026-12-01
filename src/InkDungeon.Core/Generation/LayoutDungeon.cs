namespace InkDungeon.Core.Generation;

internal enum Side { Left, Right, Top, Bottom }

/// <summary>Como encher um retângulo de salas ligadas.</summary>
internal sealed record RegionOptions
{
    public int AreaSize { get; init; } = 10;
    public double ExtraCorridorChance { get; init; } = 0.15;
    public double GreatChance { get; init; } = 0.12;
    public double JunctionChance { get; init; } = 0.08;
    public double WideMainChance { get; init; } = 0.6;
}

/// <summary>
/// Masmorra clássica. O retângulo é partido em pedaços (BSP); cada pedaço ganha uma sala com folga
/// de 1 quadrado em cima/esquerda e 2 embaixo/direita; corredores só ligam pedaços vizinhos e dobram
/// dentro da folga. Assim nada se sobrepõe e sempre sobra 1 quadrado de rocha entre coisas diferentes.
/// </summary>
internal static class DungeonLayout
{
    private sealed class Leaf
    {
        public CellRect Area;
        public bool Great;
        public bool Junction;
        public CellRect Room;
        public GenRoom? Gen;
        public Func<Side, (int Lo, int Hi)?>? Mouth;
        public readonly List<Link> Links = [];
    }

    private sealed class Link
    {
        public required Leaf A { get; init; }   // à esquerda, ou em cima
        public required Leaf B { get; init; }
        public required bool Across { get; init; } // true: vizinhos lado a lado (corredor deitado)
        public required int Boundary { get; init; }
        public required int Lo { get; init; }   // fileiras onde o corredor pode passar, inclusive
        public required int Hi { get; init; }
        public double Weight;
        public bool Used;
        public bool Main;
    }

    public static Layout Build(SketchGeneratorOptions o, GenRng rng)
    {
        var layout = new Layout { Width = o.Width, Height = o.Height, Style = LayoutStyle.Dungeon, DoorChance = 0.7 };
        var margin = Math.Min(o.Width, o.Height) >= 24 ? 2 : 1;
        // O jeito desta masmorra: salas maiores ou menores, mais ou menos salões, voltas e formas, sorteados
        // em torno do que foi pedido. Sem isto todas as sementes saem com a mesma cara.
        var taste = new RegionOptions
        {
            AreaSize = Math.Clamp((int)Math.Round(o.AreaSize * rng.Uniform(0.75, 1.3)), 6, 40),
            ExtraCorridorChance = Math.Clamp(o.ExtraCorridorChance * rng.Uniform(0.3, 2.2), 0, 0.9),
            GreatChance = rng.Uniform(0.03, 0.3),
            JunctionChance = rng.Uniform(0, 0.2),
            WideMainChance = rng.Uniform(0.2, 0.9),
        };
        foreach (var shape in new[] { "retangular", "chanfrada", "octogonal", "redonda", "cruz", "em L", "com nichos", "com abside" })
            layout.ShapeTaste[shape] = Math.Exp(rng.Uniform(Math.Log(0.3), Math.Log(2.6)));
        Fill(layout, new CellRect(margin, margin, o.Width - margin, o.Height - margin), taste, rng);
        return layout;
    }

    /// <summary>Enche <paramref name="area"/> de salas ligadas entre si. Devolve as salas criadas.</summary>
    public static List<GenRoom> Fill(Layout layout, CellRect area, RegionOptions o, GenRng rng)
    {
        var size = Math.Clamp(o.AreaSize, 6, 40);
        var minLeaf = Math.Max(7, (int)Math.Round(size * 0.8));
        var maxLeaf = Math.Max(2 * minLeaf, (int)Math.Round(size * 1.8));

        var leaves = new List<Leaf>();
        Split(area);
        void Split(CellRect r)
        {
            var canX = r.W >= 2 * minLeaf;
            var canY = r.H >= 2 * minLeaf;
            var must = r.W > maxLeaf || r.H > maxLeaf;
            if ((!canX && !canY) || (!must && rng.Chance(0.15)))
            {
                leaves.Add(new Leaf { Area = r });
                return;
            }
            // De vez em quando um pedaço grande fica inteiro e vira um salão.
            if (!must && r.W >= 10 && r.H >= 10 && r.Area <= 2.8 * size * size && rng.Chance(o.GreatChance))
            {
                leaves.Add(new Leaf { Area = r, Great = true });
                return;
            }
            var vertical = canX && (!canY || r.W > r.H * 1.25 || (!(r.H > r.W * 1.25) && rng.Coin()));
            var length = vertical ? r.W : r.H;
            var slack = length - 2 * minLeaf;
            var cut = minLeaf + (rng.Between(0, slack) + rng.Between(0, slack)) / 2;
            if (vertical)
            {
                Split(new CellRect(r.X0, r.Y0, r.X0 + cut, r.Y1));
                Split(new CellRect(r.X0 + cut, r.Y0, r.X1, r.Y1));
            }
            else
            {
                Split(new CellRect(r.X0, r.Y0, r.X1, r.Y0 + cut));
                Split(new CellRect(r.X0, r.Y0 + cut, r.X1, r.Y1));
            }
        }

        // Vizinhos que dividem pelo menos 6 quadrados de fronteira.
        var links = new List<Link>();
        for (var i = 0; i < leaves.Count; i++)
        {
            for (var j = 0; j < leaves.Count; j++)
            {
                Leaf a = leaves[i], b = leaves[j];
                if (a.Area.X1 == b.Area.X0) AddLink(a, b, true, a.Area.X1,
                    Math.Max(a.Area.Y0, b.Area.Y0), Math.Min(a.Area.Y1, b.Area.Y1));
                if (a.Area.Y1 == b.Area.Y0) AddLink(a, b, false, a.Area.Y1,
                    Math.Max(a.Area.X0, b.Area.X0), Math.Min(a.Area.X1, b.Area.X1));
            }
        }
        void AddLink(Leaf a, Leaf b, bool across, int boundary, int lo, int hi)
        {
            if (hi - lo < 6) return;
            var link = new Link { A = a, B = b, Across = across, Boundary = boundary, Lo = lo + 2, Hi = hi - 4 };
            link.Weight = Vec2.Distance(a.Area.Center, b.Area.Center) * rng.Uniform(0.7, 1.35);
            links.Add(link);
        }

        // Árvore geradora (Kruskal) com um pouco de acaso, e depois corredores extras.
        var index = leaves.Select((l, i) => (l, i)).ToDictionary(p => p.l, p => p.i);
        var parent = Enumerable.Range(0, leaves.Count).ToArray();
        int Root(int x)
        {
            while (parent[x] != x) x = parent[x] = parent[parent[x]];
            return x;
        }
        foreach (var link in links.OrderBy(l => l.Weight))
        {
            int ra = Root(index[link.A]), rb = Root(index[link.B]);
            if (ra == rb) continue;
            parent[ra] = rb;
            Use(link);
        }
        void Use(Link link)
        {
            link.Used = true;
            link.A.Links.Add(link);
            link.B.Links.Add(link);
        }
        foreach (var link in links.Where(l => !l.Used).OrderBy(l => l.Weight))
        {
            // Atalho que fecha uma volta curta quase não muda o jogo: fica mais raro.
            var around = TreeSteps(link.A, link.B);
            if (rng.Chance(around >= 3 ? o.ExtraCorridorChance : o.ExtraCorridorChance * 0.35)) Use(link);
        }
        // Mapa pequeno cai fácil numa árvore sem volta nenhuma: com corredores extras ligados, ao menos uma.
        if (o.ExtraCorridorChance > 0 && leaves.Count >= 5 && links.Count(l => l.Used) == leaves.Count - 1)
        {
            // Mas sem gastar os becos, que é onde ficam os tesouros: sobram pelo menos dois.
            var (shortcut, steps) = links.Where(l => !l.Used &&
                    leaves.Count(x => x.Links.Count == 1 && x != l.A && x != l.B) >= 2)
                .Select(l => (Link: l, Steps: TreeSteps(l.A, l.B)))
                .OrderByDescending(x => x.Steps).ThenBy(x => x.Link.Weight).FirstOrDefault();
            if (shortcut is not null && steps >= 3) Use(shortcut);
        }
        int TreeSteps(Leaf from, Leaf to)
        {
            var seen = new Dictionary<Leaf, int> { [from] = 0 };
            var queue = new Queue<Leaf>();
            queue.Enqueue(from);
            while (queue.TryDequeue(out var leaf))
            {
                if (leaf == to) return seen[leaf];
                foreach (var l in leaf.Links)
                {
                    var next = l.A == leaf ? l.B : l.A;
                    if (seen.TryAdd(next, seen[leaf] + 1)) queue.Enqueue(next);
                }
            }
            return int.MaxValue;
        }

        MarkMainPath(leaves);

        // Encruzilhadas: um pedaço com 3 ou mais ligações pode ser só um cruzamento de corredores.
        foreach (var leaf in leaves)
        {
            if (leaf.Great || leaf.Links.Count < 3) continue;
            if (leaf.Links.Any(l => (l.A == leaf ? l.B : l.A).Junction)) continue;
            leaf.Junction = rng.Chance(o.JunctionChance);
        }

        var rooms = new List<GenRoom>();
        foreach (var leaf in leaves)
        {
            if (leaf.Junction) PlaceJunction(layout, leaf);
            else PlaceRoom(layout, leaf, area, rng);
            rooms.Add(leaf.Gen!);
        }

        foreach (var link in links.Where(l => l.Used)) Route(layout, link, o, rng);
        return rooms;
    }

    /// <summary>O caminho mais longo da árvore de ligações: o "eixo" do mapa, que pode ter corredor largo.</summary>
    private static void MarkMainPath(List<Leaf> leaves)
    {
        if (leaves.Count < 2) return;
        (Leaf End, Dictionary<Leaf, Link> Via) Far(Leaf from)
        {
            var dist = new Dictionary<Leaf, double> { [from] = 0 };
            var via = new Dictionary<Leaf, Link>();
            var queue = new Queue<Leaf>();
            queue.Enqueue(from);
            var far = from;
            while (queue.TryDequeue(out var leaf))
            {
                if (dist[leaf] > dist[far]) far = leaf;
                foreach (var l in leaf.Links)
                {
                    var next = l.A == leaf ? l.B : l.A;
                    var d = dist[leaf] + Vec2.Distance(leaf.Area.Center, next.Area.Center);
                    if (!dist.TryAdd(next, d)) continue;
                    via[next] = l;
                    queue.Enqueue(next);
                }
            }
            return (far, via);
        }
        var start = Far(leaves[0]).End;
        var (end, path) = Far(start);
        for (var leaf = end; path.TryGetValue(leaf, out var link); leaf = link.A == leaf ? link.B : link.A)
            link.Main = true;
    }

    private static void PlaceJunction(Layout layout, Leaf leaf)
    {
        // O ponto do cruzamento fica na fileira que mais ligações aceitam, perto do meio.
        int Choose(int lo, int hi, bool across, double middle)
        {
            var best = lo;
            var bestScore = double.MinValue;
            for (var v = lo; v <= hi; v++)
            {
                var score = leaf.Links.Count(l => l.Across == across && v >= l.Lo && v <= l.Hi) * 10 -
                            Math.Abs(v + 0.5 - middle);
                if (score <= bestScore) continue;
                best = v;
                bestScore = score;
            }
            return best;
        }
        var jx = Choose(leaf.Area.X0 + 2, leaf.Area.X1 - 4, false, leaf.Area.Cx);
        var jy = Choose(leaf.Area.Y0 + 2, leaf.Area.Y1 - 4, true, leaf.Area.Cy);
        leaf.Room = new CellRect(jx, jy, jx + 1, jy + 1);
        leaf.Gen = layout.AddRoom(RoomRole.Junction, leaf.Room, "cruzamento");
        leaf.Mouth = side => side is Side.Left or Side.Right ? (jy, jy) : (jx, jx);
    }

    private static void PlaceRoom(Layout layout, Leaf leaf, CellRect area, GenRng rng)
    {
        var a = leaf.Area;
        var avail = new CellRect(
            a.X0 + (a.X0 > area.X0 ? 1 : 0), a.Y0 + (a.Y0 > area.Y0 ? 1 : 0),
            a.X1 - (a.X1 < area.X1 ? 2 : 0), a.Y1 - (a.Y1 < area.Y1 ? 2 : 0));

        (int, int) Axis(int lo, int length)
        {
            var min = Math.Min(length, Math.Max(4, (int)(length * (leaf.Great ? 0.85 : 0.55))));
            var s = Math.Max(rng.Between(min, length), rng.Between(min, length));
            var off = rng.Between(0, length - s);
            return (lo + off, lo + off + s);
        }
        var (x0, x1) = Axis(avail.X0, avail.W);
        var (y0, y1) = Axis(avail.Y0, avail.H);

        // Salas muito compridas ficam feias: o lado maior fica até 2,2 vezes o menor.
        if (x1 - x0 > 2.2 * (y1 - y0)) x1 = x0 + (int)(2.2 * (y1 - y0));
        if (y1 - y0 > 2.2 * (x1 - x0)) y1 = y0 + (int)(2.2 * (x1 - x0));
        // Às vezes vale uma sala quadrada, para caber círculo ou octógono.
        if (rng.Chance(0.2))
        {
            var s = Math.Min(x1 - x0, y1 - y0);
            x0 += (x1 - x0 - s) / 2;
            x1 = x0 + s;
            y0 += (y1 - y0 - s) / 2;
            y1 = y0 + s;
        }

        // A sala cresce até alcançar todas as fileiras por onde os corredores dela podem chegar.
        foreach (var link in leaf.Links)
        {
            if (link.Across)
            {
                if (y1 - 2 < link.Lo) y1 = link.Lo + 2;
                if (y0 + 1 > link.Hi) y0 = link.Hi - 1;
            }
            else
            {
                if (x1 - 2 < link.Lo) x1 = link.Lo + 2;
                if (x0 + 1 > link.Hi) x0 = link.Hi - 1;
            }
        }
        leaf.Room = new CellRect(x0, y0, x1, y1);
        ShapeRoom(layout, leaf, rng);
    }

    private static Side SideOf(Leaf leaf, Link link) => link.A == leaf
        ? (link.Across ? Side.Right : Side.Bottom)
        : (link.Across ? Side.Left : Side.Top);

    /// <summary>Fileiras de boca de um retângulo: nunca no canto.</summary>
    private static (int, int) RectMouth(int lo, int hi) => hi - lo >= 3 ? (lo + 1, hi - 2) : (lo, hi - 1);

    private static void ShapeRoom(Layout layout, Leaf leaf, GenRng rng)
    {
        var r = leaf.Room;
        var used = leaf.Links.Select(l => SideOf(leaf, l)).ToHashSet();
        int w = r.W, h = r.H;

        var options = new List<(string, double)> { ("retangular", leaf.Great ? 30 : 46) };
        if (w >= 5 && h >= 5) options.Add(("chanfrada", 9));
        if (w >= 6 && h >= 6 && Math.Abs(w - h) <= 2) options.Add(("octogonal", leaf.Great ? 14 : 9));
        if (w >= 6 && w == h) options.Add(("redonda", 9));
        if (w >= 7 && h >= 7) options.Add(("cruz", 6));
        if (w >= 6 && h >= 6 && !leaf.Great) options.Add(("em L", 7));
        var nicheSides = !used.Contains(Side.Left) && !used.Contains(Side.Right) && w >= 7 && h >= 5;
        var nicheEnds = !used.Contains(Side.Top) && !used.Contains(Side.Bottom) && h >= 7 && w >= 5;
        if (nicheSides || nicheEnds) options.Add(("com nichos", leaf.Great ? 20 : 10));
        var free = Enum.GetValues<Side>().Where(s => !used.Contains(s)).ToList();
        var apseSides = free.Where(s => s is Side.Left or Side.Right ? w >= 7 && h >= 5 : h >= 7 && w >= 5).ToList();
        if (apseSides.Count > 0) options.Add(("com abside", 6));

        for (var k = 0; k < options.Count; k++)
            options[k] = (options[k].Item1, options[k].Item2 * layout.ShapeTaste.GetValueOrDefault(options[k].Item1, 1));

        for (var tries = 0; tries < 6; tries++)
        {
            var kind = tries == 5 ? "retangular" : rng.Weighted(options);
            var (parts, mouth) = Make(kind, r, used, apseSides, nicheSides, nicheEnds, rng);
            var fits = leaf.Links.All(l =>
                mouth(SideOf(leaf, l)) is { } m && Math.Max(m.Lo, l.Lo) <= Math.Min(m.Hi, l.Hi));
            if (!fits) continue;

            var role = leaf.Great ? RoomRole.Great
                : kind is "redonda" or "octogonal" && r.Area >= 30 && rng.Chance(0.55) ? RoomRole.Ritual
                : RoomRole.Normal;
            leaf.Gen = layout.AddRoom(role, r, kind);
            leaf.Gen.Parts.AddRange(parts);
            // Salão grande ganha colunas de verdade (não nas formas recortadas, onde não cabem inteiras).
            if (role == RoomRole.Great && r.W >= 8 && r.H >= 8 && rng.Chance(0.6)) layout.Colonnade(leaf.Gen);
            leaf.Mouth = mouth;
            return;
        }
    }

    private static (List<Vec2[]>, Func<Side, (int Lo, int Hi)?>) Make(
        string kind, CellRect r, HashSet<Side> used, List<Side> apseSides, bool nicheSides, bool nicheEnds, GenRng rng)
    {
        int w = r.W, h = r.H;
        (int, int)? Plain(Side side) => side is Side.Left or Side.Right ? RectMouth(r.Y0, r.Y1) : RectMouth(r.X0, r.X1);

        switch (kind)
        {
            case "chanfrada":
            {
                var c = Math.Min(w, h) >= 9 && rng.Coin() ? 2 : 1;
                return ([GenGeometry.Chamfered(r, c)], side => side is Side.Left or Side.Right
                    ? (r.Y0 + c, r.Y1 - c - 1) : (r.X0 + c, r.X1 - c - 1));
            }
            case "octogonal":
            {
                var c = Math.Max(2, (int)Math.Round(Math.Min(w, h) / 3.4));
                return ([GenGeometry.Chamfered(r, c)], side => side is Side.Left or Side.Right
                    ? (r.Y0 + c, r.Y1 - c - 1) : (r.X0 + c, r.X1 - c - 1));
            }
            case "redonda":
            {
                var radius = w / 2.0;
                var flat = Math.Max(0.5, Math.Sqrt(radius) - 0.25);
                (int, int)? Mouth(Side side)
                {
                    var lo = side is Side.Left or Side.Right ? r.Y0 : r.X0;
                    var middle = lo + radius;
                    var first = (int)Math.Ceiling(middle - flat - 0.5);
                    var last = (int)Math.Floor(middle + flat - 0.5);
                    return first <= last ? (first, last) : null;
                }
                return ([GenGeometry.Circle(r.Cx, r.Cy, radius)], Mouth);
            }
            case "cruz":
            {
                int armW = Parity((int)Math.Round(w * 0.55), w), armH = Parity((int)Math.Round(h * 0.55), h);
                var vx = r.X0 + (w - armW) / 2;
                var hy = r.Y0 + (h - armH) / 2;
                return ([
                    GenGeometry.Rect(vx, r.Y0, vx + armW, r.Y1),
                    GenGeometry.Rect(r.X0, hy, r.X1, hy + armH),
                ], side => side is Side.Left or Side.Right ? (hy, hy + armH - 1) : (vx, vx + armW - 1));
            }
            case "em L":
            {
                bool right = rng.Coin(), bottom = rng.Coin();
                // O recorte tenta ficar num canto sem corredores.
                for (var i = 0; i < 4; i++)
                {
                    if (!used.Contains(right ? Side.Right : Side.Left) && !used.Contains(bottom ? Side.Bottom : Side.Top)) break;
                    if (i % 2 == 0) right = !right;
                    else bottom = !bottom;
                }
                int nw = Math.Clamp((int)(w * rng.Uniform(0.38, 0.5)), 2, w - 3);
                int nh = Math.Clamp((int)(h * rng.Uniform(0.38, 0.5)), 2, h - 3);
                var keepX0 = right ? r.X0 : r.X0 + nw;
                var keepX1 = right ? r.X1 - nw : r.X1;
                var fullY0 = bottom ? r.Y0 : r.Y0 + nh;
                var fullY1 = bottom ? r.Y1 - nh : r.Y1;
                (int, int)? Mouth(Side side)
                {
                    if (side is Side.Left or Side.Right)
                    {
                        var notched = side == Side.Right ? right : !right;
                        return notched ? RectMouth(fullY0, fullY1) : RectMouth(r.Y0, r.Y1);
                    }
                    var cut = side == Side.Bottom ? bottom : !bottom;
                    return cut ? RectMouth(keepX0, keepX1) : RectMouth(r.X0, r.X1);
                }
                return ([
                    GenGeometry.Rect(r.X0, fullY0, r.X1, fullY1),
                    GenGeometry.Rect(keepX0, r.Y0, keepX1, r.Y1),
                ], Mouth);
            }
            case "com nichos":
            {
                var lateral = nicheSides && (!nicheEnds || w >= h);
                var parts = new List<Vec2[]>();
                if (lateral)
                {
                    parts.Add(GenGeometry.Rect(r.X0 + 1, r.Y0, r.X1 - 1, r.Y1));
                    var count = (h - 1) / 2;
                    var start = r.Y0 + (h - (2 * count - 1)) / 2;
                    for (var k = 0; k < count; k++)
                    {
                        parts.Add(GenGeometry.Rect(r.X0, start + 2 * k, r.X0 + 1.5, start + 2 * k + 1));
                        parts.Add(GenGeometry.Rect(r.X1 - 1.5, start + 2 * k, r.X1, start + 2 * k + 1));
                    }
                    return (parts, side => side is Side.Left or Side.Right ? null : RectMouth(r.X0 + 1, r.X1 - 1));
                }
                parts.Add(GenGeometry.Rect(r.X0, r.Y0 + 1, r.X1, r.Y1 - 1));
                var n = (w - 1) / 2;
                var first = r.X0 + (w - (2 * n - 1)) / 2;
                for (var k = 0; k < n; k++)
                {
                    parts.Add(GenGeometry.Rect(first + 2 * k, r.Y0, first + 2 * k + 1, r.Y0 + 1.5));
                    parts.Add(GenGeometry.Rect(first + 2 * k, r.Y1 - 1.5, first + 2 * k + 1, r.Y1));
                }
                return (parts, side => side is Side.Top or Side.Bottom ? null : RectMouth(r.Y0 + 1, r.Y1 - 1));
            }
            case "com abside":
            {
                var side = rng.Pick(apseSides);
                var horizontal = side is Side.Left or Side.Right;
                var length = horizontal ? w : h;
                var depth = Math.Clamp(length / 4, 2, 3);
                var body = side switch
                {
                    Side.Left => r with { X0 = r.X0 + depth },
                    Side.Right => r with { X1 = r.X1 - depth },
                    Side.Top => r with { Y0 = r.Y0 + depth },
                    _ => r with { Y1 = r.Y1 - depth },
                };
                var across = horizontal ? body.H : body.W;
                // Ombros de 1 quadrado inteiro: a abside fica alinhada com a grade.
                var half = Math.Max(1.5, across / 2.0 - 1);
                var (center, outward) = side switch
                {
                    Side.Left => (new Vec2(body.X0, body.Cy), new Vec2(-1, 0)),
                    Side.Right => (new Vec2(body.X1, body.Cy), new Vec2(1, 0)),
                    Side.Top => (new Vec2(body.Cx, body.Y0), new Vec2(0, -1)),
                    _ => (new Vec2(body.Cx, body.Y1), new Vec2(0, 1)),
                };
                (int, int)? Mouth(Side s) => s == side ? null
                    : s is Side.Left or Side.Right ? RectMouth(body.Y0, body.Y1) : RectMouth(body.X0, body.X1);
                return ([GenGeometry.Rect(body), GenGeometry.Apse(center, outward, half, depth)], Mouth);
            }
            default:
                return ([GenGeometry.Rect(r)], Plain);
        }

        // A largura do braço tem a mesma paridade da sala, para ficar centrado na grade.
        static int Parity(int value, int whole) => Math.Clamp((whole - value) % 2 == 0 ? value : value + 1, 3, whole);
    }

    private static void Route(Layout layout, Link link, RegionOptions o, GenRng rng)
    {
        Leaf a = link.A, b = link.B;
        var sideA = link.Across ? Side.Right : Side.Bottom;
        var sideB = link.Across ? Side.Left : Side.Top;

        (int Lo, int Hi) Range(Leaf leaf, Side side)
        {
            var m = leaf.Mouth!(side)!.Value;
            return leaf.Junction ? m : (Math.Max(m.Lo, link.Lo), Math.Min(m.Hi, link.Hi));
        }
        var ra = Range(a, sideA);
        var rb = Range(b, sideB);
        int commonLo = Math.Max(ra.Lo, rb.Lo), commonHi = Math.Min(ra.Hi, rb.Hi);
        var middleA = link.Across ? a.Room.Cy : a.Room.Cx;
        var middleB = link.Across ? b.Room.Cy : b.Room.Cx;
        var prefer = (int)Math.Floor((middleA + middleB) / 2);

        int rowA, rowB;
        var width = 1;
        // Eixo principal: corredor reto de 2 de largura, quando as duas salas aceitam.
        if (link.Main && !a.Junction && !b.Junction && commonHi - commonLo >= 1 && rng.Chance(o.WideMainChance))
        {
            rowA = rowB = Math.Clamp(prefer, commonLo, commonHi - 1);
            width = 2;
        }
        else if (commonLo <= commonHi && (rng.Chance(0.75) || a.Junction || b.Junction))
        {
            rowA = rowB = Math.Clamp(prefer + rng.Between(-1, 1), commonLo, commonHi);
        }
        else
        {
            rowA = Math.Clamp((int)Math.Floor(middleA), ra.Lo, ra.Hi);
            rowB = Math.Clamp((int)Math.Floor(middleB), rb.Lo, rb.Hi);
            if (Math.Abs(rowA - rowB) == 1)
            {
                // Um degrau de 1 quadrado fica com cara de erro: endireita ou abre o "Z".
                if (commonLo <= commonHi) rowA = rowB = Math.Clamp(prefer, commonLo, commonHi);
                else if (rowB + (rowB - rowA) >= rb.Lo && rowB + (rowB - rowA) <= rb.Hi) rowB += rowB - rowA;
                else if (rowA - (rowB - rowA) >= ra.Lo && rowA - (rowB - rowA) <= ra.Hi) rowA -= rowB - rowA;
                // Melhor reto, rente ao canto de uma sala retangular, do que um degrau.
                else if (Reaches(a, rowB)) rowA = rowB;
                else if (Reaches(b, rowA)) rowB = rowA;
            }
            bool Reaches(Leaf leaf, int row) => !leaf.Junction && leaf.Gen!.Shape == "retangular" &&
                row >= (link.Across ? leaf.Room.Y0 : leaf.Room.X0) && row < (link.Across ? leaf.Room.Y1 : leaf.Room.X1);
        }

        // O trecho que dobra fica no último quadrado do pedaço da esquerda/de cima: 1 de rocha de cada lado.
        var bend = link.Boundary - 1;
        var insetA = a.Gen!.Shape == "retangular" ? 1 : 2;
        var insetB = b.Gen!.Shape == "retangular" ? 1 : 2;
        var startAlong = a.Junction ? (link.Across ? a.Room.X0 : a.Room.Y0)
            : (link.Across ? a.Room.X1 : a.Room.Y1) - insetA;
        var endAlong = b.Junction ? (link.Across ? b.Room.X0 : b.Room.Y0)
            : (link.Across ? b.Room.X0 : b.Room.Y0) + insetB - 1;
        var half = width == 2 ? 1.0 : 0.5;

        Vec2 At(double along, double row) => link.Across ? new Vec2(along, row) : new Vec2(row, along);
        var corridor = new GenCorridor { A = a.Gen!.Id, B = b.Gen!.Id, Width = width };
        corridor.Path.Add(At(startAlong + 0.5, rowA + half));
        if (rowA != rowB)
        {
            corridor.Path.Add(At(bend + 0.5, rowA + 0.5));
            corridor.Path.Add(At(bend + 0.5, rowB + 0.5));
        }
        corridor.Path.Add(At(endAlong + 0.5, rowB + half));
        corridor.Parts.AddRange(GenGeometry.OrthogonalCorridor(corridor.Path, width));
        corridor.Stroked = true;
        layout.Corridors.Add(corridor);

        var outA = link.Across ? new Vec2(1, 0) : new Vec2(0, 1);
        if (!a.Junction)
            layout.Doorways.Add(new Doorway(
                At(link.Across ? a.Room.X1 : a.Room.Y1, rowA + half), outA, width, a.Gen.Id,
                Link: layout.Corridors.Count - 1));
        if (!b.Junction)
            layout.Doorways.Add(new Doorway(
                At(link.Across ? b.Room.X0 : b.Room.Y0, rowB + half), outA * -1, width, b.Gen.Id,
                Link: layout.Corridors.Count - 1));
    }
}
