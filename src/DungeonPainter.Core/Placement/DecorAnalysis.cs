using DungeonPainter.Core.Generation;

namespace DungeonPainter.Core;

/// <summary>O que quem gerou o mapa sabe de uma sala: o papel dela e o contorno planejado.</summary>
internal sealed record DecorRoomHint(
    int Id, RoomRole Role, string Shape, IReadOnlyList<Vec2[]> Parts, bool Outdoor);

/// <summary>O que o gerador conta ao mobiliador. Sem isto (um desenho à mão), as salas saem do chão.</summary>
/// <param name="Axis">A direção "para o fundo" (templo, fortaleza), da entrada para o santuário.</param>
/// <param name="Tunnels">Cavernas: o caminho e a largura dos túneis, que não são parte das grutas.</param>
internal sealed record DecorHints(
    LayoutStyle Style, IReadOnlyList<DecorRoomHint> Rooms, int EntranceRoom, int ExitRoom, Vec2? Axis,
    IReadOnlyList<(IReadOnlyList<Vec2> Path, double Width)> Tunnels);

/// <summary>Um trecho reto de parede (o contorno um pouco simplificado), com a sala que ele fecha.</summary>
/// <param name="Room">-1: parede de corredor.</param>
internal readonly record struct DecorWall(Vec2 A, Vec2 B, Vec2 Inward, int Room)
{
    public double Length => Vec2.Distance(A, B);
    public Vec2 Along => (B - A).Unit;
    public Vec2 At(double u) => A + Along * u;
    public Vec2 Middle => Vec2.Lerp(A, B, 0.5);
}

/// <summary>Um canto de sala (paredes que se encontram a 55..125 graus).</summary>
/// <param name="Into">A bissetriz, apontando para dentro da sala.</param>
internal readonly record struct DecorCorner(Vec2 Point, Vec2 Into, DecorWall First, DecorWall Second);

/// <summary>Uma entrada de sala: onde o chão dela encosta no de um corredor ou de outra sala.</summary>
/// <param name="Inward">Para dentro da sala.</param>
internal sealed record DecorMouth(Vec2 Center, Vec2 Inward, double Width, IReadOnlyList<int> Samples);

/// <summary>Uma sala como o mobiliador a enxerga.</summary>
internal sealed class DecorRoom
{
    public required int Id { get; init; }
    public DecorRoomHint? Hint { get; set; }
    public List<int> Samples { get; } = [];
    public double Area => Samples.Count / (double)(DecorAnalysis.S * DecorAnalysis.S);
    public Vec2 Centroid { get; set; }

    /// <summary>O ponto mais longe das bordas da sala, e a folga ali.</summary>
    public Vec2 Heart { get; set; }

    public double Clearance { get; set; }
    public double MinX { get; set; }
    public double MinY { get; set; }
    public double MaxX { get; set; }
    public double MaxY { get; set; }
    public List<DecorWall> Walls { get; } = [];
    public List<DecorCorner> Corners { get; } = [];
    public List<DecorMouth> Mouths { get; } = [];
    public List<SketchItem> Items { get; } = [];
    public double Perimeter => Walls.Sum(w => w.Length);

    /// <summary>A direção dominante das paredes, em graus, entre -45 e 45.</summary>
    public double AxisAngle { get; set; }

    /// <summary>O lado menor do retângulo em volta, alinhado ao eixo da sala.</summary>
    public double ShortSide { get; set; }

    public double LongSide { get; set; }

    /// <summary>Paredes tortas (gruta): pouco do contorno é em trechos retos.</summary>
    public bool Natural { get; set; }

    /// <summary>Quantos passos da entrada até a sala, pelo chão (int.MaxValue = não chega).</summary>
    public int Depth { get; set; } = int.MaxValue;
}

/// <summary>
/// O chão do desenho numa malha de 4 x 4 pontos por quadrado, com as salas, os trechos de parede, os
/// cantos e as entradas de cada uma. Serve a qualquer desenho; com as dicas do gerador, as salas são
/// as planejadas.
/// </summary>
internal sealed class DecorAnalysis
{
    public const int S = SubGrid.S;
    public const int Hall = -1;
    public const int Rock = -2;

