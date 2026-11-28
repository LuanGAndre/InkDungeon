using System.Runtime.CompilerServices;

namespace DungeonPainter.Core;

/// <summary>O que o campo precisa saber para montar uma área.</summary>
internal sealed record AreaSpec
{
    /// <summary>O miolo: a união destas formas (com os pés até as paredes), antes de ondular.</summary>
    public required IReadOnlyList<AreaPrimitive> Body { get; init; }

    /// <summary>Formas de outras áreas que não se misturam com esta: cada uma fica com o seu lado.</summary>
    public IReadOnlyList<AreaPrimitive> Rivals { get; init; } = [];

    /// <summary>Onde a área não vai: atrás de portas e cercas, em cima de escadas e alçapões...</summary>
    public IReadOnlyList<AreaPrimitive> Forbidden { get; init; } = [];

    /// <summary>Quanto a área fica para dentro da linha das paredes.</summary>
    public double Shrink { get; init; }

    /// <summary>Quanto a borda ondula, no máximo.</summary>
    public double Wobble { get; init; }

    /// <summary>A semente da ondulação.</summary>
    public ulong Salt { get; init; }

    /// <summary>Pedaços que não chegam a um destes pontos somem (do outro lado da rocha, por exemplo).</summary>
    public IReadOnlyList<Vec2> Seeds { get; init; } = [];

    /// <summary>Buracos secos até este tamanho, em quadrados, são preenchidos.</summary>
    public double FillHoles { get; init; }

    /// <summary>Quantas vezes o contorno é arredondado (Chaikin).</summary>
    public int Smoothing { get; init; }

    /// <summary>Um segundo contorno, maior, para o brilho e o que passa um pouco da borda.</summary>
    public double Halo { get; init; }

    /// <summary>Um terceiro contorno, para dentro, a esta distância da borda.</summary>
    public double Inset { get; init; }
}

/// <summary>A área, o contorno maior (<see cref="AreaSpec.Halo"/>) e o de dentro (<see cref="AreaSpec.Inset"/>).</summary>
/// <param name="Halo">Só a pintura com a arte usa: por isso só é feito quando alguém pede.</param>
internal sealed record AreaShapeSet(AreaOutline Shape, Lazy<AreaOutline> Halo, AreaOutline Inset)
{
    public AreaShapeSet(AreaOutline shape) : this(shape, new Lazy<AreaOutline>(shape), AreaOutline.Empty)
    {
    }
}

/// <summary>
/// Monta o contorno de uma área numa grade fina presa ao mapa (nós em múltiplos do passo), então o
/// mesmo grupo dá sempre o mesmo contorno, não importa o que há longe dele. Cada nó guarda uma
/// distância com sinal (positiva dentro): o miolo ondulado e os limites do chão, das portas e das
/// outras áreas. O contorno sai por "marching squares"; pedaços que vazaram para o outro lado da rocha
/// somem, e uma área com buraco é cortada em pedaços sem buraco para as cores chapadas.
/// </summary>
internal static class AreaField
{
    private const float Far = 1e6f;
    private const double RivalGap = 0.09;   // a faixa seca entre duas áreas que não se misturam
    private const double SeedReach = 0.4;
    private const double MinLoopArea = 0.012;
    private const double SimplifyTolerance = 0.014;

    private static readonly AreaShapeSet Nothing = new(AreaOutline.Empty);

