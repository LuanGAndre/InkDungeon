namespace DungeonPainter.Core;

/// <summary>
/// Grade uniforme sobre segmentos, para achar os de perto sem olhar todos: raios, o mais próximo
/// e os que tocam um retângulo. Não muda depois de criada.
/// </summary>
internal sealed class SegmentGrid
{
    private const double Epsilon = 1e-6;
    private const double TieSlack = 0.02;   // distâncias mais parecidas que isto empatam
    private const double Same = 1e-9;       // e mais parecidas que isto são a mesma
    private static readonly int[] None = [];

    private readonly Vec2[] _a;
    private readonly Vec2[] _b;
    private readonly double _size;
    private readonly double _left;
    private readonly double _top;
    private readonly int _columns;
    private readonly int _rows;
    private readonly int[][] _cells;

    public SegmentGrid(Vec2[] a, Vec2[] b, double cellSize = 1)
    {
        _a = a;
        _b = b;
        _size = cellSize;
        if (a.Length == 0)
        {
            _cells = [];
            return;
        }

        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        for (var i = 0; i < a.Length; i++)
        {
            minX = Math.Min(minX, Math.Min(a[i].X, b[i].X));
            minY = Math.Min(minY, Math.Min(a[i].Y, b[i].Y));
            maxX = Math.Max(maxX, Math.Max(a[i].X, b[i].X));
            maxY = Math.Max(maxY, Math.Max(a[i].Y, b[i].Y));
        }
        _left = Math.Floor(minX) - cellSize;
        _top = Math.Floor(minY) - cellSize;
        _columns = (int)Math.Ceiling((maxX - _left) / cellSize) + 2;
        _rows = (int)Math.Ceiling((maxY - _top) / cellSize) + 2;

        var lists = new List<int>?[_columns * _rows];
        for (var i = 0; i < a.Length; i++) Register(lists, i);
        _cells = lists.Select(l => l?.ToArray() ?? None).ToArray();
    }

    /// <summary>Põe o segmento em todas as células por onde ele passa (mesmo só encostando).</summary>
    private void Register(List<int>?[] lists, int i)
    {
        Vec2 a = _a[i], b = _b[i];
        int first = Column(Math.Min(a.X, b.X) - Epsilon), last = Column(Math.Max(a.X, b.X) + Epsilon);
        for (var column = first; column <= last; column++)
        {
            double from = a.Y, to = b.Y;
            if (Math.Abs(b.X - a.X) > 1e-12)
            {
                var left = _left + column * _size - Epsilon;
                var t0 = Math.Clamp((left - a.X) / (b.X - a.X), 0, 1);
                var t1 = Math.Clamp((left + _size + 2 * Epsilon - a.X) / (b.X - a.X), 0, 1);
                from = a.Y + (b.Y - a.Y) * t0;
                to = a.Y + (b.Y - a.Y) * t1;
            }
            int top = Row(Math.Min(from, to) - Epsilon), bottom = Row(Math.Max(from, to) + Epsilon);
            for (var row = top; row <= bottom; row++) (lists[row * _columns + column] ??= []).Add(i);
        }
    }

    private int Column(double x) => Math.Clamp((int)Math.Floor((x - _left) / _size), 0, _columns - 1);
    private int Row(double y) => Math.Clamp((int)Math.Floor((y - _top) / _size), 0, _rows - 1);

    /// <summary>Os segmentos das células que tocam o retângulo, sem repetição e em ordem.</summary>
    public void Query(double left, double top, double right, double bottom, List<int> result)
    {
        result.Clear();
        if (_columns == 0 || right < _left || bottom < _top || left > _left + _columns * _size ||
            top > _top + _rows * _size) return;

        int c0 = Column(left), c1 = Column(right), r0 = Row(top), r1 = Row(bottom);
        for (var row = r0; row <= r1; row++)
            for (var column = c0; column <= c1; column++)
                result.AddRange(_cells[row * _columns + column]);

        if (c0 == c1 && r0 == r1) return; // uma célula já vem em ordem
        result.Sort();
        var kept = 0;
        for (var i = 0; i < result.Count; i++)
            if (kept == 0 || result[i] != result[kept - 1]) result[kept++] = result[i];
        result.RemoveRange(kept, result.Count - kept);
    }