    private const double RunTolerance = 0.12;   // quanto o contorno pode fugir de um trecho reto
    private const int MinRoomSamples = 6 * S * S; // chão de sala menor que isto é tratado como corredor

    private DecorAnalysis(FreeSketch sketch, DecorHints? hints)
    {
        Sketch = sketch;
        Map = sketch.Map;
        Hints = hints;
        Width = sketch.Width;
        Height = sketch.Height;
        var grid = SubGrid.FromPath(sketch.Geometry.Floor, Width, Height);
        Grid = grid;
        Cols = grid.Cols;
        Rows = grid.Rows;
        Eroded = grid.Eroded();
        Owner = new int[Cols * Rows];
        for (var p = 0; p < Owner.Length; p++) Owner[p] = grid.Set[p] ? Hall : Rock;
    }

    public FreeSketch Sketch { get; }
    public FloorMap Map { get; }
    public DecorHints? Hints { get; }
    public int Width { get; }
    public int Height { get; }
    public SubGrid Grid { get; }
    public int Cols { get; }
    public int Rows { get; }

    /// <summary>Os pontos por onde se passa (com chão em volta: passagens de pelo menos 0,75).</summary>
    public bool[] Eroded { get; }

    /// <summary>Por ponto: a sala, <see cref="Hall"/> ou <see cref="Rock"/>.</summary>
    public int[] Owner { get; }

    public List<DecorRoom> Rooms { get; } = [];
    public List<DecorWall> HallWalls { get; } = [];
    public List<DecorCorner> HallCorners { get; } = [];

    public static DecorAnalysis Build(FreeSketch sketch, DecorHints? hints = null)
    {
        var analysis = new DecorAnalysis(sketch, hints);
        if (hints is null) analysis.RoomsFromGeometry();
        else analysis.RoomsFromHints(hints);
        analysis.Measure();
        analysis.FindWalls();
        analysis.FindMouths();
        analysis.AssignItems();
        analysis.Frames();
        analysis.Depths();
        return analysis;
    }

    public Vec2 PointOf(int p) => new((p % Cols + 0.5) / S, (p / Cols + 0.5) / S);

    public int SampleAt(Vec2 at)
    {
        int i = (int)Math.Floor(at.X * S), j = (int)Math.Floor(at.Y * S);
        return i < 0 || j < 0 || i >= Cols || j >= Rows ? -1 : j * Cols + i;
    }

    public int OwnerAt(Vec2 at) => SampleAt(at) is var p && p >= 0 ? Owner[p] : Rock;

    public DecorRoom? RoomAt(Vec2 at) => OwnerAt(at) is var id && id >= 0 ? Rooms[id] : null;

    public IEnumerable<int> Neighbors4(int p)
    {
        int i = p % Cols, j = p / Cols;
        if (i > 0) yield return p - 1;
        if (i < Cols - 1) yield return p + 1;
        if (j > 0) yield return p - Cols;
        if (j < Rows - 1) yield return p + Cols;
    }

    // ---------- Salas ----------

    /// <summary>
    /// Sem dicas: cada pedaço ligado de chão de sala é uma sala. O que é pequeno demais conta como
    /// corredor.
    /// </summary>
    private void RoomsFromGeometry()
    {
        var rooms = SubGrid.FromPath(Sketch.Geometry.Rooms, Width, Height);
        var seen = new bool[Owner.Length];
        var stack = new Stack<int>();
        for (var start = 0; start < Owner.Length; start++)
        {
            if (seen[start] || Owner[start] == Rock || !rooms.Set[start]) continue;
            var part = new List<int>();
            seen[start] = true;
            stack.Push(start);
            while (stack.TryPop(out var p))
            {
                part.Add(p);
                foreach (var q in Neighbors4(p))
                {
                    if (seen[q] || Owner[q] == Rock || !rooms.Set[q]) continue;
                    seen[q] = true;
                    stack.Push(q);
                }
            }
            if (part.Count < MinRoomSamples) continue;
            var room = new DecorRoom { Id = Rooms.Count };
            part.Sort();
            room.Samples.AddRange(part);
            foreach (var p in part) Owner[p] = room.Id;
            Rooms.Add(room);
        }
    }

