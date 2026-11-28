namespace DungeonPainter.Core;

public sealed record GeneratorOptions
{
    public int Width { get; init; } = 60;
    public int Height { get; init; } = 40;

    /// <summary>Menor pedaço em que o mapa pode ser dividido. Valores menores geram mais salas.</summary>
    public int MinLeafSize { get; init; } = 10;
    public int MinRoomSize { get; init; } = 4;

    /// <summary>Chance de cada sala ganhar um corredor extra, criando caminhos alternativos.</summary>
    public double ExtraCorridorChance { get; init; } = 0.15;
    public double TreasureChance { get; init; } = 0.35;
    public double TrapChance { get; init; } = 0.03;

    /// <summary>Chance de cada sala (fora a da entrada) ter armadilhas.</summary>
    public double RoomTrapChance { get; init; }

    /// <summary>Uma sala com armadilhas recebe de 1 até este número.</summary>
    public int MaxTrapsPerRoom { get; init; } = 3;

    /// <summary>False deixa as entradas das salas abertas.</summary>
    public bool Doors { get; init; } = true;
}

/// <summary>
/// Gera masmorras por particionamento binário do espaço (BSP): divide o mapa em pedaços,
/// põe uma sala em cada pedaço e liga os pedaços irmãos com corredores.
/// A mesma semente com as mesmas opções sempre gera o mesmo mapa.
/// </summary>
public static class DungeonGenerator
{
    public static Dungeon Generate(int seed, GeneratorOptions? options = null)
    {
        var o = options ?? new GeneratorOptions();
        Validate(o);

        var rng = new Random(seed);
        var dungeon = new Dungeon(o.Width, o.Height, seed);

        var root = new Node(0, 0, o.Width, o.Height);
        Split(root, o, rng);
        PlaceRooms(root, dungeon, o, rng);
        ConnectSiblings(root, dungeon, rng);
        AddExtraCorridors(dungeon, o, rng);
        if (o.Doors) PlaceDoors(dungeon);
        PlaceEntranceAndExit(dungeon, rng);
        PlaceTreasure(dungeon, o, rng);
        PlaceTraps(dungeon, o, rng);
        PlaceRoomTraps(dungeon, o);

        return dungeon;
    }

    private static void Validate(GeneratorOptions o)
    {
        if (o.MinRoomSize < 3)
            throw new ArgumentException("MinRoomSize precisa ser pelo menos 3.");
        if (o.MinLeafSize < o.MinRoomSize + 2)
            throw new ArgumentException("MinLeafSize precisa ser pelo menos MinRoomSize + 2.");
        if (o.Width < o.MinLeafSize || o.Height < o.MinLeafSize)
            throw new ArgumentException("Width e Height precisam ser pelo menos MinLeafSize.");
    }

    // ---------- BSP ----------

    private sealed class Node(int x, int y, int width, int height)
    {
        public int X { get; } = x;
        public int Y { get; } = y;
        public int Width { get; } = width;
        public int Height { get; } = height;
        public Node? Left { get; set; }
        public Node? Right { get; set; }
        public Room? Room { get; set; }
    }

    private static void Split(Node node, GeneratorOptions o, Random rng)
    {
        var canSplitVertically = node.Width >= o.MinLeafSize * 2;
        var canSplitHorizontally = node.Height >= o.MinLeafSize * 2;
        if (!canSplitVertically && !canSplitHorizontally) return;

        // Corta o lado mais comprido para evitar pedaços muito finos.
        bool vertical;
        if (!canSplitHorizontally) vertical = true;
        else if (!canSplitVertically) vertical = false;
        else if (node.Width > node.Height * 1.25) vertical = true;
        else if (node.Height > node.Width * 1.25) vertical = false;
        else vertical = rng.Next(2) == 0;

        if (vertical)
        {
            var cut = rng.Next(o.MinLeafSize, node.Width - o.MinLeafSize + 1);
            node.Left = new Node(node.X, node.Y, cut, node.Height);
            node.Right = new Node(node.X + cut, node.Y, node.Width - cut, node.Height);
        }
        else
        {
            var cut = rng.Next(o.MinLeafSize, node.Height - o.MinLeafSize + 1);
            node.Left = new Node(node.X, node.Y, node.Width, cut);
            node.Right = new Node(node.X, node.Y + cut, node.Width, node.Height - cut);
        }

        Split(node.Left, o, rng);
        Split(node.Right, o, rng);
    }

