using SkiaSharp;

namespace DungeonPainter.Core;

/// <summary>
/// Um mapa gerado são milhares de retângulos de quadrados inteiros. Em vez de uni-los um a um, marca
/// os quadrados e contorna o que ficou marcado: exato e muito mais rápido.
/// </summary>
internal sealed class GridOutline
{
    private readonly int _width;
    private readonly int _height;
    private readonly bool[] _rooms;
    private readonly bool[] _corridors;

    private GridOutline(int width, int height)
    {
        _width = width;
        _height = height;
        _rooms = new bool[width * height];
        _corridors = new bool[width * height];
    }

    /// <summary>
    /// Marca as primeiras formas que são retângulos de quadrados inteiros (sala ou chão de corredor)
    /// dentro do mapa. <paramref name="count"/> diz quantas foram; null se não houver nenhuma.
    /// </summary>
    public static GridOutline? Take(IReadOnlyList<SketchShape> shapes, int width, int height, out int count)
    {
        count = 0;
        GridOutline? grid = null;
        while (count < shapes.Count && Cells(shapes[count], width, height) is { } cells)
        {
            grid ??= new GridOutline(width, height);
            var layer = shapes[count].Kind == ShapeKind.Room ? grid._rooms : grid._corridors;
            for (var y = cells.Top; y < cells.Bottom; y++)
                Array.Fill(layer, true, y * width + cells.Left, cells.Width);
            count++;
        }
        return grid;
    }

    /// <summary>Os quadrados de um retângulo alinhado em coordenadas inteiras; null se não for um.</summary>
    private static SKRectI? Cells(SketchShape shape, int width, int height)
    {
        var points = shape.Points;
        if (shape.Kind is not (ShapeKind.Room or ShapeKind.CorridorArea) || points.Count != 4) return null;
        foreach (var p in points)
            if (p.X != Math.Floor(p.X) || p.Y != Math.Floor(p.Y) || p.X < 0 || p.Y < 0 || p.X > width || p.Y > height)
                return null;

        // Cada lado muda só uma das coordenadas, alternando.
        for (var i = 0; i < 4; i++)
        {
            StrokePoint a = points[i], b = points[(i + 1) % 4], c = points[(i + 2) % 4];
            if ((a.X == b.X) == (a.Y == b.Y) || (a.X == b.X) == (b.X == c.X)) return null;
        }
        int left = (int)points.Min(p => p.X), right = (int)points.Max(p => p.X);
        int top = (int)points.Min(p => p.Y), bottom = (int)points.Max(p => p.Y);
        return new SKRectI(left, top, right, bottom);
    }

    /// <summary>O contorno das salas, dentro dos limites dados.</summary>
    public SKPath Rooms(SKRectI limits) => Trace(limits, i => _rooms[i]);

    public SKPath Corridors(SKRectI limits) => Trace(limits, i => _corridors[i]);

    /// <summary>O contorno de todo o chão, dentro dos limites dados.</summary>
    public SKPath Floor(SKRectI limits) => Trace(limits, i => _rooms[i] || _corridors[i]);

    private static readonly (int X, int Y)[] Steps = [(1, 0), (0, 1), (-1, 0), (0, -1)]; // L, S, O, N

    private SKPath Trace(SKRectI limits, Func<int, bool> filled)
    {
        bool Filled(int x, int y) =>
            x >= limits.Left && x < limits.Right && y >= limits.Top && y < limits.Bottom &&
            x >= 0 && x < _width && y >= 0 && y < _height && filled(y * _width + x);

        // As arestas de borda, com o quadrado cheio sempre à direita de quem anda por elas.
        var columns = _width + 1;
        var outgoing = new byte[columns * (_height + 1)];
        for (var y = 0; y < _height; y++)
        {
            for (var x = 0; x < _width; x++)
            {
                if (!Filled(x, y)) continue;
                if (!Filled(x, y - 1)) outgoing[y * columns + x] |= 1;
                if (!Filled(x + 1, y)) outgoing[y * columns + x + 1] |= 2;
                if (!Filled(x, y + 1)) outgoing[(y + 1) * columns + x + 1] |= 4;
                if (!Filled(x - 1, y)) outgoing[(y + 1) * columns + x] |= 8;
            }
        }

        using var builder = new SKPathBuilder { FillType = SKPathFillType.EvenOdd };
        var corners = new List<SKPoint>();
        for (var start = 0; start < outgoing.Length; start++)
        {
            while (outgoing[start] != 0)
            {
                var first = System.Numerics.BitOperations.TrailingZeroCount((uint)outgoing[start]);
                corners.Clear();
                int vertex = start, direction = first;
                while (true)
                {
                    outgoing[vertex] &= (byte)~(1 << direction);
                    vertex += Steps[direction].Y * columns + Steps[direction].X;

                    // Onde dois quadrados se tocam só na diagonal, vira à direita: cada um fica no seu contorno.
                    var next = -1;
                    foreach (var turn in (ReadOnlySpan<int>)[1, 0, 3])
                    {
                        var candidate = (direction + turn) % 4;
                        if ((outgoing[vertex] & (1 << candidate)) == 0 && !(vertex == start && candidate == first))
                            continue;
                        next = candidate;
                        break;
                    }
                    if (next < 0) break;
                    if (next != direction) corners.Add(new SKPoint(vertex % columns, vertex / columns));
                    if (vertex == start && next == first) break;
                    direction = next;
                }
                if (corners.Count >= 3) builder.AddPoly(corners.ToArray(), close: true);
            }
        }
        return builder.Detach();
    }
}