    private void RoomsFromHints(DecorHints hints)
    {
        // Ruas e rondas são corredores; salões-corredor também. Só um cruzamento largo conta como sala.
        var real = hints.Rooms.Where(h => h.Shape != "rua" && (h.Role != RoomRole.Junction || WideCrossing(h))).ToList();
        var ids = new int[Owner.Length];
        Array.Fill(ids, -1);
        for (var k = 0; k < real.Count; k++)
        {
            var index = k;
            foreach (var part in real[k].Parts)
                Grid.ForEachInside(part, p =>
                {
                    if (Owner[p] != Rock) ids[p] = index;
                });
        }

        if (hints.Style == LayoutStyle.Cave) GrowCaves(hints, ids);

        var samples = real.Select(_ => new List<int>()).ToList();
        for (var p = 0; p < ids.Length; p++)
            if (ids[p] >= 0) samples[ids[p]].Add(p);
        for (var k = 0; k < real.Count; k++)
        {
            if (samples[k].Count < 2 * S * S) continue;
            var room = new DecorRoom { Id = Rooms.Count, Hint = real[k] };
            room.Samples.AddRange(samples[k]);
            foreach (var p in room.Samples) Owner[p] = room.Id;
            Rooms.Add(room);
        }
    }

    /// <summary>Um cruzamento com pelo menos 5 x 5 quadrados.</summary>
    private static bool WideCrossing(DecorRoomHint hint)
    {
        if (hint.Shape != "cruzamento" || hint.Parts.Count == 0) return false;
        var points = hint.Parts.SelectMany(p => p).ToList();
        return points.Max(p => p.X) - points.Min(p => p.X) >= 5 && points.Max(p => p.Y) - points.Min(p => p.Y) >= 5;
    }

    /// <summary>
    /// O contorno das grutas é irregular: o chão que sobra junto delas (e fora dos túneis) é delas,
    /// senão pareceria uma entrada em cada reentrância.
    /// </summary>
    private void GrowCaves(DecorHints hints, int[] ids)
    {
        var tunnel = new bool[Owner.Length];
        foreach (var (path, width) in hints.Tunnels)
            for (var k = 1; k < path.Count; k++)
            {
                Vec2 a = path[k - 1], b = path[k];
                var reach = width / 2;
                int x0 = (int)Math.Floor((Math.Min(a.X, b.X) - reach) * S), x1 = (int)Math.Ceiling((Math.Max(a.X, b.X) + reach) * S);
                int y0 = (int)Math.Floor((Math.Min(a.Y, b.Y) - reach) * S), y1 = (int)Math.Ceiling((Math.Max(a.Y, b.Y) + reach) * S);
                for (var j = Math.Max(0, y0); j < Math.Min(Rows, y1); j++)
                    for (var i = Math.Max(0, x0); i < Math.Min(Cols, x1); i++)
                    {
                        var p = j * Cols + i;
                        if (Geo.DistanceToSegment(PointOf(p), a, b) <= reach) tunnel[p] = true;
                    }
            }

        var frontier = Enumerable.Range(0, ids.Length).Where(p => ids[p] >= 0).ToList();
        for (var step = 0; step < 3 * S && frontier.Count > 0; step++)
        {
            var next = new List<int>();
            foreach (var p in frontier)
                foreach (var q in Neighbors4(p))
                {
                    if (ids[q] >= 0 || Owner[q] == Rock || tunnel[q]) continue;
                    ids[q] = ids[p];
                    next.Add(q);
                }
            frontier = next;
        }
    }