    private static void PlaceRooms(Node node, Dungeon dungeon, GeneratorOptions o, Random rng)
    {
        if (node.Left is not null && node.Right is not null)
        {
            PlaceRooms(node.Left, dungeon, o, rng);
            PlaceRooms(node.Right, dungeon, o, rng);
            return;
        }

        // Deixa uma célula de margem em volta, para sempre sobrar parede entre salas.
        var width = rng.Next(o.MinRoomSize, node.Width - 2 + 1);
        var height = rng.Next(o.MinRoomSize, node.Height - 2 + 1);
        var x = node.X + 1 + rng.Next(node.Width - 2 - width + 1);
        var y = node.Y + 1 + rng.Next(node.Height - 2 - height + 1);

        var room = new Room(x, y, width, height);
        node.Room = room;
        dungeon.Rooms.Add(room);

        for (var ry = room.Y; ry <= room.Bottom; ry++)
        {
            for (var rx = room.X; rx <= room.Right; rx++)
            {
                dungeon[rx, ry] = Tile.Floor;
                dungeon.MarkRoomGround(rx, ry);
            }
        }
    }

    // ---------- Corredores ----------

    private static void ConnectSiblings(Node node, Dungeon dungeon, Random rng)
    {
        if (node.Left is null || node.Right is null) return;

        ConnectSiblings(node.Left, dungeon, rng);
        ConnectSiblings(node.Right, dungeon, rng);

        var a = PickRoom(node.Left, rng);
        var b = PickRoom(node.Right, rng);
        CarveCorridor(dungeon, a.Center, b.Center, rng);
    }

    private static Room PickRoom(Node node, Random rng)
    {
        while (node.Room is null)
            node = rng.Next(2) == 0 ? node.Left! : node.Right!;
        return node.Room;
    }

    private static void AddExtraCorridors(Dungeon dungeon, GeneratorOptions o, Random rng)
    {
        if (dungeon.Rooms.Count < 3) return;

        foreach (var room in dungeon.Rooms)
        {
            if (rng.NextDouble() >= o.ExtraCorridorChance) continue;
            var other = dungeon.Rooms[rng.Next(dungeon.Rooms.Count)];
            if (other != room) CarveCorridor(dungeon, room.Center, other.Center, rng);
        }
    }

    /// <summary>
    /// Corredor entre dois pontos. Só escava parede, então salas ficam intactas.
    /// Tenta os dois formatos em L; se os dois criarem uma passagem com duas células de largura
    /// (colada em outro corredor ou na lateral de uma sala), procura um desvio.
    /// </summary>
    private static void CarveCorridor(Dungeon dungeon, Point from, Point to, Random rng)
    {
        var horizontalFirst = rng.Next(2) == 0;
        if (TryCarveL(dungeon, from, to, horizontalFirst) || TryCarveL(dungeon, from, to, !horizontalFirst))
            return;

        foreach (var p in FindRoute(dungeon, from, to))
            if (dungeon[p] == Tile.Wall) dungeon[p] = Tile.Corridor;
    }

    /// <summary>Escava um L. Se ele alargar alguma passagem, desfaz tudo e devolve false.</summary>
    private static bool TryCarveL(Dungeon dungeon, Point from, Point to, bool horizontalFirst)
    {
        var corner = horizontalFirst ? new Point(to.X, from.Y) : new Point(from.X, to.Y);
        var carved = new List<Point>();
        CarveLine(dungeon, from, corner, carved);
        CarveLine(dungeon, corner, to, carved);

        if (!carved.Exists(p => IsInWideArea(dungeon, p, []))) return true;

        foreach (var p in carved) dungeon[p] = Tile.Wall;
        return false;
    }

    private static void CarveLine(Dungeon dungeon, Point from, Point to, List<Point> carved)
    {
        var dx = Math.Sign(to.X - from.X);
        var dy = Math.Sign(to.Y - from.Y);
        var p = from;
        while (true)
        {
            if (dungeon[p] == Tile.Wall)
            {
                dungeon[p] = Tile.Corridor;
                carved.Add(p);
            }
            if (p == to) break;
            p = new Point(p.X + dx, p.Y + dy);
        }
    }