    /// <summary>O primeiro segmento no caminho de um raio.</summary>
    /// <param name="direction">Comprimento 1.</param>
    /// <param name="position">Onde no segmento: 0 no começo, 1 no fim.</param>
    public bool Raycast(
        Vec2 from, Vec2 direction, double max, out int segment, out double distance, out double position)
    {
        segment = -1;
        distance = max;
        position = 0;
        if (_columns == 0) return false;

        double start = 0, end = max;
        if (!Clip(from.X, direction.X, _left, _left + _columns * _size, ref start, ref end) ||
            !Clip(from.Y, direction.Y, _top, _top + _rows * _size, ref start, ref end)) return false;

        var entry = from + direction * start;
        int column = Column(entry.X), row = Row(entry.Y);
        var stepColumn = Math.Sign(direction.X);
        var stepRow = Math.Sign(direction.Y);
        var nextX = stepColumn == 0
            ? double.PositiveInfinity
            : (_left + (column + (stepColumn > 0 ? 1 : 0)) * _size - from.X) / direction.X;
        var nextY = stepRow == 0
            ? double.PositiveInfinity
            : (_top + (row + (stepRow > 0 ? 1 : 0)) * _size - from.Y) / direction.Y;
        var deltaX = stepColumn == 0 ? double.PositiveInfinity : _size / Math.Abs(direction.X);
        var deltaY = stepRow == 0 ? double.PositiveInfinity : _size / Math.Abs(direction.Y);

        while (true)
        {
            foreach (var i in _cells[row * _columns + column])
            {
                Vec2 a = _a[i], b = _b[i];
                double ex = b.X - a.X, ey = b.Y - a.Y;
                var denominator = direction.X * ey - direction.Y * ex;
                if (Math.Abs(denominator) < 1e-12) continue;
                double wx = a.X - from.X, wy = a.Y - from.Y;
                var t = (wx * ey - wy * ex) / denominator;
                if (t < -1e-9 || t > distance) continue;
                var s = (wx * direction.Y - wy * direction.X) / denominator;
                if (s < -1e-7 || s > 1 + 1e-7) continue;
                // Empate (duas paredes na mesma quina): decide a posição delas, nunca o número.
                if (segment >= 0 && t >= distance - Same && !Before(i, segment)) continue;
                segment = i;
                distance = Math.Max(0, t);
                position = Math.Clamp(s, 0, 1);
            }

            var exit = Math.Min(nextX, nextY);
            if (segment >= 0 && distance <= exit + 1e-9) return true;
            if (exit > end) break;
            if (nextX < nextY)
            {
                column += stepColumn;
                nextX += deltaX;
            }
            else
            {
                row += stepRow;
                nextY += deltaY;
            }
            if (column < 0 || row < 0 || column >= _columns || row >= _rows) break;
        }
        return segment >= 0;
    }

    private static bool Clip(double origin, double direction, double low, double high, ref double start, ref double end)
    {
        if (Math.Abs(direction) < 1e-12) return origin >= low && origin <= high;
        double t0 = (low - origin) / direction, t1 = (high - origin) / direction;
        if (t0 > t1) (t0, t1) = (t1, t0);
        start = Math.Max(start, t0);
        end = Math.Min(end, t1);
        return start <= end;
    }

    /// <summary>
    /// O segmento mais perto de <paramref name="p"/>, até <paramref name="max"/>. Em empates, vale o
    /// que tem o pé da perpendicular no meio dele, não numa ponta.
    /// </summary>
    public bool Nearest(Vec2 p, double max, out int segment, out double distance, out double position)
    {
        segment = -1;
        distance = max;
        position = 0;
        if (_columns == 0) return false;

        var centerColumn = (int)Math.Floor((p.X - _left) / _size);
        var centerRow = (int)Math.Floor((p.Y - _top) / _size);
        var lastRing = Math.Max(
            Math.Max(Math.Abs(centerColumn), Math.Abs(_columns - 1 - centerColumn)),
            Math.Max(Math.Abs(centerRow), Math.Abs(_rows - 1 - centerRow)));

        var best = double.PositiveInfinity;
        var candidates = new List<(int Segment, double Distance, double Position)>();
        for (var ring = 0; ring <= lastRing; ring++)
        {
            // Tudo o que está num anel mais longe fica a pelo menos (anel - 1) células.
            if ((ring - 1) * _size > Math.Min(best + TieSlack, max)) break;
            VisitRing(centerColumn, centerRow, ring, cell =>
            {
                foreach (var i in cell)
                {
                    var (point, t) = Geo.ClosestOnSegment(p, _a[i], _b[i]);
                    var d = Vec2.Distance(p, point);
                    if (d > max || d > best + TieSlack) continue;
                    candidates.Add((i, d, t));
                    best = Math.Min(best, d);
                }
            });
        }
        if (candidates.Count == 0) return false;

        var chosenInterior = false;
        foreach (var (i, d, t) in candidates)
        {
            if (d > best + TieSlack) continue;
            var interior = t is > 0.02 and < 0.98;
            var better = segment < 0 || (interior && !chosenInterior) ||
                         (interior == chosenInterior &&
                          (d < distance - Same || (d <= distance + Same && Before(i, segment))));
            if (!better) continue;
            segment = i;
            distance = d;
            position = t;
            chosenInterior = interior;
        }
        return true;
    }

