using SkiaSharp;

namespace DungeonPainter.Core.Generation;

/// <summary>
/// O chão numa malha de 4 x 4 pontos por quadrado. Serve para testar ligações, achar lugares
/// para os objetos e, nas cavernas, para alisar o contorno.
/// </summary>
internal sealed class SubGrid
{
    public const int S = 4;

    public SubGrid(int width, int height)
    {
        Width = width;
        Height = height;
        Cols = width * S;
        Rows = height * S;
        Set = new bool[Cols * Rows];
    }

    public int Width { get; }
    public int Height { get; }
    public int Cols { get; }
    public int Rows { get; }
    public bool[] Set { get; }

    public bool this[int i, int j]
    {
        get => i >= 0 && j >= 0 && i < Cols && j < Rows && Set[j * Cols + i];
        set
        {
            if (i >= 0 && j >= 0 && i < Cols && j < Rows) Set[j * Cols + i] = value;
        }
    }

    /// <summary>O chão exatamente como o Skia vai pintar (sem suavização).</summary>
    public static SubGrid FromPath(SKPath floor, int width, int height)
    {
        var grid = new SubGrid(width, height);
        using var bitmap = new SKBitmap(new SKImageInfo(grid.Cols, grid.Rows, SKColorType.Alpha8, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(S);
            using var paint = new SKPaint { IsAntialias = false, Color = SKColors.White };
            canvas.DrawPath(floor, paint);
        }
        var pixels = bitmap.GetPixelSpan();
        var stride = bitmap.RowBytes;
        for (var j = 0; j < grid.Rows; j++)
            for (var i = 0; i < grid.Cols; i++)
                grid.Set[j * grid.Cols + i] = pixels[j * stride + i] > 127;
        return grid;
    }

    /// <summary>Visita os pontos (centros) dentro de um polígono, por linhas de varredura.</summary>
    public void ForEachInside(IReadOnlyList<Vec2> polygon, Action<int> visit)
    {
        double minY = polygon.Min(p => p.Y), maxY = polygon.Max(p => p.Y);
        var firstRow = Math.Max(0, (int)Math.Floor(minY * S - 0.5));
        var lastRow = Math.Min(Rows - 1, (int)Math.Ceiling(maxY * S));
        var crossings = new List<double>(8);
        for (var j = firstRow; j <= lastRow; j++)
        {
            var y = (j + 0.5) / S;
            crossings.Clear();
            for (int k = 0, m = polygon.Count - 1; k < polygon.Count; m = k++)
            {
                Vec2 a = polygon[k], b = polygon[m];
                if ((a.Y > y) != (b.Y > y)) crossings.Add((b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X);
            }
            crossings.Sort();
            for (var c = 0; c + 1 < crossings.Count; c += 2)
            {
                var from = Math.Max(0, (int)Math.Ceiling(crossings[c] * S - 0.5));
                var to = Math.Min(Cols - 1, (int)Math.Floor(crossings[c + 1] * S - 0.5));
                for (var i = from; i <= to; i++) visit(j * Cols + i);
            }
        }
    }

    /// <summary>
    /// Distância em passos (4 direções) a partir de um ponto, andando só onde <paramref name="pass"/>
    /// deixa; -1 onde não chega.
    /// </summary>
    public int[] Distances(int start, bool[] pass, int[]? queueBuffer = null)
    {
        var dist = new int[Cols * Rows];
        Array.Fill(dist, -1);
        if (start < 0 || !pass[start]) return dist;
        var queue = queueBuffer ?? new int[Cols * Rows];
        int head = 0, tail = 0;
        queue[tail++] = start;
        dist[start] = 0;
        while (head < tail)
        {
            var p = queue[head++];
            var i = p % Cols;
            var d = dist[p] + 1;
            if (i > 0) Visit(p - 1);
            if (i < Cols - 1) Visit(p + 1);
            if (p >= Cols) Visit(p - Cols);
            if (p < Cols * (Rows - 1)) Visit(p + Cols);
            continue;

            void Visit(int q)
            {
                if (dist[q] >= 0 || !pass[q]) return;
                dist[q] = d;
                queue[tail++] = q;
            }
        }
        return dist;
    }

    /// <summary>Só os pontos cujos 8 vizinhos também são chão: exige passagens de pelo menos 0,75 quadrado.</summary>
    public bool[] Eroded()
    {
        var result = new bool[Set.Length];
        for (var j = 1; j < Rows - 1; j++)
        {
            for (var i = 1; i < Cols - 1; i++)
            {
                var p = j * Cols + i;
                result[p] = Set[p] && Set[p - 1] && Set[p + 1] && Set[p - Cols] && Set[p + Cols] &&
                            Set[p - Cols - 1] && Set[p - Cols + 1] && Set[p + Cols - 1] && Set[p + Cols + 1];
            }
        }
        return result;
    }

    // ---------- Morfologia (cavernas) ----------

    private static List<(int, int)> Disk(double radius)
    {
        var offsets = new List<(int, int)>();
        var r = (int)Math.Ceiling(radius);
        for (var y = -r; y <= r; y++)
            for (var x = -r; x <= r; x++)
                if ((x != 0 || y != 0) && x * x + y * y <= radius * radius) offsets.Add((x, y));
        return offsets;
    }

    private bool[] Morph(bool[] source, double radius, bool value)
    {
        var result = (bool[])source.Clone();
        var disk = Disk(radius);
        for (var j = 0; j < Rows; j++)
        {
            for (var i = 0; i < Cols; i++)
            {
                if (source[j * Cols + i] != value) continue;
                // Só a borda da região precisa carimbar o disco.
                if (i > 0 && i < Cols - 1 && j > 0 && j < Rows - 1 &&
                    source[j * Cols + i - 1] == value && source[j * Cols + i + 1] == value &&
                    source[(j - 1) * Cols + i] == value && source[(j + 1) * Cols + i] == value)
                    continue;
                foreach (var (dx, dy) in disk)
                {
                    int x = i + dx, y = j + dy;
                    if (x >= 0 && y >= 0 && x < Cols && y < Rows) result[y * Cols + x] = value;
                }
            }
        }
        return result;
    }

    /// <summary>Fecha: apaga lascas de rocha mais finas que o dobro do raio.</summary>
    public void Close(double radius)
    {
        var grown = Morph(Set, radius, true);
        var back = Morph(grown, radius, false);
        back.CopyTo(Set, 0);
    }

    /// <summary>Abre: apaga pontas de chão mais finas que o dobro do raio.</summary>
    public void Open(double radius)
    {
        var shrunk = Morph(Set, radius, false);
        var back = Morph(shrunk, radius, true);
        back.CopyTo(Set, 0);
    }

    /// <summary>Os pedaços ligados (4 vizinhos) de pontos com o valor dado.</summary>
    public List<List<int>> Components(bool value)
    {
        var seen = new bool[Set.Length];
        var parts = new List<List<int>>();
        var stack = new Stack<int>();
        for (var start = 0; start < Set.Length; start++)
        {
            if (seen[start] || Set[start] != value) continue;
            var part = new List<int>();
            seen[start] = true;
            stack.Push(start);
            while (stack.TryPop(out var p))
            {
                part.Add(p);
                var i = p % Cols;
                if (i > 0) Push(p - 1);
                if (i < Cols - 1) Push(p + 1);
                if (p >= Cols) Push(p - Cols);
                if (p < Cols * (Rows - 1)) Push(p + Cols);
            }
            parts.Add(part);
            continue;

            void Push(int q)
            {
                if (seen[q] || Set[q] != value) return;
                seen[q] = true;
                stack.Push(q);
            }
        }
        return parts;
    }

    // ---------- Contorno (marching squares) ----------

    /// <summary>
    /// Contornos fechados do chão, em células. O campo é borrado antes, para as curvas saírem lisas
    /// em vez de em degraus. A borda da malha precisa estar vazia.
    /// </summary>
    public List<List<Vec2>> Contours(int blurRounds = 2)
    {
        var field = new float[Set.Length];
        for (var p = 0; p < Set.Length; p++) field[p] = Set[p] ? 1 : 0;
        var temp = new float[Set.Length];
        for (var r = 0; r < blurRounds; r++)
        {
            for (var j = 0; j < Rows; j++)
                for (var i = 0; i < Cols; i++)
                {
                    var p = j * Cols + i;
                    temp[p] = (field[i > 0 ? p - 1 : p] + field[p] + field[i < Cols - 1 ? p + 1 : p]) / 3;
                }
            for (var j = 0; j < Rows; j++)
                for (var i = 0; i < Cols; i++)
                {
                    var p = j * Cols + i;
                    field[p] = (temp[j > 0 ? p - Cols : p] + temp[p] + temp[j < Rows - 1 ? p + Cols : p]) / 3;
                }
        }

        // Cada cruzamento fica numa aresta da malha: horizontais (2p) e verticais (2p+1).
        var links = new Dictionary<int, (int A, int B)>();
        var positions = new Dictionary<int, Vec2>();
        const float Iso = 0.5f;

        void Link(int a, int b)
        {
            AddLink(a, b);
            AddLink(b, a);
        }
        void AddLink(int from, int to)
        {
            links[from] = links.TryGetValue(from, out var l) ? (l.A, to) : (to, -1);
        }

        int Edge(int i, int j, bool vertical)
        {
            var p = j * Cols + i;
            var id = p * 2 + (vertical ? 1 : 0);
            if (!positions.ContainsKey(id))
            {
                var q = vertical ? p + Cols : p + 1;
                var t = (Iso - field[p]) / (field[q] - field[p]);
                var x = i + (vertical ? 0 : t);
                var y = j + (vertical ? t : 0);
                positions[id] = new Vec2((x + 0.5) / S, (y + 0.5) / S);
            }
            return id;
        }

        for (var j = 0; j < Rows - 1; j++)
        {
            for (var i = 0; i < Cols - 1; i++)
            {
                var p = j * Cols + i;
                var code = (field[p] >= Iso ? 1 : 0) | (field[p + 1] >= Iso ? 2 : 0) |
                           (field[p + Cols + 1] >= Iso ? 4 : 0) | (field[p + Cols] >= Iso ? 8 : 0);
                if (code is 0 or 15) continue;
                int Top() => Edge(i, j, false);
                int Bottom() => Edge(i, j + 1, false);
                int Left() => Edge(i, j, true);
                int Right() => Edge(i + 1, j, true);
                var center = (field[p] + field[p + 1] + field[p + Cols] + field[p + Cols + 1]) / 4 >= Iso;
                switch (code)
                {
                    case 1: case 14: Link(Left(), Top()); break;
                    case 2: case 13: Link(Top(), Right()); break;
                    case 3: case 12: Link(Left(), Right()); break;
                    case 4: case 11: Link(Right(), Bottom()); break;
                    case 6: case 9: Link(Top(), Bottom()); break;
                    case 7: case 8: Link(Left(), Bottom()); break;
                    case 5:
                        if (center) { Link(Top(), Right()); Link(Left(), Bottom()); }
                        else { Link(Left(), Top()); Link(Right(), Bottom()); }
                        break;
                    case 10:
                        if (center) { Link(Left(), Top()); Link(Right(), Bottom()); }
                        else { Link(Top(), Right()); Link(Left(), Bottom()); }
                        break;
                }
            }
        }

        var loops = new List<List<Vec2>>();
        var visited = new HashSet<int>();
        // Ordem fixa (pelas chaves ordenadas): o resultado não depende da ordem do dicionário.
        foreach (var start in links.Keys.Order())
        {
            if (!visited.Add(start)) continue;
            var loop = new List<Vec2> { positions[start] };
            var previous = start;
            var current = links[start].A;
            while (current != start && current >= 0)
            {
                visited.Add(current);
                loop.Add(positions[current]);
                var (a, b) = links[current];
                var next = a == previous ? b : a;
                previous = current;
                current = next;
            }
            if (loop.Count >= 3) loops.Add(loop);
        }
        return loops;
    }
}

/// <summary>Ruído suave e determinístico, em [-1, 1].</summary>
internal sealed class ValueNoise(ulong seed)
{
    private double Lattice(int x, int y)
    {
        var h = seed ^ ((ulong)(uint)x * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)y * 0xC2B2AE3D27D4EB4FUL);
        h = (h ^ (h >> 31)) * 0xBF58476D1CE4E5B9UL;
        h ^= h >> 29;
        return (h >> 11) * (2.0 / (1UL << 53)) - 1;
    }

    public double At(double x, double y)
    {
        int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
        double fx = x - ix, fy = y - iy;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        var top = Lattice(ix, iy) * (1 - fx) + Lattice(ix + 1, iy) * fx;
        var bottom = Lattice(ix, iy + 1) * (1 - fx) + Lattice(ix + 1, iy + 1) * fx;
        return top * (1 - fy) + bottom * fy;
    }
}