    /// <summary>
    /// True se a célula entra em algum bloco 2x2 totalmente andável.
    /// Células em <paramref name="planned"/> contam como andáveis, mesmo ainda não escavadas.
    /// </summary>
    private static bool IsInWideArea(Dungeon dungeon, Point p, ReadOnlySpan<Point> planned)
    {
        for (var top = p.Y - 1; top <= p.Y; top++)
        {
            for (var left = p.X - 1; left <= p.X; left++)
            {
                if (IsOpen(dungeon, left, top, planned) && IsOpen(dungeon, left + 1, top, planned) &&
                    IsOpen(dungeon, left, top + 1, planned) && IsOpen(dungeon, left + 1, top + 1, planned))
                    return true;
            }
        }
        return false;
    }

    private static bool IsOpen(Dungeon dungeon, int x, int y, ReadOnlySpan<Point> planned)
    {
        if (dungeon.IsWalkable(x, y)) return true;
        foreach (var p in planned)
            if (p.X == x && p.Y == y) return true;
        return false;
    }

    // Direções em pares opostos: o oposto de d é d ^ 1.
    private static readonly Point[] Directions = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    private const int StepCost = 10;
    private const int DigCost = 2;
    private const int TurnCost = 5;
    private const int WidenPenalty = 100_000; // só vale a pena se não houver nenhum outro caminho

    /// <summary>
    /// Caminho mais barato (A*) que não alarga passagens. Curvas e escavação custam um pouco mais,
    /// para o desvio reaproveitar o que já existe e continuar com cara de corredor.
    /// </summary>
    private static List<Point> FindRoute(Dungeon dungeon, Point from, Point to)
    {
        // Estado = célula + direção de chegada, para dar para cobrar as curvas.
        var states = dungeon.Width * dungeon.Height * Directions.Length;
        var cost = new int[states];
        var previous = new int[states];
        Array.Fill(cost, int.MaxValue);
        Array.Fill(previous, -1);

        int StateOf(Point p, int direction) => (p.Y * dungeon.Width + p.X) * Directions.Length + direction;
        Point CellOf(int state)
        {
            var cell = state / Directions.Length;
            return new Point(cell % dungeon.Width, cell / dungeon.Width);
        }

        // Heurística do A*: nenhum passo custa menos que StepCost.
        int Remaining(Point p) => StepCost * (Math.Abs(p.X - to.X) + Math.Abs(p.Y - to.Y));

        // A ordem de chegada desempata custos iguais, para a mesma semente dar sempre o mesmo mapa.
        var queue = new PriorityQueue<(int State, int Cost), (int Estimate, int Remaining, int Order)>();
        var order = 0;
        void Enqueue(int state, int soFar)
        {
            var remaining = Remaining(CellOf(state));
            queue.Enqueue((state, soFar), (soFar + remaining, remaining, order++));
        }

        for (var d = 0; d < Directions.Length; d++)
        {
            var start = StateOf(from, d);
            cost[start] = 0;
            Enqueue(start, 0);
        }

        Span<Point> trail = stackalloc Point[4];
        while (queue.TryDequeue(out var entry, out _))
        {
            var (state, soFar) = entry;
            if (soFar > cost[state]) continue;

            var current = CellOf(state);
            if (current == to)
            {
                var route = new List<Point>();
                for (var s = state; s >= 0; s = previous[s]) route.Add(CellOf(s));
                route.Reverse();
                return route;
            }

            var direction = state % Directions.Length;
            for (var d = 0; d < Directions.Length; d++)
            {
                if (d == (direction ^ 1)) continue; // sem meia-volta

                var next = new Point(current.X + Directions[d].X, current.Y + Directions[d].Y);
                // Nunca escava a borda do mapa.
                if (next.X < 1 || next.Y < 1 || next.X > dungeon.Width - 2 || next.Y > dungeon.Height - 2) continue;

                var total = soFar + StepCost + (d == direction ? 0 : TurnCost);
                if (dungeon[next] == Tile.Wall)
                {
                    total += DigCost;

                    // A célula nova mais as últimas do caminho ainda não estão escavadas.
                    var length = 0;
                    trail[length++] = next;
                    for (var s = state; s >= 0 && length < trail.Length; s = previous[s]) trail[length++] = CellOf(s);
                    if (IsInWideArea(dungeon, next, trail[..length])) total += WidenPenalty;
                }

                var nextState = StateOf(next, d);
                if (total >= cost[nextState]) continue;
                cost[nextState] = total;
                previous[nextState] = state;
                Enqueue(nextState, total);
            }
        }

        throw new InvalidOperationException("Não foi possível ligar duas salas.");
    }