    private void Measure()
    {
        foreach (var room in Rooms)
        {
            double x = 0, y = 0;
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var p in room.Samples)
            {
                var at = PointOf(p);
                x += at.X;
                y += at.Y;
                minX = Math.Min(minX, at.X);
                minY = Math.Min(minY, at.Y);
                maxX = Math.Max(maxX, at.X);
                maxY = Math.Max(maxY, at.Y);
            }
            room.Centroid = new Vec2(x / room.Samples.Count, y / room.Samples.Count);
            (room.MinX, room.MinY, room.MaxX, room.MaxY) =
                (minX - 0.5 / S, minY - 0.5 / S, maxX + 0.5 / S, maxY + 0.5 / S);
            FindHeart(room);
        }
    }

    /// <summary>Distância até fora da sala, ponto a ponto (em passos), e o ponto mais fundo.</summary>
    private void FindHeart(DecorRoom room)
    {
        var distance = new Dictionary<int, int>(room.Samples.Count);
        var queue = new Queue<int>();
        foreach (var p in room.Samples)
        {
            int i = p % Cols, j = p / Cols;
            if (i == 0 || j == 0 || i == Cols - 1 || j == Rows - 1 ||
                Neighbors4(p).Any(q => Owner[q] != room.Id))
            {
                distance[p] = 1;
                queue.Enqueue(p);
            }
        }
        while (queue.TryDequeue(out var p))
            foreach (var q in Neighbors4(p))
            {
                if (Owner[q] != room.Id || distance.ContainsKey(q)) continue;
                distance[q] = distance[p] + 1;
                queue.Enqueue(q);
            }

        var best = room.Samples[0];
        var score = double.MinValue;
        foreach (var p in room.Samples)
        {
            // No empate (um salão comprido), o mais perto do meio.
            var value = distance.GetValueOrDefault(p) * 10 - Vec2.Distance(PointOf(p), room.Centroid);
            if (value <= score) continue;
            score = value;
            best = p;
        }
        room.Heart = PointOf(best);
        room.Clearance = distance.GetValueOrDefault(best) / (double)S;
    }

    // ---------- Paredes e cantos ----------

    private void FindWalls()
    {
        foreach (var loop in Map.Loops)
        {
            var corners = Simplify(loop, RunTolerance);
            if (corners.Count < 3) continue;
            var count = corners.Count;
            var edges = new List<(Vec2 A, Vec2 B, Vec2 Inward)>(count);
            for (var i = 0; i < count; i++)
            {
                Vec2 a = corners[i], b = corners[(i + 1) % count];
                edges.Add((a, b, (b - a).Unit.Perp));
            }

            foreach (var (a, b, inward) in edges) AddWall(a, b, inward);

            for (var i = 0; i < count; i++)
            {
                var (a, b, inwardA) = edges[(i + count - 1) % count];
                var (c, d, inwardB) = edges[i];
                Vec2 first = (b - a).Unit, second = (d - c).Unit;
                if (Vec2.Distance(a, b) < 0.9 || Vec2.Distance(c, d) < 0.9) continue;
                var turn = Math.Atan2(first.Cross(second), first.Dot(second)) * (180 / Math.PI);
                if (turn is < 55 or > 125) continue;
                var into = (inwardA + inwardB).Unit;
                var owner = OwnerAt(c + into * 0.45);
                if (owner == Rock) owner = OwnerAt(c + into * 0.7);
                if (owner == Rock) continue;
                var corner = new DecorCorner(
                    c, into, new DecorWall(a, b, inwardA, owner), new DecorWall(c, d, inwardB, owner));
                if (owner >= 0) Rooms[owner].Corners.Add(corner);
                else HallCorners.Add(corner);
            }
        }
    }

    /// <summary>Corta um trecho onde muda a sala do outro lado (uma parede que passa por dois lugares).</summary>
    private void AddWall(Vec2 a, Vec2 b, Vec2 inward)
    {
        var length = Vec2.Distance(a, b);
        if (length < 0.7) return;
        var along = (b - a).Unit;
        var steps = Math.Max(1, (int)Math.Ceiling(length / 0.25));
        var owners = new int[steps];
        for (var k = 0; k < steps; k++)
        {
            var at = a + along * ((k + 0.5) * length / steps);
            var owner = OwnerAt(at + inward * 0.32);
            if (owner == Rock) owner = OwnerAt(at + inward * 0.6);
            owners[k] = owner;
        }

        var start = 0;
        for (var k = 1; k <= steps; k++)
        {
            if (k < steps && owners[k] == owners[start]) continue;
            double from = start * length / steps, to = k * length / steps;
            if (to - from >= 0.7 && owners[start] != Rock)
            {
                var wall = new DecorWall(a + along * from, a + along * to, inward, owners[start]);
                if (owners[start] >= 0) Rooms[owners[start]].Walls.Add(wall);
                else HallWalls.Add(wall);
            }
            start = k;
        }
    }

    /// <summary>Ramer-Douglas-Peucker num contorno fechado.</summary>
    internal static List<Vec2> Simplify(IReadOnlyList<Vec2> loop, double tolerance)
    {
        var count = loop.Count;
        if (count < 4) return [.. loop];
        var far = 0;
        for (var i = 1; i < count; i++)
            if (Vec2.DistanceSquared(loop[i], loop[0]) > Vec2.DistanceSquared(loop[far], loop[0])) far = i;
        var keep = new bool[count];
        keep[0] = keep[far] = true;
        var stack = new Stack<(int From, int To)>();
        stack.Push((0, far));
        stack.Push((far, count));
        while (stack.TryPop(out var span))
        {
            var (from, to) = span;
            Vec2 a = loop[from], b = loop[to % count];
            var worst = tolerance;
            var split = -1;
            for (var i = from + 1; i < to; i++)
            {
                var d = Geo.DistanceToSegment(loop[i], a, b);
                if (d <= worst) continue;
                worst = d;
                split = i;
            }
            if (split < 0) continue;
            keep[split] = true;
            stack.Push((from, split));
            stack.Push((split, to));
        }
        return Enumerable.Range(0, count).Where(i => keep[i]).Select(i => loop[i]).ToList();
    }

    // ---------- Entradas ----------

    private void FindMouths()
    {
        foreach (var room in Rooms)
        {
            var edge = new Dictionary<int, (Vec2 Middle, Vec2 Inward, int Count)>();
            foreach (var p in room.Samples)
            {
                foreach (var q in Neighbors4(p))
                {
                    if (Owner[q] == Rock || Owner[q] == room.Id) continue;
                    Vec2 inside = PointOf(p), outside = PointOf(q);
                    var seen = edge.GetValueOrDefault(p);
                    edge[p] = (seen.Middle + Vec2.Lerp(inside, outside, 0.5), seen.Inward + (inside - outside).Unit,
                        seen.Count + 1);
                }
            }

            var pending = new SortedSet<int>(edge.Keys);
            while (pending.Count > 0)
            {
                var start = pending.Min;
                pending.Remove(start);
                var cluster = new List<int>();
                var stack = new Stack<int>();
                stack.Push(start);
                while (stack.TryPop(out var p))
                {
                    cluster.Add(p);
                    int i = p % Cols, j = p / Cols;
                    for (var dy = -1; dy <= 1; dy++)
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var q = (j + dy) * Cols + i + dx;
                            if (pending.Remove(q)) stack.Push(q);
                        }
                }

                Vec2 middle = Vec2.Zero, inward = Vec2.Zero;
                var total = 0;
                foreach (var p in cluster)
                {
                    var (m, n, c) = edge[p];
                    middle += m;
                    inward += n;
                    total += c;
                }
                middle /= total;
                inward = inward.Unit;
                if (inward == default) inward = (room.Centroid - middle).Unit;
                var across = inward.Perp;
                double low = double.MaxValue, high = double.MinValue;
                foreach (var p in cluster)
                {
                    var v = (PointOf(p) - middle).Dot(across);
                    low = Math.Min(low, v);
                    high = Math.Max(high, v);
                }
                cluster.Sort();
                room.Mouths.Add(new DecorMouth(middle + across * ((low + high) / 2), inward, high - low + 1.0 / S, cluster));
            }
        }
    }

    // ---------- Objetos, eixo e distâncias ----------

    private void AssignItems()
    {
        foreach (var item in Sketch.Items)
        {
            var at = new Vec2(item.X, item.Y);
            var owner = OwnerAt(at);
            if (owner >= 0) Rooms[owner].Items.Add(item);
        }
    }

    private void Frames()
    {
        foreach (var room in Rooms)
        {
            // Histograma dos ângulos das paredes (módulo 90), pesado pelo comprimento.
            var weights = new double[18];
            foreach (var wall in room.Walls)
            {
                var angle = Mod90(wall.Along.AngleDeg);
                weights[(int)(angle / 5) % 18] += wall.Length * wall.Length;
            }
            var best = 0;
            for (var k = 1; k < 18; k++)
                if (Smooth(k) > Smooth(best) + 1e-9) best = k;
            double sum = 0, total = 0;
            var center = best * 5 + 2.5;
            foreach (var wall in room.Walls)
            {
                var offset = Math.IEEERemainder(Mod90(wall.Along.AngleDeg) - center, 90);
                if (Math.Abs(offset) > 7) continue;
                sum += offset * wall.Length;
                total += wall.Length;
            }
            // Numa sala redonda nenhuma direção domina: vale o eixo da folha. Os formatos gerados (menos
            // as grutas) são todos em esquadro.
            var long_ = room.Walls.Where(w => w.Length >= 2.2 &&
                Math.Abs(Math.IEEERemainder(Mod90(w.Along.AngleDeg) - center, 90)) <= 7).Sum(w => w.Length);
            var dominant = long_ >= 0.4 * room.Perimeter;
            var axis = total > 0 && dominant ? Math.IEEERemainder(center + sum / total, 90) : 0;
            room.AxisAngle = Math.Abs(axis) < 1.5 || Hints is { Style: not LayoutStyle.Cave } ? 0 : axis;

            var u = Vec2.FromAngle(room.AxisAngle);
            var v = u.Perp;
            double minU = double.MaxValue, maxU = double.MinValue, minV = double.MaxValue, maxV = double.MinValue;
            foreach (var p in room.Samples)
            {
                var at = PointOf(p);
                double a = at.Dot(u), b = at.Dot(v);
                minU = Math.Min(minU, a);
                maxU = Math.Max(maxU, a);
                minV = Math.Min(minV, b);
                maxV = Math.Max(maxV, b);
            }
            double w = maxU - minU + 1.0 / S, h = maxV - minV + 1.0 / S;
            room.ShortSide = Math.Min(w, h);
            room.LongSide = Math.Max(w, h);

            var straight = room.Walls.Where(x => x.Length >= 1.8).Sum(x => x.Length);
            room.Natural = Hints?.Style == LayoutStyle.Cave ||
                           (Hints is null && room.Perimeter > 8 && straight < 0.3 * room.Perimeter);

            double Smooth(int k) => weights[k] * 2 + weights[(k + 1) % 18] + weights[(k + 17) % 18];
        }

        static double Mod90(double degrees)
        {
            var angle = degrees % 90;
            return angle < 0 ? angle + 90 : angle;
        }
    }

    /// <summary>Quantos passos da entrada (a escada) até cada sala.</summary>
    private void Depths()
    {
        var entrance = Sketch.Items.FirstOrDefault(i => i.Type == Tile.Entrance);
        var start = entrance is null ? -1 : SampleAt(new Vec2(entrance.X, entrance.Y));
        if (start < 0 && Rooms.Count > 0) start = SampleAt(Rooms[0].Heart);
        if (start < 0 || Owner[start] == Rock) return;
        var pass = (bool[])Grid.Set.Clone();
        var distance = Grid.Distances(start, pass);
        foreach (var room in Rooms)
            foreach (var p in room.Samples)
                if (distance[p] >= 0 && distance[p] < room.Depth)
                    room.Depth = distance[p];
    }
}