    private readonly record struct Grid(double Step, int Left, int Top, int Columns, int Rows)
    {
        public int Count => Columns * Rows;
        public double X(int i) => (Left + i) * Step;
        public double Y(int j) => (Top + j) * Step;
        public int Column(double x) => (int)Math.Floor(x / Step) - Left;
        public int Row(double y) => (int)Math.Floor(y / Step) - Top;

        /// <summary>Os nós do retângulo (com folga), dentro da grade.</summary>
        public (int I0, int I1, int J0, int J1) Window(double left, double top, double right, double bottom) => (
            Math.Max(0, Column(left)), Math.Min(Columns - 1, Column(right) + 1),
            Math.Max(0, Row(top)), Math.Min(Rows - 1, Row(bottom) + 1));
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static AreaShapeSet Build(FloorMap map, AreaSpec spec)
    {
        if (spec.Body.Count == 0) return Nothing;
        var pad = spec.Wobble + spec.Halo + 0.15;
        var grid = Around(spec.Body, pad);
        var n = grid.Count;

        var body = new float[n];
        Array.Fill(body, Far);
        Rasterize(grid, body, spec.Body, pad);

        var active = new bool[n];
        var any = false;
        for (var k = 0; k < n; k++)
        {
            active[k] = body[k] <= pad;
            any |= active[k];
        }
        if (!any) return Nothing;

        var limit = FloorLimit(grid, map, active, spec.Shrink, spec.Shrink + spec.Halo + 0.2);
        Forbid(grid, limit, active, spec.Forbidden);
        if (spec.Rivals.Count > 0)
        {
            var rivals = new float[n];
            Array.Fill(rivals, Far);
            Rasterize(grid, rivals, spec.Rivals, pad);
            for (var k = 0; k < n; k++)
                if (active[k] && rivals[k] < Far)
                    limit[k] = Math.Min(limit[k], (float)(rivals[k] - body[k] - RivalGap));
        }

        var value = new float[n];
        var halo = spec.Halo > 0 ? new float[n] : null;
        for (var j = 0; j < grid.Rows; j++)
        {
            var y = grid.Y(j);
            for (var i = 0; i < grid.Columns; i++)
            {
                var k = j * grid.Columns + i;
                value[k] = -1;
                if (halo is not null) halo[k] = -1;
                if (!active[k]) continue;
                double d = body[k];
                var solid = d;
                if (spec.Wobble > 0 && Math.Abs(d) < spec.Wobble + 2 * grid.Step)
                    solid += spec.Wobble * AreaNoise.At(new Vec2(grid.X(i), y), spec.Salt);
                value[k] = (float)Math.Min(-solid, limit[k]);
                if (halo is not null)
                    halo[k] = (float)Math.Min(spec.Halo - solid, limit[k]);
            }
        }

        // Daqui para a frente, só a parte da grade que tem alguma coisa molhada.
        if (WetBox(grid, halo ?? value, value) is not { } box) return Nothing;
        var small = new Grid(grid.Step, grid.Left + box.I0, grid.Top + box.J0, box.I1 - box.I0 + 1, box.J1 - box.J0 + 1);
        value = Crop(grid, value, small, box.I0, box.J0);
        limit = Crop(grid, limit, small, box.I0, box.J0);

        KeepSeeded(small, value, spec.Seeds);
        FillSmallHoles(small, value, limit, spec.FillHoles);
        var shape = Contour(small, value, 0, spec.Smoothing);

        var outer = new Lazy<AreaOutline>(shape);
        if (halo is not null)
        {
            var wide = Crop(grid, halo, small, box.I0, box.J0);
            outer = new Lazy<AreaOutline>(() =>
            {
                KeepSeeded(small, wide, spec.Seeds);
                FillSmallHoles(small, wide, limit, spec.FillHoles);
                return Contour(small, wide, 0, spec.Smoothing);
            });
        }
        var inner = spec.Inset > 0
            ? Contour(small, InsideDistance(small, value), (float)spec.Inset, spec.Smoothing)
            : AreaOutline.Empty;
        return new AreaShapeSet(shape, outer, inner);
    }

    /// <summary>O retângulo de nós molhados (em qualquer das duas grades), com dois nós de folga.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static (int I0, int I1, int J0, int J1)? WetBox(Grid grid, float[] first, float[] second)
    {
        int i0 = int.MaxValue, i1 = -1, j0 = int.MaxValue, j1 = -1;
        for (var j = 0; j < grid.Rows; j++)
        {
            var row = j * grid.Columns;
            for (var i = 0; i < grid.Columns; i++)
            {
                if (first[row + i] <= 0 && second[row + i] <= 0) continue;
                i0 = Math.Min(i0, i);
                i1 = Math.Max(i1, i);
                j0 = Math.Min(j0, j);
                j1 = j;
            }
        }
        return i1 < 0
            ? null
            : (Math.Max(0, i0 - 2), Math.Min(grid.Columns - 1, i1 + 2),
                Math.Max(0, j0 - 2), Math.Min(grid.Rows - 1, j1 + 2));
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static float[] Crop(Grid from, float[] field, Grid to, int i0, int j0)
    {
        var result = new float[to.Count];
        for (var j = 0; j < to.Rows; j++)
            Array.Copy(field, (j + j0) * from.Columns + i0, result, j * to.Columns, to.Columns);
        return result;
    }

    /// <summary>
    /// Em cada nó molhado, a distância de verdade até a borda (duas passadas pela grade). A distância da
    /// união de formas fica curta nas emendas entre elas, e um contorno para dentro sairia furado.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static float[] InsideDistance(Grid grid, float[] value)
    {
        var columns = grid.Columns;
        var step = (float)grid.Step;
        var diagonal = step * MathF.Sqrt(2);
        var distance = new float[grid.Count];
        for (var k = 0; k < grid.Count; k++)
        {
            if (value[k] <= 0) continue;
            var best = Far;
            int i = k % columns, j = k / columns;
            if (i > 0) Edge(k - 1);
            if (i < columns - 1) Edge(k + 1);
            if (j > 0) Edge(k - columns);
            if (j < grid.Rows - 1) Edge(k + columns);
            distance[k] = best;

            // Ao lado de um nó seco, a borda fica onde o valor passa por zero.
            void Edge(int m)
            {
                if (value[m] <= 0) best = Math.Min(best, step * value[k] / (value[k] - value[m]));
            }
        }

        for (var j = 1; j < grid.Rows - 1; j++)
            for (var i = 1; i < columns - 1; i++)
                Relax(j * columns + i, -1, -columns, -columns - 1, -columns + 1);
        for (var j = grid.Rows - 2; j >= 1; j--)
            for (var i = columns - 2; i >= 1; i--)
                Relax(j * columns + i, 1, columns, columns + 1, columns - 1);
        return distance;

        void Relax(int k, int side, int line, int corner, int other)
        {
            if (value[k] <= 0) return;
            var d = distance[k];
            d = Math.Min(d, distance[k + side] + step);
            d = Math.Min(d, distance[k + line] + step);
            d = Math.Min(d, distance[k + corner] + diagonal);
            d = Math.Min(d, distance[k + other] + diagonal);
            distance[k] = d;
        }
    }

    private static Grid Around(IReadOnlyList<AreaPrimitive> body, double pad)
    {
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        foreach (var shape in body)
        {
            var b = shape.Bounds;
            left = Math.Min(left, b.Left);
            top = Math.Min(top, b.Top);
            right = Math.Max(right, b.Right);
            bottom = Math.Max(bottom, b.Bottom);
        }
        // Grupos enormes (um lago de centenas de quadrados) usam um passo maior.
        var size = (right - left + 2 * pad) * (bottom - top + 2 * pad);
        var step = size <= 900 ? 0.1 : size <= 4000 ? 0.14 : 0.2;
        var i0 = (int)Math.Floor((left - pad) / step) - 2;
        var j0 = (int)Math.Floor((top - pad) / step) - 2;
        var columns = (int)Math.Ceiling((right + pad) / step) + 3 - i0;
        var rows = (int)Math.Ceiling((bottom + pad) / step) + 3 - j0;
        return new Grid(step, i0, j0, columns, rows);
    }

    /// <summary>Cada nó fica com a menor distância até as formas, nos nós perto delas.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Rasterize(Grid grid, float[] field, IReadOnlyList<AreaPrimitive> shapes, double pad)
    {
        foreach (var shape in shapes)
        {
            var b = shape.Bounds;
            var (i0, i1, j0, j1) = grid.Window(b.Left - pad, b.Top - pad, b.Right + pad, b.Bottom + pad);
            for (var j = j0; j <= j1; j++)
            {
                var y = grid.Y(j);
                for (var i = i0; i <= i1; i++)
                {
                    var k = j * grid.Columns + i;
                    var d = (float)shape.Distance(grid.X(i), y);
                    if (d < field[k]) field[k] = d;
                }
            }
        }
    }

    /// <summary>
    /// Em cada nó ativo, a distância até a linha onde a área para: a das paredes recuada de
    /// <paramref name="shrink"/>, positiva no chão. Só olha as paredes da região: calcula a distância
    /// perto delas e conta os cruzamentos linha a linha para saber o que é chão.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static float[] FloorLimit(Grid grid, FloorMap map, bool[] active, double shrink, double reach)
    {
        var walls = new List<int>();
        map.QueryWalls(
            grid.X(0) - reach, grid.Y(0) - reach, grid.X(grid.Columns - 1) + reach, grid.Y(grid.Rows - 1) + reach,
            walls);

        var distance = new float[grid.Count];
        Array.Fill(distance, (float)reach);
        foreach (var index in walls)
        {
            var wall = map.Walls[index];
            Vec2 a = wall.A, b = wall.B;
            var (_, _, j0, j1) = grid.Window(0, Math.Min(a.Y, b.Y) - reach, 0, Math.Max(a.Y, b.Y) + reach);
            for (var j = j0; j <= j1; j++)
            {
                // O pedaço da parede a menos de "reach" desta linha dá o intervalo de colunas.
                var y = grid.Y(j);
                double t0 = 0, t1 = 1;
                var rise = b.Y - a.Y;
                if (Math.Abs(rise) < 1e-9)
                {
                    if (Math.Abs(a.Y - y) > reach) continue;
                }
                else
                {
                    double u = (y - reach - a.Y) / rise, v = (y + reach - a.Y) / rise;
                    t0 = Math.Max(0, Math.Min(u, v));
                    t1 = Math.Min(1, Math.Max(u, v));
                    if (t0 > t1) continue;
                }
                double x0 = a.X + (b.X - a.X) * t0, x1 = a.X + (b.X - a.X) * t1;
                var (i0, i1, _, _) = grid.Window(Math.Min(x0, x1) - reach, 0, Math.Max(x0, x1) + reach, 0);
                for (var i = i0; i <= i1; i++)
                {
                    var k = j * grid.Columns + i;
                    if (!active[k]) continue;
                    var d = (float)Geo.DistanceToSegment(new Vec2(grid.X(i), y), a, b);
                    if (d < distance[k]) distance[k] = d;
                }
            }
        }

        var limit = new float[grid.Count];
        var crossings = new List<double>();
        for (var j = 0; j < grid.Rows; j++)
        {
            var row = j * grid.Columns;
            var used = false;
            for (var i = 0; i < grid.Columns && !used; i++) used = active[row + i];
            if (!used)
            {
                Array.Fill(limit, -1f, row, grid.Columns);
                continue;
            }

            // Um tiquinho fora das linhas e colunas exatas, onde costumam ficar as paredes.
            var y = grid.Y(j) + 1.7e-5;
            var start = grid.X(0) - 0.0031;
            var inside = map.IsFloor(new Vec2(start, y));
            crossings.Clear();
            foreach (var index in walls)
            {
                var wall = map.Walls[index];
                if ((wall.A.Y > y) == (wall.B.Y > y)) continue;
                var x = wall.A.X + (y - wall.A.Y) * (wall.B.X - wall.A.X) / (wall.B.Y - wall.A.Y);
                if (x > start) crossings.Add(x);
            }
            crossings.Sort();
            var next = 0;
            for (var i = 0; i < grid.Columns; i++)
            {
                var x = grid.X(i);
                while (next < crossings.Count && crossings[next] <= x)
                {
                    inside = !inside;
                    next++;
                }
                var k = row + i;
                limit[k] = active[k] ? (float)((inside ? distance[k] : -distance[k]) - shrink) : -1f;
            }
        }
        return limit;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Forbid(Grid grid, float[] limit, bool[] active, IReadOnlyList<AreaPrimitive> forbidden)
    {
        const double Margin = 0.35; // longe disso, a forma não mexe no contorno
        foreach (var shape in forbidden)
        {
            var b = shape.Bounds;
            var (i0, i1, j0, j1) = grid.Window(b.Left - Margin, b.Top - Margin, b.Right + Margin, b.Bottom + Margin);
            for (var j = j0; j <= j1; j++)
                for (var i = i0; i <= i1; i++)
                {
                    var k = j * grid.Columns + i;
                    if (!active[k]) continue;
                    var d = (float)shape.Distance(grid.X(i), grid.Y(j));
                    if (d < limit[k]) limit[k] = d;
                }
        }
    }

    /// <summary>Apaga os pedaços que não chegam a nenhuma semente (vizinhos pelos lados, sem diagonal).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void KeepSeeded(Grid grid, float[] value, IReadOnlyList<Vec2> seeds)
    {
        if (seeds.Count == 0) return;
        var kept = new bool[grid.Count];
        var stack = new int[grid.Count];
        var reach = (int)Math.Ceiling(SeedReach / grid.Step);
        int columns = grid.Columns, rows = grid.Rows;
        foreach (var seed in seeds)
        {
            int ci = (int)Math.Round(seed.X / grid.Step) - grid.Left, cj = (int)Math.Round(seed.Y / grid.Step) - grid.Top;
            var best = -1;
            var bestDistance = double.MaxValue;
            for (var j = Math.Max(0, cj - reach); j <= Math.Min(rows - 1, cj + reach); j++)
                for (var i = Math.Max(0, ci - reach); i <= Math.Min(columns - 1, ci + reach); i++)
                {
                    var k = j * columns + i;
                    if (value[k] <= 0) continue;
                    var d = (grid.X(i) - seed.X) * (grid.X(i) - seed.X) + (grid.Y(j) - seed.Y) * (grid.Y(j) - seed.Y);
                    if (d >= bestDistance) continue;
                    best = k;
                    bestDistance = d;
                }
            if (best < 0 || kept[best] || bestDistance > SeedReach * SeedReach) continue;
            kept[best] = true;
            stack[0] = best;
            var top = 1;
            while (top > 0)
            {
                var k = stack[--top];
                var i = k % columns;
                if (i > 0 && !kept[k - 1] && value[k - 1] > 0) Push(k - 1);
                if (i < columns - 1 && !kept[k + 1] && value[k + 1] > 0) Push(k + 1);
                if (k >= columns && !kept[k - columns] && value[k - columns] > 0) Push(k - columns);
                if (k < grid.Count - columns && !kept[k + columns] && value[k + columns] > 0) Push(k + columns);

                void Push(int m)
                {
                    kept[m] = true;
                    stack[top++] = m;
                }
            }
        }

        for (var k = 0; k < grid.Count; k++)
            if (value[k] > 0 && !kept[k]) value[k] = -0.001f;
    }

    /// <summary>Um buraquinho cercado, em chão onde a área podia estar, é preenchido.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void FillSmallHoles(Grid grid, float[] value, float[] limit, double maxArea)
    {
        if (maxArea <= 0) return;
        var seen = new bool[grid.Count];
        var stack = new int[grid.Count];
        var members = new List<int>();
        int columns = grid.Columns, rows = grid.Rows;
        var most = (int)(maxArea / (grid.Step * grid.Step));
        for (var start = 0; start < grid.Count; start++)
        {
            if (seen[start] || value[start] > 0) continue;
            seen[start] = true;
            stack[0] = start;
            var top = 1;
            var count = 0;
            members.Clear();
            var open = false;
            while (top > 0)
            {
                var k = stack[--top];
                if (++count <= most) members.Add(k);
                int i = k % columns, j = k / columns;
                // Na borda da grade, ou com rocha, porta ou outra área no meio, o buraco fica.
                if (i == 0 || j == 0 || i == columns - 1 || j == rows - 1 || limit[k] <= 0.01f) open = true;
                if (i > 0) Push(k - 1);
                if (i < columns - 1) Push(k + 1);
                if (j > 0) Push(k - columns);
                if (j < rows - 1) Push(k + columns);

                void Push(int m)
                {
                    if (seen[m] || value[m] > 0) return;
                    seen[m] = true;
                    stack[top++] = m;
                }
            }
            if (open || count > most) continue;
            foreach (var k in members) value[k] = 0.05f;
        }
    }

    // ---------- Contorno ----------

    private static AreaOutline Contour(Grid grid, float[] value, float level, int smoothing)
    {
        var raw = March(grid, value, level);
        var loops = new List<IReadOnlyList<Vec2>>(raw.Count);
        var holes = new List<List<Vec2>>();
        foreach (var loop in raw)
        {
            if (Geo.SignedArea(loop) < -MinLoopArea) holes.Add(loop);
            var finished = Finish(loop, smoothing);
            if (Big(finished)) loops.Add(finished);
        }
        if (loops.Count == 0) return AreaOutline.Empty;
        if (holes.Count == 0) return new AreaOutline(loops, loops);

        // Cada buraco é atravessado por um corte numa coluna que passa por dentro dele; as tiras,
        // que se sobrepõem na coluna do corte, não têm buraco nenhum.
        var cuts = new SortedSet<int>();
        foreach (var hole in holes) cuts.Add(ColumnInside(grid, value, level, hole));
        var solid = new List<IReadOnlyList<Vec2>>();
        var from = 0;
        foreach (var cut in cuts.Append(grid.Columns - 1))
        {
            var (strip, values) = Strip(grid, value, level, from, cut);
            solid.AddRange(March(strip, values, level)
                .Select(l => Finish(l, smoothing))
                .Where(l => Big(l) && Geo.SignedArea(l) > 0));
            from = cut;
        }
        return new AreaOutline(loops, solid);

        static bool Big(List<Vec2> loop) => loop.Count >= 3 && Math.Abs(Geo.SignedArea(loop)) > MinLoopArea;
    }

    /// <summary>As colunas de uma tira, com uma coluna seca de cada lado.</summary>
    private static (Grid, float[]) Strip(Grid grid, float[] value, float level, int from, int to)
    {
        var left = Math.Max(0, from - 1);
        var right = Math.Min(grid.Columns - 1, to + 1);
        var strip = grid with { Left = grid.Left + left, Columns = right - left + 1 };
        var values = new float[strip.Count];
        for (var j = 0; j < strip.Rows; j++)
            for (var i = 0; i < strip.Columns; i++)
                values[j * strip.Columns + i] = i + left < from || i + left > to
                    ? level - 1e-4f
                    : value[j * grid.Columns + i + left];
        return (strip, values);
    }

    private static int ColumnInside(Grid grid, float[] value, float level, List<Vec2> hole)
    {
        double left = hole.Min(p => p.X), right = hole.Max(p => p.X);
        double top = hole.Min(p => p.Y), bottom = hole.Max(p => p.Y);
        var (i0, i1, j0, j1) = grid.Window(left, top, right, bottom);
        var middle = Math.Clamp((int)Math.Round((left + right) / 2 / grid.Step) - grid.Left, i0, i1);
        for (var offset = 0; offset <= i1 - i0; offset++)
            foreach (var i in (ReadOnlySpan<int>)[middle - offset, middle + offset])
            {
                if (i < i0 || i > i1) continue;
                for (var j = j0; j <= j1; j++)
                    if (value[j * grid.Columns + i] <= level &&
                        Geo.PointInPolygon(hole, new Vec2(grid.X(i), grid.Y(j))))
                        return i;
            }
        return middle;
    }

    /// <summary>
    /// "Marching squares": anda com o lado de dentro à direita na tela, então as bordas de fora saem no
    /// sentido horário e os buracos no anti-horário.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static List<List<Vec2>> March(Grid grid, float[] value, float level)
    {
        // Cada aresta tem um número: 2k é a deitada que sai do nó k e 2k + 1 a em pé.
        var next = new Dictionary<int, int>();
        var starts = new List<int>();
        var columns = grid.Columns;

        void Segment(int start, int end)
        {
            next[start] = end;
            starts.Add(start);
        }

        for (var j = 0; j < grid.Rows - 1; j++)
        {
            var row = j * columns;
            for (var i = 0; i < columns - 1; i++)
            {
                var k = row + i;
                float a = value[k], b = value[k + 1], c = value[k + columns + 1], d = value[k + columns];
                var mask = (a > level ? 8 : 0) | (b > level ? 4 : 0) | (c > level ? 2 : 0) | (d > level ? 1 : 0);
                if (mask is 0 or 15) continue;
                int top = 2 * k, bottom = 2 * (k + columns), left = 2 * k + 1, right = 2 * (k + 1) + 1;
                switch (mask)
                {
                    case 1: Segment(left, bottom); break;
                    case 2: Segment(bottom, right); break;
                    case 3: Segment(left, right); break;
                    case 4: Segment(right, top); break;
                    case 6: Segment(bottom, top); break;
                    case 7: Segment(left, top); break;
                    case 8: Segment(top, left); break;
                    case 9: Segment(top, bottom); break;
                    case 11: Segment(top, right); break;
                    case 12: Segment(right, left); break;
                    case 13: Segment(right, bottom); break;
                    case 14: Segment(bottom, left); break;
                    case 5: // cantos de cima à direita e de baixo à esquerda
                        if (a + b + c + d > 4 * level)
                        {
                            Segment(left, top);
                            Segment(right, bottom);
                        }
                        else
                        {
                            Segment(right, top);
                            Segment(left, bottom);
                        }
                        break;
                    case 10: // cantos de cima à esquerda e de baixo à direita
                        if (a + b + c + d > 4 * level)
                        {
                            Segment(top, right);
                            Segment(bottom, left);
                        }
                        else
                        {
                            Segment(top, left);
                            Segment(bottom, right);
                        }
                        break;
                }
            }
        }

        // Onde a borda corta a aresta, entre os dois nós.
        Vec2 PointOn(int edge)
        {
            var k = edge >> 1;
            int i = k % columns, j = k / columns;
            var upright = (edge & 1) == 1;
            float a = value[k], b = upright ? value[k + columns] : value[k + 1];
            var t = Math.Abs(a - b) < 1e-9f ? 0.5 : Math.Clamp((a - level) / (a - b), 0, 1);
            return upright
                ? new Vec2(grid.X(i), grid.Y(j) + t * grid.Step)
                : new Vec2(grid.X(i) + t * grid.Step, grid.Y(j));
        }

        var loops = new List<List<Vec2>>();
        foreach (var start in starts)
        {
            if (!next.ContainsKey(start)) continue;
            var loop = new List<Vec2>();
            var edge = start;
            while (next.Remove(edge, out var following))
            {
                loop.Add(PointOn(edge));
                edge = following;
            }
            if (loop.Count >= 3) loops.Add(loop);
        }
        return loops;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static List<Vec2> Finish(List<Vec2> loop, int smoothing)
    {
        var points = new List<Vec2>(loop.Count);
        foreach (var p in loop)
            if (points.Count == 0 || Vec2.DistanceSquared(points[^1], p) > 1.6e-5) points.Add(p);
        if (points.Count > 1 && Vec2.DistanceSquared(points[0], points[^1]) <= 1.6e-5) points.RemoveAt(points.Count - 1);

        for (var pass = 0; pass < smoothing && points.Count >= 3; pass++)
        {
            var round = new List<Vec2>(points.Count * 2);
            for (var i = 0; i < points.Count; i++)
            {
                Vec2 a = points[i], b = points[(i + 1) % points.Count];
                round.Add(Vec2.Lerp(a, b, 0.25));
                round.Add(Vec2.Lerp(a, b, 0.75));
            }
            points = round;
        }
        return Simplify(points, SimplifyTolerance);
    }

    /// <summary>Ramer-Douglas-Peucker num contorno fechado: partido no ponto mais longe do primeiro.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static List<Vec2> Simplify(List<Vec2> loop, double tolerance)
    {
        var count = loop.Count;
        if (count < 6) return loop;
        var far = 0;
        for (var i = 1; i < count; i++)
            if (Vec2.DistanceSquared(loop[0], loop[i]) > Vec2.DistanceSquared(loop[0], loop[far])) far = i;
        var keep = new bool[count];
        keep[0] = keep[far] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, far));
        stack.Push((far, count));
        while (stack.Count > 0)
        {
            var (a, b) = stack.Pop();
            var worst = tolerance;
            var index = -1;
            for (var i = a + 1; i < b; i++)
            {
                var d = Geo.DistanceToSegment(loop[i], loop[a], loop[b % count]);
                if (d <= worst) continue;
                worst = d;
                index = i;
            }
            if (index < 0) continue;
            keep[index] = true;
            stack.Push((a, index));
            stack.Push((index, b));
        }
        var result = new List<Vec2>();
        for (var i = 0; i < count; i++)
            if (keep[i]) result.Add(loop[i]);
        return result;
    }
}

/// <summary>Ruído e sorteios fixos para um lugar: nada depende da ordem nem do resto do mapa.</summary>
internal static class AreaNoise
{
    /// <summary>Ruído suave entre -1 e 1.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static double At(Vec2 p, ulong salt) =>
        0.72 * Smooth(p.X / 0.47, p.Y / 0.47, salt) + 0.28 * Smooth(p.X / 0.21, p.Y / 0.21, salt ^ 0x5851F42D4C957F2DUL);

    /// <summary>Um número em [0, 1) para um ponto de uma grade e um motivo.</summary>
    public static double Unit(long x, long y, ulong salt) => (Hash(x, y, salt) >> 11) * (1.0 / (1UL << 53));

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static double Smooth(double x, double y, ulong salt)
    {
        double fx = Math.Floor(x), fy = Math.Floor(y);
        long ix = (long)fx, iy = (long)fy;
        double tx = x - fx, ty = y - fy;
        tx = tx * tx * (3 - 2 * tx);
        ty = ty * ty * (3 - 2 * ty);
        double a = Unit(ix, iy, salt), b = Unit(ix + 1, iy, salt);
        double c = Unit(ix, iy + 1, salt), d = Unit(ix + 1, iy + 1, salt);
        var top = a + (b - a) * tx;
        var bottom = c + (d - c) * tx;
        return 2 * (top + (bottom - top) * ty) - 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static ulong Hash(long x, long y, ulong salt)
    {
        var h = salt ^ unchecked((ulong)x * 0x9E3779B97F4A7C15UL) ^ unchecked((ulong)y * 0xC2B2AE3D27D4EB4FUL);
        // Mistura final do SplitMix64.
        h += 0x9E3779B97F4A7C15UL;
        h = (h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL;
        h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL;
        return h ^ (h >> 31);
    }
}
