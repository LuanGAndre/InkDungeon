namespace DungeonPainter.Core.Generation;

/// <summary>O chão pronto visto quadrado a quadrado: o que é sala, onde ficam as entradas de cada uma.</summary>
internal sealed class Floorplan
{
    public const int Rock = -2;
    public const int Hall = -1;

    private readonly int[] _coverage; // pontos de chão em cada quadrado (0..16)

    public Floorplan(Layout layout, SubGrid grid)
    {
        Layout = layout;
        Grid = grid;
        Eroded = grid.Eroded();
        W = layout.Width;
        H = layout.Height;
        _coverage = new int[W * H];
        var owner = new int[grid.Set.Length];
        Array.Fill(owner, Hall);
        foreach (var room in layout.Rooms)
            foreach (var part in room.Parts)
                grid.ForEachInside(part, p => owner[p] = room.Id);

        Room = new int[W * H];
        var votes = new Dictionary<int, int>();
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                votes.Clear();
                var count = 0;
                for (var j = 0; j < SubGrid.S; j++)
                    for (var i = 0; i < SubGrid.S; i++)
                    {
                        var p = (y * SubGrid.S + j) * grid.Cols + x * SubGrid.S + i;
                        if (!grid.Set[p]) continue;
                        count++;
                        votes[owner[p]] = votes.GetValueOrDefault(owner[p]) + 1;
                    }
                _coverage[y * W + x] = count;
                var best = Hall;
                var bestVotes = 0;
                foreach (var (id, n) in votes.OrderBy(v => v.Key))
                    if (n > bestVotes) (best, bestVotes) = (id, n);
                Room[y * W + x] = count < 8 ? Rock : bestVotes >= 10 ? best : Hall;
            }
        }

        Cells = layout.Rooms.Select(_ => new List<int>()).ToList();
        Mouths = layout.Rooms.Select(_ => new List<int>()).ToList();
        for (var c = 0; c < W * H; c++)
        {
            var id = Room[c];
            if (id < 0 || !Full(c)) continue;
            Cells[id].Add(c);
            foreach (var n in Neighbors(c))
                if (Room[n] != Rock && Room[n] != id)
                {
                    Mouths[id].Add(c);
                    break;
                }
        }
        if (layout.Style == LayoutStyle.Cave) KeepTunnelMouths();
    }

    /// <summary>
    /// Nas cavernas, a borda irregular faz muitos quadrados parecerem entradas: só valem os que ficam
    /// junto de um túnel que chega à gruta.
    /// </summary>
    private void KeepTunnelMouths()
    {
        var tunnels = Layout.Corridors.Where(c => c.Path.Count > 1).ToList();
        for (var id = 0; id < Mouths.Count; id++)
        {
            var incident = tunnels.Where(t => t.A == id || t.B == id).ToList();
            Mouths[id].RemoveAll(c =>
            {
                var p = Center(c);
                return !incident.Any(t => Enumerable.Range(1, t.Path.Count - 1)
                    .Any(k => GenGeometry.DistanceToSegment(p, t.Path[k - 1], t.Path[k]) <= t.Width / 2 + 1));
            });
        }
    }

    public Layout Layout { get; }
    public SubGrid Grid { get; }
    public bool[] Eroded { get; }
    public int W { get; }
    public int H { get; }

    /// <summary>Por quadrado: a sala, Hall (corredor) ou Rock.</summary>
    public int[] Room { get; }
    public List<List<int>> Cells { get; }
    /// <summary>Quadrados da sala encostados em chão de fora dela.</summary>
    public List<List<int>> Mouths { get; }

    public bool Full(int c) => _coverage[c] == SubGrid.S * SubGrid.S;
    public int X(int c) => c % W;
    public int Y(int c) => c / W;
    public Vec2 Center(int c) => new(c % W + 0.5, c / W + 0.5);

    public int At(Vec2 p)
    {
        int x = (int)Math.Floor(p.X), y = (int)Math.Floor(p.Y);
        return x < 0 || y < 0 || x >= W || y >= H ? -1 : y * W + x;
    }

    public bool FloorAt(Vec2 p) => Grid[(int)Math.Floor(p.X * SubGrid.S), (int)Math.Floor(p.Y * SubGrid.S)];

    /// <summary>Chão num disco: um objeto cabe ali sem entrar na parede.</summary>
    public bool Clearance(Vec2 p, double radius)
    {
        if (!FloorAt(p)) return false;
        for (var k = 0; k < 8; k++)
        {
            var a = k * Math.PI / 4;
            if (!FloorAt(p + new Vec2(Math.Cos(a), Math.Sin(a)) * radius)) return false;
        }
        return true;
    }

    public IEnumerable<int> Neighbors(int c)
    {
        int x = c % W, y = c / W;
        if (x > 0) yield return c - 1;
        if (x < W - 1) yield return c + 1;
        if (y > 0) yield return c - W;
        if (y < H - 1) yield return c + W;
    }

    public bool IsRock(int x, int y) => x < 0 || y < 0 || x >= W || y >= H || Room[y * W + x] == Rock;

    /// <summary>
    /// Um lado com parede de verdade: fora do mapa, ou rocha que não é um pilar solto (nada se encosta
    /// numa coluna).
    /// </summary>
    private bool Wall(int x, int y) => x < 0 || y < 0 || x >= W || y >= H || !Full(y * W + x) && BackedByRock(x, y);

    /// <summary>A direção que sai das paredes vizinhas para dentro do chão; null se não encosta em parede.</summary>
    public Vec2? WallNormal(int c)
    {
        int x = X(c), y = Y(c);
        var n = new Vec2(0, 0);
        if (Wall(x - 1, y)) n += new Vec2(1, 0);
        if (Wall(x + 1, y)) n += new Vec2(-1, 0);
        if (Wall(x, y - 1)) n += new Vec2(0, 1);
        if (Wall(x, y + 1)) n += new Vec2(0, -1);
        if (n.Length < 0.5) return null;
        // Num canto, escolhe um dos lados em vez da diagonal.
        return Math.Abs(n.X) >= Math.Abs(n.Y) ? new Vec2(Math.Sign(n.X), 0) : new Vec2(0, Math.Sign(n.Y));
    }

    public bool IsCorner(int c)
    {
        int x = X(c), y = Y(c);
        return (Wall(x - 1, y) || Wall(x + 1, y)) && (Wall(x, y - 1) || Wall(x, y + 1));
    }

    private bool[]? _outerRock;

    /// <summary>
    /// A parede "de verdade": rocha grande ou encostada na borda. Um pilar solto no meio da sala não
    /// serve para encostar uma escada.
    /// </summary>
    public bool BackedByRock(int x, int y)
    {
        if (x < 0 || y < 0 || x >= W || y >= H) return true;
        if (_outerRock is null)
        {
            _outerRock = new bool[W * H];
            var seen = new bool[W * H];
            var stack = new Stack<int>();
            for (var start = 0; start < W * H; start++)
            {
                if (seen[start] || Full(start)) continue;
                var part = new List<int>();
                var border = false;
                seen[start] = true;
                stack.Push(start);
                while (stack.TryPop(out var c))
                {
                    part.Add(c);
                    if (X(c) == 0 || Y(c) == 0 || X(c) == W - 1 || Y(c) == H - 1) border = true;
                    foreach (var n in Neighbors(c))
                        if (!seen[n] && !Full(n))
                        {
                            seen[n] = true;
                            stack.Push(n);
                        }
                }
                if (border || part.Count >= 20)
                    foreach (var c in part) _outerRock[c] = true;
            }
        }
        return _outerRock[y * W + x];
    }

    /// <summary>Quantas entradas separadas a sala tem (1 = sala sem saída).</summary>
    public int Degree(int room)
    {
        // Na caverna, o grafo dos túneis sabe a resposta exata.
        if (Layout.Style == LayoutStyle.Cave) return Layout.Corridors.Count(c => c.A == room || c.B == room);

        var mouths = new HashSet<int>(Mouths[room]);
        var groups = 0;
        var stack = new Stack<int>();
        foreach (var start in Mouths[room])
        {
            if (!mouths.Remove(start)) continue;
            groups++;
            stack.Push(start);
            while (stack.TryPop(out var c))
            {
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        int x = X(c) + dx, y = Y(c) + dy;
                        if (x < 0 || y < 0 || x >= W || y >= H) continue;
                        if (mouths.Remove(y * W + x)) stack.Push(y * W + x);
                    }
            }
        }
        return groups;
    }

    /// <summary>A célula da sala mais perto do centro dela.</summary>
    public int Anchor(int room)
    {
        var cells = Cells[room];
        if (cells.Count == 0) return -1;
        double cx = cells.Average(c => X(c) + 0.5), cy = cells.Average(c => Y(c) + 0.5);
        return cells.MinBy(c => Vec2.Distance(Center(c), new Vec2(cx, cy)));
    }

    public int SubOf(int c) => (Y(c) * SubGrid.S + 2) * Grid.Cols + X(c) * SubGrid.S + 2;

    /// <summary>
    /// Sala a sala, a partir de um quadrado: quantos passos (em quartos de quadrado) até cada sala,
    /// andando pelo chão e sem os quadrados bloqueados. int.MaxValue = não chega.
    /// </summary>
    public int[] RoomDistances(int from, IReadOnlySet<int>? blocked, bool eroded)
    {
        var dist = SubDistances(from, blocked, eroded);
        var result = new int[Layout.Rooms.Count];
        Array.Fill(result, int.MaxValue);
        for (var id = 0; id < result.Length; id++)
        {
            foreach (var c in Cells[id])
            {
                if (blocked is not null && blocked.Contains(c)) continue;
                var d = dist[SubOf(c)];
                if (d >= 0 && d < result[id]) result[id] = d;
            }
        }
        return result;
    }

    /// <summary>Passos, por ponto da malha fina, a partir de um quadrado, sem os quadrados bloqueados.</summary>
    public int[] SubDistances(int from, IReadOnlySet<int>? blocked, bool eroded)
    {
        var pass = (bool[])(eroded ? Eroded : Grid.Set).Clone();
        if (blocked is not null)
            foreach (var c in blocked)
                for (var j = 0; j < SubGrid.S; j++)
                    for (var i = 0; i < SubGrid.S; i++)
                        pass[(Y(c) * SubGrid.S + j) * Grid.Cols + X(c) * SubGrid.S + i] = false;
        var start = SubOf(from);
        if (!pass[start]) pass[start] = true;
        return Grid.Distances(start, pass);
    }

    /// <summary>O ponto da malha fina que contém o ponto do mapa.</summary>
    public int SubAt(Vec2 p) =>
        Math.Clamp((int)(p.Y * SubGrid.S), 0, Grid.Rows - 1) * Grid.Cols + Math.Clamp((int)(p.X * SubGrid.S), 0, Grid.Cols - 1);

    /// <summary>
    /// Bloquear estes quadrados não corta nenhum caminho dentro da sala: todo lugar importante que se
    /// alcançava antes continua alcançável.
    /// </summary>
    public bool KeepsRoomOpen(int room, IReadOnlySet<int> blocked, IReadOnlyCollection<int> added, IEnumerable<int> important)
    {
        var targets = Mouths[room].Concat(important).Where(c => Room[c] == room).Distinct().ToList();
        if (targets.Count < 2) return !targets.Any(added.Contains);
        var start = targets.FirstOrDefault(t => !blocked.Contains(t) && !added.Contains(t), -1);
        if (start < 0) return false;
        var before = Reach(start, c => !blocked.Contains(c));
        var after = Reach(start, c => !blocked.Contains(c) && !added.Contains(c));
        return targets.All(t => !before.Contains(t) || after.Contains(t));

        HashSet<int> Reach(int from, Func<int, bool> free)
        {
            var seen = new HashSet<int> { from };
            var stack = new Stack<int>();
            stack.Push(from);
            while (stack.TryPop(out var c))
                foreach (var n in Neighbors(c))
                    if (Room[n] == room && Full(n) && free(n) && seen.Add(n)) stack.Push(n);
            return seen;
        }
    }
}
