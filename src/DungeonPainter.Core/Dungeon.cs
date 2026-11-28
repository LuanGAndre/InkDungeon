namespace DungeonPainter.Core;

public enum Tile : byte
{
    Wall,
    Floor,
    Corridor,
    Door,
    Entrance,
    Exit,
    Treasure,
    Trap,

    /// <summary>Móvel ou enfeite. Só no desenho livre.</summary>
    Decor,
}

public readonly record struct Point(int X, int Y);

/// <summary>Sala retangular. X e Y são o canto superior esquerdo, em células.</summary>
public sealed record Room(int X, int Y, int Width, int Height)
{
    public int Right => X + Width - 1;
    public int Bottom => Y + Height - 1;
    public Point Center => new(X + Width / 2, Y + Height / 2);
    public bool Contains(Point p) => p.X >= X && p.X <= Right && p.Y >= Y && p.Y <= Bottom;
}

/// <summary>Mapa gerado: uma grade de células mais a lista de salas.</summary>
public sealed class Dungeon
{
    private readonly Tile[,] _tiles;
    private readonly bool[,] _roomGround;

    public Dungeon(int width, int height, int seed)
    {
        Width = width;
        Height = height;
        Seed = seed;
        _tiles = new Tile[width, height]; // tudo começa como parede
        _roomGround = new bool[width, height];
    }

    /// <summary>
    /// True se o chão da célula é de sala, mesmo com um objeto em cima (armadilha, baú, porta).
    /// É o que decide qual piso desenhar.
    /// </summary>
    public bool IsRoomGround(int x, int y) => InBounds(x, y) && _roomGround[x, y];

    internal void MarkRoomGround(int x, int y) => _roomGround[x, y] = true;

    public int Width { get; }
    public int Height { get; }
    public int Seed { get; }
    public List<Room> Rooms { get; } = [];
    public Point Entrance { get; internal set; }
    public Point Exit { get; internal set; }

    public Tile this[int x, int y]
    {
        get => _tiles[x, y];
        internal set => _tiles[x, y] = value;
    }

    public Tile this[Point p]
    {
        get => _tiles[p.X, p.Y];
        internal set => _tiles[p.X, p.Y] = value;
    }

    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    public bool IsWalkable(int x, int y) => InBounds(x, y) && _tiles[x, y] != Tile.Wall;

    /// <summary>Parede que encosta em alguma célula andável (inclui diagonais).</summary>
    public bool IsVisibleWall(int x, int y)
    {
        if (_tiles[x, y] != Tile.Wall) return false;
        for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
                if (IsWalkable(x + dx, y + dy)) return true;
        return false;
    }

    /// <summary>Distância em passos a partir de um ponto; -1 onde não dá para chegar.</summary>
    public int[,] DistancesFrom(Point start)
    {
        var dist = new int[Width, Height];
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
                dist[x, y] = -1;

        var queue = new Queue<Point>();
        dist[start.X, start.Y] = 0;
        queue.Enqueue(start);

        ReadOnlySpan<(int, int)> steps = [(1, 0), (-1, 0), (0, 1), (0, -1)];
        while (queue.Count > 0)
        {
            var p = queue.Dequeue();
            foreach (var (dx, dy) in steps)
            {
                int nx = p.X + dx, ny = p.Y + dy;
                if (!IsWalkable(nx, ny) || dist[nx, ny] >= 0) continue;
                dist[nx, ny] = dist[p.X, p.Y] + 1;
                queue.Enqueue(new Point(nx, ny));
            }
        }
        return dist;
    }
}