    /// <summary>
    /// A ordem entre dois segmentos empatados, só pela posição das pontas: os números mudam com a ordem
    /// dos contornos, que um desenho do outro lado do mapa pode trocar.
    /// </summary>
    private bool Before(int i, int j)
    {
        var order = Contours.Compare(_a[i], _a[j]);
        if (order == 0) order = Contours.Compare(_b[i], _b[j]);
        return order < 0;
    }

    private void VisitRing(int centerColumn, int centerRow, int ring, Action<int[]> visit)
    {
        int left = centerColumn - ring, right = centerColumn + ring, top = centerRow - ring, bottom = centerRow + ring;
        for (var column = Math.Max(0, left); column <= Math.Min(_columns - 1, right); column++)
        {
            if (top >= 0 && top < _rows) visit(_cells[top * _columns + column]);
            if (ring > 0 && bottom >= 0 && bottom < _rows) visit(_cells[bottom * _columns + column]);
        }
        for (var row = Math.Max(0, top + 1); row <= Math.Min(_rows - 1, bottom - 1); row++)
        {
            if (left >= 0 && left < _columns) visit(_cells[row * _columns + left]);
            if (ring > 0 && right >= 0 && right < _columns) visit(_cells[row * _columns + right]);
        }
    }
}

/// <summary>
/// "Está dentro?" rápido (regra par-ímpar) para muitos pontos: as arestas ficam separadas em
/// faixas horizontais. Num mapa grande é centenas de vezes mais rápido que o SKPath.Contains.
/// </summary>
internal sealed class RegionIndex
{
    private const double RowHeight = 0.5;

    private readonly record struct Edge(double Ax, double Ay, double Bx, double By, double MaxX, int Loop);

    private readonly Edge[][] _rows;
    private readonly double _top;

    public RegionIndex(IEnumerable<IReadOnlyList<Vec2>> loops)
    {
        var edges = new List<Edge>();
        var number = 0;
        foreach (var loop in loops)
        {
            for (var i = 0; i < loop.Count; i++)
            {
                Vec2 a = loop[i], b = loop[(i + 1) % loop.Count];
                if (a.Y != b.Y)
                    edges.Add(new Edge(a.X, a.Y, b.X, b.Y, Math.Max(a.X, b.X), number)); // deitadas nunca contam
            }
            number++;
        }
        if (edges.Count == 0)
        {
            _rows = [];
            return;
        }

        _top = edges.Min(e => Math.Min(e.Ay, e.By));
        var bottom = edges.Max(e => Math.Max(e.Ay, e.By));
        var count = (int)((bottom - _top) / RowHeight) + 1;
        var lists = new List<Edge>[count];
        for (var i = 0; i < count; i++) lists[i] = [];
        foreach (var edge in edges)
        {
            var first = Math.Clamp((int)((Math.Min(edge.Ay, edge.By) - _top) / RowHeight), 0, count - 1);
            var last = Math.Clamp((int)((Math.Max(edge.Ay, edge.By) - _top) / RowHeight), 0, count - 1);
            for (var row = first; row <= last; row++) lists[row].Add(edge);
        }
        // Em ordem decrescente de MaxX, a busca para cedo.
        _rows = lists.Select(l => l.OrderByDescending(e => e.MaxX).ToArray()).ToArray();
    }

    public bool Contains(double x, double y)
    {
        if (_rows.Length == 0 || y < _top) return false;
        var row = (int)((y - _top) / RowHeight);
        if (row >= _rows.Length) return false;

        var inside = false;
        foreach (var e in _rows[row])
        {
            if (e.MaxX <= x) break;
            if ((e.Ay > y) != (e.By > y) && x < e.Ax + (y - e.Ay) * (e.Bx - e.Ax) / (e.By - e.Ay)) inside = !inside;
        }
        return inside;
    }

    public bool Contains(Vec2 p) => Contains(p.X, p.Y);

    /// <summary>Quantos contornos, fora o <paramref name="except"/>, envolvem o ponto.</summary>
    /// <param name="inside">Rascunho reaproveitado entre as chamadas; volta vazio.</param>
    public int CountContaining(Vec2 p, int except, HashSet<int> inside)
    {
        if (_rows.Length == 0 || p.Y < _top) return 0;
        var row = (int)((p.Y - _top) / RowHeight);
        if (row >= _rows.Length) return 0;

        inside.Clear();
        foreach (var e in _rows[row])
        {
            if (e.MaxX <= p.X) break;
            if (e.Loop != except && (e.Ay > p.Y) != (e.By > p.Y) &&
                p.X < e.Ax + (p.Y - e.Ay) * (e.Bx - e.Ax) / (e.By - e.Ay) && !inside.Add(e.Loop))
                inside.Remove(e.Loop); // o segundo cruzamento sai do contorno
        }
        var count = inside.Count;
        inside.Clear();
        return count;
    }
}