    // ---------- Conteúdo ----------

    /// <summary>Porta onde um corredor entra numa sala passando por um vão de uma célula.</summary>
    internal static void PlaceDoors(Dungeon dungeon)
    {
        for (var y = 1; y < dungeon.Height - 1; y++)
        {
            for (var x = 1; x < dungeon.Width - 1; x++)
            {
                if (dungeon[x, y] != Tile.Corridor) continue;

                Tile left = dungeon[x - 1, y], right = dungeon[x + 1, y];
                Tile up = dungeon[x, y - 1], down = dungeon[x, y + 1];

                var touchesRoom = left == Tile.Floor || right == Tile.Floor || up == Tile.Floor || down == Tile.Floor;
                var nextToDoor = left == Tile.Door || right == Tile.Door || up == Tile.Door || down == Tile.Door;
                var framed = (left == Tile.Wall && right == Tile.Wall) || (up == Tile.Wall && down == Tile.Wall);

                if (touchesRoom && framed && !nextToDoor) dungeon[x, y] = Tile.Door;
            }
        }
    }

    private static void PlaceEntranceAndExit(Dungeon dungeon, Random rng)
    {
        var entrance = dungeon.Rooms[rng.Next(dungeon.Rooms.Count)].Center;
        dungeon.Entrance = entrance;
        dungeon[entrance] = Tile.Entrance;

        // A saída fica na sala mais distante da entrada, andando pelo mapa.
        var dist = dungeon.DistancesFrom(entrance);
        var exit = entrance;
        foreach (var room in dungeon.Rooms)
        {
            var c = room.Center;
            if (dist[c.X, c.Y] > dist[exit.X, exit.Y]) exit = c;
        }

        // Mapa pequeno, com uma sala só: a saída vai para a célula mais distante dentro dela.
        if (exit == entrance)
        {
            for (var y = 0; y < dungeon.Height; y++)
                for (var x = 0; x < dungeon.Width; x++)
                    if (dist[x, y] > dist[exit.X, exit.Y]) exit = new Point(x, y);
        }

        dungeon.Exit = exit;
        dungeon[exit] = Tile.Exit;
    }

    private static void PlaceTreasure(Dungeon dungeon, GeneratorOptions o, Random rng)
    {
        foreach (var room in dungeon.Rooms)
        {
            if (rng.NextDouble() >= o.TreasureChance) continue;
            var p = new Point(rng.Next(room.X, room.Right + 1), rng.Next(room.Y, room.Bottom + 1));
            if (dungeon[p] == Tile.Floor) dungeon[p] = Tile.Treasure;
        }
    }

    private static void PlaceTraps(Dungeon dungeon, GeneratorOptions o, Random rng)
    {
        for (var y = 0; y < dungeon.Height; y++)
            for (var x = 0; x < dungeon.Width; x++)
                if (dungeon[x, y] == Tile.Corridor && rng.NextDouble() < o.TrapChance)
                    dungeon[x, y] = Tile.Trap;
    }

    private static void PlaceRoomTraps(Dungeon dungeon, GeneratorOptions o)
    {
        if (o.RoomTrapChance <= 0 || o.MaxTrapsPerRoom < 1) return;

        // Sequência própria: ligar as armadilhas nas salas não muda o resto do mapa.
        var rng = new Random(unchecked((int)((uint)dungeon.Seed * 2654435761u ^ 0x52A7u)));
        foreach (var room in dungeon.Rooms)
        {
            if (room.Contains(dungeon.Entrance)) continue; // o grupo começa em paz
            if (rng.NextDouble() >= o.RoomTrapChance) continue;

            var free = new List<Point>();
            for (var y = room.Y; y <= room.Bottom; y++)
                for (var x = room.X; x <= room.Right; x++)
                    if (dungeon[x, y] == Tile.Floor) free.Add(new Point(x, y));

            var count = Math.Min(rng.Next(1, o.MaxTrapsPerRoom + 1), free.Count);
            for (var i = 0; i < count; i++)
            {
                var pick = rng.Next(free.Count);
                dungeon[free[pick]] = Tile.Trap;
                free.RemoveAt(pick);
            }
        }
    }
}
