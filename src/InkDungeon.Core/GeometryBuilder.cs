using SkiaSharp;

namespace InkDungeon.Core;

/// <summary>
/// Transforma as formas de um desenho no chão final: junta tudo, limpa o contorno, devolve à sala os
/// bolsões de corredor que sobraram dentro dela, acha os vãos e faz o piso mudar embaixo deles. É uma
/// função só das formas: os objetos nunca mudam o chão. Se qualquer passo da limpeza falhar ou der um
/// resultado absurdo, vale o chão bruto (a união das formas).
/// </summary>
internal static class GeometryBuilder
{
    private const double EraserTolerance = 0.05; // quanto o contorno da borracha pode sair do traço cru
    private const double TinyLoop = 0.15;       // contornos menores que isto são sobras de contas
    private const double PocketShare = 0.4;     // quanto da borda de um bolsão precisa encostar em sala
    private const double LargePocket = 6;       // bolsões maiores que isto...
    private const double LargePocketShare = 0.65; // ...precisam estar quase cercados
    private const float SliverRadius = 0.4f;    // lascas de corredor mais finas que o dobro disto
    private const float SliverReach = 1.5f;     // lascas só aparecem até aqui do que foi riscado ou apagado
    private const float GainSliver = 0.05f;     // do chão novo junto de uma sala, saem os fiapos mais finos
    private const double SlitWidth = 0.05;      // frestas de rocha mais finas que isto fecham
    private const double RoomTidy = 0.004;      // quanto um vértice de sala pode sair ao ser retirado
    private const float BandSeal = 0.01f;       // a faixa de um vão cresce isto para fechar fiapos
    private const double PinHole = 0.05;        // furos de corredor menores que isto no meio de uma sala somem

    private sealed class CleanupFailedException(string message) : Exception(message);

    // As contas que o Skia não conseguiu fazer nem repetindo, nesta montagem do chão.
    [ThreadStatic] private static List<string>? _skipped;

    private static void Skipped(string step) => _skipped?.Add(step);

    public static SketchGeometry Build(
        IReadOnlyList<SketchShape> shapes, int width, int height, int border,
        OutlineStyle outline = OutlineStyle.AsDrawn)
    {
        var outer = _skipped;
        var skipped = _skipped = [];
        try
        {
            return Assemble(shapes, width, height, border, outline, skipped);
        }
        finally
        {
            _skipped = outer;
        }
    }

    private static SketchGeometry Assemble(
        IReadOnlyList<SketchShape> shapes, int width, int height, int border, OutlineStyle outline, List<string> skipped)
    {
        using var inside = Rectangle(new SKRect(border, border, width - border, height - border));
        var (rawFloor, rawRooms, pureGrid) = Union(shapes, width, height, border, inside);

        Exception? failure = null;
        SKPath floor = rawFloor, roomGround = rawRooms;
        try
        {
            // Um mapa só de quadrados inteiros não tem o que limpar, e os mapas gerados (Exact) já saem
            // certos: a limpeza só existe para os traços feitos à mão.
            if (!pureGrid && !shapes.All(s => s.Exact))
                (floor, roomGround) = shapes.Any(s => s.Exact)
                    ? CleanNearHand(width, height, border, shapes, rawFloor, rawRooms, inside)
                    : Clean(shapes, rawFloor, rawRooms, inside);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            (floor, roomGround, failure) = (rawFloor, rawRooms, ex);
        }

        // O tratamento mexe só no chão que sobrou (nunca nos traços um a um, que a borracha corrigiu):
        // ele não tem como criar um pedaço que não aparece no desenho.
        if (outline == OutlineStyle.Natural) (floor, roomGround) = (Rough(floor), Rough(roomGround));
        if (outline == OutlineStyle.Tidy) (floor, roomGround) = SquaredGround(floor, roomGround);

        roomGround = Merged(roomGround, floor);
        var plainRooms = roomGround; // antes de o piso mudar embaixo dos vãos
        var map = new FloorMap(Contours.Tidied(floor), RoomContours(roomGround));
        IReadOnlyList<Opening> openings = [];
        try
        {
            using var hand = new HandCorridors(shapes);
            openings = OpeningFinder.Find(map, hand.Contains);
            if (SnapRooms(roomGround, floor, openings) is { } snapped)
            {
                roomGround = Merged(snapped, floor);
                map.SetRooms(RoomContours(roomGround));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failure ??= ex;
        }
        map.SetOpenings(openings);

        return new SketchGeometry(roomGround, floor, map)
        {
            CleanupError = failure, SkippedSteps = skipped, PlainRooms = plainRooms,
        };
    }

    private const double RoughStep = 0.4;  // distância entre os pontos do contorno irregular
    private const double RoughWave = 0.9;  // ondas por quadrado
    private const double RoughReach = 0.8; // a parede anda no máximo metade disto para cada lado

    /// <summary>
    /// Paredes de caverna: cada ponto do contorno é empurrado conforme o lugar onde está. Sala e piso
    /// andam juntos onde se encostam, e um desenho longe não muda nada.
    /// </summary>
    private static SKPath Rough(SKPath area)
    {
        var loops = Contours.Exact(area).Select(loop =>
        {
            var points = new List<Vec2>();
            for (var i = 0; i < loop.Count; i++)
            {
                Vec2 a = loop[i], b = loop[(i + 1) % loop.Count];
                var steps = Math.Max(1, (int)Math.Ceiling(Vec2.Distance(a, b) / RoughStep));
                for (var s = 0; s < steps; s++)
                {
                    var p = a + (b - a) * ((double)s / steps);
                    var w = p * RoughWave;
                    points.Add(p + new Vec2(Noise(w.X, w.Y, 1), Noise(w.X, w.Y, 2)) * RoughReach);
                }
            }
            return (IReadOnlyList<Vec2>)points;
        });
        return Contours.ToPath(loops);
    }

    /// <summary>Ruído suave entre -0,5 e 0,5.</summary>
    private static double Noise(double x, double y, int channel)
    {
        int left = (int)Math.Floor(x), top = (int)Math.Floor(y);
        double fx = x - left, fy = y - top;
        double u = fx * fx * (3 - 2 * fx), v = fy * fy * (3 - 2 * fy);
        double Corner(int cx, int cy)
        {
            unchecked
            {
                var h = (uint)(cx * 374761393 + cy * 668265263 + channel * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177;
                return (h ^ (h >> 16)) / (double)uint.MaxValue - 0.5;
            }
        }
        double upper = Corner(left, top) + (Corner(left + 1, top) - Corner(left, top)) * u;
        double lower = Corner(left, top + 1) + (Corner(left + 1, top + 1) - Corner(left, top + 1)) * u;
        return upper + (lower - upper) * v;
    }

    private const double SquaredDetail = 0.8; // recortes menores que isto somem ao alinhar
    private const double SquaredAxis = 25;    // graus: um lado até aqui do eixo vira reto

    private const double RoundFill = 0.72;    // uma forma cheia e sem reentrâncias (oval, círculo) vira retângulo
    private const double RoundConvex = 0.95;

    private static (SKPath Floor, SKPath Rooms) SquaredGround(SKPath floor, SKPath rooms)
    {
        var squared = Squared(floor);
        if (rooms.IsEmpty) return (squared, rooms);
        // Alinhadas por conta própria, as salas não chegavam às paredes novas e sobravam faixas de corredor:
        // sala é o chão alinhado menos os corredores.
        using var halls = SafeOp(floor, rooms, SKPathOp.Difference);
        using var corridors = Squared(halls, smallest: 1);
        return (squared, SafeOp(squared, corridors, SKPathOp.Difference));
    }

    /// <param name="smallest">Pedaços com menos área que isto saem.</param>
    private static SKPath Squared(SKPath area, double smallest = 0) =>
        Contours.ToPath(Contours.Exact(area)
            .Where(loop => Math.Abs(Geo.SignedArea(loop)) >= smallest)
            .Select(loop => (IReadOnlyList<Vec2>)(Boxed(loop) ?? Squared(loop))));

    /// <summary>O retângulo de mesma área para um contorno arredondado; null para os outros.</summary>
    private static List<Vec2>? Boxed(List<Vec2> loop)
    {
        double left = loop.Min(v => v.X), right = loop.Max(v => v.X), top = loop.Min(v => v.Y), bottom = loop.Max(v => v.Y);
        var area = Math.Abs(Geo.SignedArea(loop));
        var fill = area / Math.Max(1e-9, (right - left) * (bottom - top));
        var hull = StrokeRecognizer.Hull(loop.Select(v => v.ToStrokePoint()).ToList())
            .Select(p => new Vec2(p.X, p.Y)).ToList();
        if (fill < RoundFill || area < RoundConvex * Math.Abs(Geo.SignedArea(hull))) return null;

        var shrink = (1 - Math.Sqrt(Math.Min(1, fill))) / 2;
        double Side(double v) => Math.Round(v, MidpointRounding.AwayFromZero);
        double x0 = Side(left + (right - left) * shrink), x1 = Side(right - (right - left) * shrink);
        double y0 = Side(top + (bottom - top) * shrink), y1 = Side(bottom - (bottom - top) * shrink);
        return x1 - x0 >= 1 && y1 - y0 >= 1 ? [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)] : null;
    }

    /// <summary>O contorno com os lados quase retos postos no eixo e os cantos nas linhas da grade.</summary>
    private static List<Vec2> Squared(List<Vec2> loop)
    {
        // A simplificação guarda o primeiro ponto: ele tem de ser um canto, e o mais afastado do meio é um.
        var middle = new Vec2(loop.Average(v => v.X), loop.Average(v => v.Y));
        var first = Enumerable.Range(0, loop.Count).MaxBy(i => Vec2.Distance(loop[i], middle));
        var turned = loop.Skip(first).Concat(loop.Take(first)).Select(v => v.ToStrokePoint()).ToList();
        var points = StrokeRecognizer.Simplify(turned, SquaredDetail).Select(p => new Vec2(p.X, p.Y)).ToArray();

        // Os pontos ligados por lados deitados dividem a mesma altura (e os ligados por lados em pé, a mesma
        // coluna), todos de uma vez: um lado de cada vez entortava o vizinho.
        var rows = Enumerable.Range(0, points.Length).ToArray();
        var columns = (int[])rows.Clone();
        for (var i = 0; i < points.Length; i++)
        {
            var next = (i + 1) % points.Length;
            var d = points[next] - points[i];
            var slope = Math.Atan2(Math.Abs(d.Y), Math.Abs(d.X)) * 180 / Math.PI;
            if (slope <= SquaredAxis) Join(rows, i, next);
            else if (slope >= 90 - SquaredAxis) Join(columns, i, next);
        }
        var ys = Enumerable.Range(0, points.Length).ToLookup(i => rows[i], i => points[i].Y);
        var xs = Enumerable.Range(0, points.Length).ToLookup(i => columns[i], i => points[i].X);
        static double Snap(double v) => Math.Round(v, MidpointRounding.AwayFromZero);
        var snapped = points
            .Select((_, i) => new Vec2(Snap(xs[columns[i]].Average()), Snap(ys[rows[i]].Average())))
            .ToList();
        for (var i = snapped.Count - 1; i >= 0 && snapped.Count > 1; i--)
            if (snapped[i] == snapped[(i + 1) % snapped.Count]) snapped.RemoveAt(i);

        // Pequeno demais para a grade (um furo, um fiapo): fica como está.
        return snapped.Count >= 3 && Math.Abs(Geo.SignedArea(snapped)) >= 0.5 ? snapped : loop;

        static void Join(int[] groups, int a, int b)
        {
            var (from, to) = (groups[b], groups[a]);
            for (var i = 0; i < groups.Length; i++)
                if (groups[i] == from) groups[i] = to;
        }
    }

    private const double DoorOnOpening = 0.35; // uma porta com o meio a menos disto do vão é a porta dele

    /// <summary>
    /// As salas como elas são pintadas: o piso só muda embaixo de um vão que tem mesmo uma porta
    /// desenhada nele. Num vão sem porta (corredor largo, porta tirada, portas automáticas desligadas)
    /// vale o contorno da sala; levado até a corda, o piso claro entrava torto pelo corredor.
    /// </summary>
    internal static SKPath RoomsUnder(SketchGeometry geometry, IReadOnlyList<Opening> withDoor)
    {
        var plain = geometry.PlainRooms;
        if (SnapRooms(plain, geometry.Floor, withDoor) is not { } snapped) return plain;
        return Merged(snapped, geometry.Floor);
    }

    /// <summary>Os vãos que têm uma das portas desenhadas.</summary>
    internal static List<int> OpeningsWithDoor(IReadOnlyList<Opening> openings, IEnumerable<DoorPiece> doors)
    {
        var middles = doors.Select(d => d.Chord.Middle).ToList();
        return Enumerable.Range(0, openings.Count)
            .Where(i => middles.Any(m => openings[i].DistanceTo(m) < DoorOnOpening))
            .ToList();
    }

    /// <summary>Os contornos de uma área de sala, orientados como os de <see cref="FloorMap.RoomLoops"/>.</summary>
    internal static IReadOnlyList<IReadOnlyList<Vec2>> OrientedRoomLoops(SKPath rooms) =>
        [.. Contours.Reordered(Contours.Oriented(RoomContours(rooms)))];

    /// <summary>
    /// Os contornos das salas, quase sem mexer: entre dois pedaços de sala pode haver um fiapo de corredor
    /// de milésimos, e arredondar cada um por conta própria os cruzaria.
    /// </summary>
    private static List<List<Vec2>> RoomContours(SKPath rooms) => Contours.Tidied(rooms, 0.005, RoomTidy);

    /// <summary>
    /// As salas sem contornos encostados um no outro (as contas entre formas às vezes deixam uma lasca
    /// separada dividindo uma aresta, e o contorno dela sairia do avesso) e sem os furos minúsculos de
    /// corredor que sobram no meio delas.
    /// </summary>
    private static SKPath Merged(SKPath rooms, SKPath floor)
    {
        if (rooms.IsEmpty) return rooms;
        var merged = rooms.Simplify() ?? rooms;
        var loops = Contours.Exact(merged);
        var depths = Contours.Depths(loops);
        var small = Enumerable.Range(0, loops.Count)
            .Where(i => depths[i] % 2 == 1 && Math.Abs(Geo.SignedArea(loops[i])) < PinHole)
            .ToList();
        if (small.Count == 0) return merged;

        var ground = new RegionIndex(Contours.Exact(floor));
        var pinholes = small
            .Where(i => ground.Contains(loops[i].Aggregate(Vec2.Zero, (sum, p) => sum + p) / loops[i].Count))
            .Select(i => loops[i])
            .ToList();
        if (pinholes.Count == 0) return merged;
        using var patches = Contours.ToPath(pinholes);
        return TryOp(merged, patches, SKPathOp.Union) ?? merged;
    }

    // ---------- União das formas ----------

    /// <summary>Só a união crua do chão, sem limpeza: bem mais rápida que montar a geometria.</summary>
    public static SKPath RawFloor(IReadOnlyList<SketchShape> shapes, int width, int height, int border)
    {
        using var inside = Rectangle(new SKRect(border, border, width - border, height - border));
        var (floor, rooms, _) = Union(shapes, width, height, border, inside);
        rooms.Dispose();
        return floor;
    }

    /// <summary>O chão e as salas só com a união das formas, dentro da faixa de rocha da borda.</summary>
    /// <returns>E se o desenho é só de quadrados inteiros, contornados direto.</returns>
    private static (SKPath Floor, SKPath Rooms, bool PureGrid) Union(
        IReadOnlyList<SketchShape> shapes, int width, int height, int border, SKPath inside)
    {
        // Os quadrados de um mapa em grade, que vêm primeiro, são contornados direto.
        var grid = GridOutline.Take(shapes, width, height, out var taken);
        if (grid is not null && taken == shapes.Count)
        {
            var limits = new SKRectI(border, border, width - border, height - border);
            return (grid.Floor(limits), grid.Rooms(limits), true);
        }

        var all = new SKRectI(0, 0, width, height);
        var (rooms, corridors) = CombineShapes(
            shapes.Skip(taken), grid?.Rooms(all) ?? new SKPath(), grid?.Corridors(all) ?? new SKPath());
        using (rooms)
        using (corridors)
        {
            using var union = UnionAll(rooms, [corridors]);
            return (Clipped(union, inside), Clipped(rooms, inside), false);
        }
    }

    /// <summary>
    /// A área dentro do retângulo; só faz a conta se alguma parte passar dele. Se o Skia desistir (num
    /// mapa enorme), o recorte é feito aqui mesmo: nada pode passar da faixa de rocha da borda.
    /// </summary>
    private static SKPath Clipped(SKPath area, SKPath inside)
    {
        var limits = inside.Bounds;
        var bounds = area.Bounds;
        return bounds.Left >= limits.Left && bounds.Top >= limits.Top && bounds.Right <= limits.Right &&
               bounds.Bottom <= limits.Bottom
            ? new SKPath(area)
            : area.Op(inside, SKPathOp.Intersect) ?? ClipByRect(area, limits);
    }

    private static SKPath ClipByRect(SKPath area, SKRect limits)
    {
        var cut = CutAround(area, limits);
        if (cut.Simplify() is not { } simple) return cut;
        cut.Dispose();
        return simple;
    }

    /// <summary>
    /// Junta salas e corredores na ordem do desenho. Uniões seguidas vão de uma vez só (muito mais
    /// rápido num mapa grande); cada borracha apaga o que veio antes dela.
    /// </summary>
    private static (SKPath Rooms, SKPath Corridors) CombineShapes(
        IEnumerable<SketchShape> shapes, SKPath rooms, SKPath corridors)
    {
        var newRooms = new List<SKPath>();
        var newCorridors = new List<SKPath>();
        var erasers = new List<SKPath>();

        foreach (var shape in shapes)
        {
            if (shape.Kind == ShapeKind.Street) continue; // só pintura

            if (shape.Kind is ShapeKind.Erase or ShapeKind.Rock or ShapeKind.Wall)
            {
                AddUnions();
                erasers.Add(Outline(shape));
            }
            else
            {
                Subtract();
                (shape.Kind is ShapeKind.Room or ShapeKind.RoomBrush ? newRooms : newCorridors).Add(Outline(shape));
            }
        }
        AddUnions();
        Subtract();
        return (rooms, corridors);

        void AddUnions()
        {
            Add(ref rooms, newRooms);
            Add(ref corridors, newCorridors);
        }

        static void Add(ref SKPath target, List<SKPath> parts)
        {
            if (parts.Count == 0) return;
            var union = UnionAll(target, parts);
            target.Dispose();
            target = union;
            Release(parts);
        }

        void Subtract()
        {
            if (erasers.Count == 0) return;
            using (var area = UnionAll(null, erasers))
            {
                rooms = Replace(rooms, area);
                corridors = Replace(corridors, area);
            }
            Release(erasers);

            SKPath Replace(SKPath target, SKPath area)
            {
                var result = TryOp(target, area, SKPathOp.Difference);
                if (result is null)
                {
                    // Se o Skia não aguentar todas de uma vez, vai uma de cada vez: perde-se no máximo uma.
                    result = new SKPath(target);
                    foreach (var eraser in erasers)
                    {
                        var next = SafeOp(result, eraser, SKPathOp.Difference);
                        result.Dispose();
                        result = next;
                    }
                }
                target.Dispose();
                return result;
            }
        }

        static void Release(List<SKPath> parts)
        {
            foreach (var part in parts) part.Dispose();
            parts.Clear();
        }
    }

    /// <summary>
    /// A união de todas as partes (e de <paramref name="start"/>, se houver), juntando aos pares: num
    /// mapa grande é dezenas de vezes mais rápido que uma de cada vez. O SKPath.OpBuilder faria algo
    /// parecido, mas abre buracos onde não há quando recebe uma área de vários pedaços.
    /// </summary>
    private static SKPath UnionAll(SKPath? start, IReadOnlyList<SKPath> parts)
    {
        if (parts.Count == 0) return start is null ? new SKPath() : new SKPath(start);

        // Em fila, os pares de uma rodada se juntam na seguinte: a árvore fica equilibrada.
        var queue = new Queue<(SKPath Path, bool Own)>(parts.Select(p => (p, false)));
        while (queue.Count > 1)
        {
            var (a, ownA) = queue.Dequeue();
            var (b, ownB) = queue.Dequeue();
            queue.Enqueue((SafeOp(a, b, SKPathOp.Union), true));
            if (ownA) a.Dispose();
            if (ownB) b.Dispose();
        }
        var (merged, own) = queue.Dequeue();
        using var empty = new SKPath();
        var result = SafeOp(start ?? empty, merged, SKPathOp.Union); // resolve também uma parte sozinha
        if (own) merged.Dispose();
        return result;
    }

    /// <summary>
    /// Uma operação entre áreas, insistindo: se o Skia não conseguir, tenta com as partes simplificadas
    /// e depois com a segunda deslocada por um fio. Null se nem assim.
    /// </summary>
    private static SKPath? TryOp(SKPath a, SKPath b, SKPathOp op)
    {
        if (a.Op(b, op) is { } direct) return direct;
        using var simpleA = a.Simplify() ?? new SKPath(a);
        using var simpleB = b.Simplify() ?? new SKPath(b);
        if (simpleA.Op(simpleB, op) is { } simple) return simple;
        foreach (var shift in Nudges.Skip(1))
        {
            using var moved = Nudged(b, shift);
            if (a.Op(moved, op) is { } result) return result;
            if (simpleA.Op(moved, op) is { } other) return other;
        }
        return null;
    }

    /// <summary>
    /// Uma operação entre áreas que não lança erro: no último caso mantém a primeira como estava e
    /// anota em <see cref="SketchGeometry.SkippedSteps"/>.
    /// </summary>
    private static SKPath SafeOp(SKPath a, SKPath b, SKPathOp op)
    {
        if (TryOp(a, b, op) is { } result) return result;
        Skipped("união das formas (" + op + ")");
        return new SKPath(a);
    }

    /// <summary>A área que uma forma cobre.</summary>
    internal static SKPath Outline(SketchShape shape)
    {
        // A borracha guarda o traço cru do mouse, com centenas de pontos cujas bordas se cruzam: sem
        // os que não mudam nada à vista, a área dela é calculada muitas vezes mais rápido.
        var stroke = shape.Kind == ShapeKind.Erase && shape.Points.Count > 16
            ? StrokeRecognizer.Simplify(shape.Points, EraserTolerance)
            : shape.Points;
        var points = stroke.Select(p => new SKPoint((float)p.X, (float)p.Y)).ToArray();
        var width = (float)Math.Max(shape.Kind == ShapeKind.Wall ? 0.1 : 0.5, shape.Width);

        if (shape.Kind is ShapeKind.Room or ShapeKind.CorridorArea or ShapeKind.Rock)
        {
            return Polygon(points, close: true);
        }

        var first = points[0];
        var brush = shape.Brush || shape.Kind == ShapeKind.RoomBrush;
        if (points.All(p => SKPoint.Distance(p, first) < 0.01f))
        {
            if (brush)
            {
                using var dot = new SKPathBuilder();
                dot.AddCircle(first.X, first.Y, width / 2);
                return dot.Detach();
            }
            return Rectangle(
                new SKRect(first.X - width / 2, first.Y - width / 2, first.X + width / 2, first.Y + width / 2));
        }

        using var line = Polygon(points, close: false);
        using var pen = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = width,
            StrokeCap = brush ? SKStrokeCap.Round : SKStrokeCap.Square,
            StrokeJoin = brush ? SKStrokeJoin.Round : SKStrokeJoin.Miter,
            StrokeMiter = 2,
        };
        return pen.GetFillPath(line) ?? new SKPath();
    }

    private static SKPath Polygon(SKPoint[] points, bool close)
    {
        using var builder = new SKPathBuilder();
        builder.AddPoly(points, close);
        return builder.Detach();
    }

    private static SKPath Rectangle(SKRect rect)
    {
        using var builder = new SKPathBuilder();
        builder.AddRect(rect);
        return builder.Detach();
    }

    // ---------- Limpeza ----------

    /// <summary>Como <see cref="SafeOp"/>, mas desiste da limpeza se falhar.</summary>
    private static SKPath Require(SKPath? result) =>
        result ?? throw new CleanupFailedException("Uma operação entre as formas falhou.");

    /// <summary>
    /// Um passo que só troca o piso (corredor por sala): se o Skia falhar, fica sem ele, mas o resto
    /// da limpeza continua.
    /// </summary>
    private static SKPath Optional(string name, SKPath rooms, Func<SKPath, SKPath> step)
    {
        try
        {
            return step(rooms);
        }
        catch (CleanupFailedException)
        {
            Skipped(name);
            return rooms;
        }
    }

    /// <summary>A conta, insistindo como <see cref="TryOp"/>; desiste da limpeza se não sair.</summary>
    private static SKPath Required(SKPath a, SKPath b, SKPathOp op) => Require(TryOp(a, b, op));

    private const float HandReach = 1.5f; // num mapa gerado, a limpeza só vale até aqui do que foi feito à mão

    /// <summary>
    /// Desenho feito por cima de um mapa gerado: a limpeza só vale perto do que foi riscado ou apagado
    /// à mão. No resto, o chão gerado fica exatamente como veio (uma parede longe não pode se mexer
    /// porque o usuário desenhou um corredor do outro lado do mapa).
    /// </summary>
    private static (SKPath Floor, SKPath Rooms) CleanNearHand(
        int width, int height, int border,
        IReadOnlyList<SketchShape> shapes, SKPath rawFloor, SKPath rawRooms, SKPath inside)
    {
        // Janelas retas em volta do que foi feito à mão: o Skia erra muito menos com retângulos do que
        // com um contorno arredondado.
        var windows = new List<SKRect>();
        foreach (var shape in shapes.Where(s => !s.Exact))
        {
            if (shape.Kind is ShapeKind.Room or ShapeKind.CorridorArea)
            {
                using var outline = Outline(shape);
                windows.Add(Inflated(outline.Bounds, HandReach));
            }
            else windows.AddRange(Around([shape], HandReach));
        }
        using var near = Boundary(windows);
        // Só a vizinhança (com folga) é limpa: num mapa grande é bem mais rápido e quase nunca falha.
        // O chão da vizinhança é refeito só com as formas que chegam nela: um caminho pequeno é muito
        // mais rápido de limpar, e o Skia erra bem menos do que ao recortar o contorno do mapa inteiro.
        var reaching = windows.Select(w => Inflated(w, 3)).ToList();
        var local = shapes.Where(s => reaching.Any(w => w.IntersectsWithInclusive(Reach(s)))).ToList();
        var (localFloor, localRooms, _) = Union(local, width, height, border, inside);
        using (localFloor)
        using (localRooms)
        {
            var (floor, rooms) = Clean(shapes, localFloor, localRooms, inside);
            // O piso de sala é só aparência: se a conta falhar ali, o chão limpo continua valendo.
            return (Within(floor, rawFloor), Optional("salas junto do que foi feito à mão", rawRooms, raw => Within(rooms, raw)));
        }

        // Até onde a forma pode chegar (a quina viva do traço passa um pouco da largura).
        static SKRect Reach(SketchShape s) => SKRect.Inflate(
            new SKRect(
                (float)s.Points.Min(p => p.X), (float)s.Points.Min(p => p.Y),
                (float)s.Points.Max(p => p.X), (float)s.Points.Max(p => p.Y)),
            (float)Math.Max(0.5, s.Width) + 0.01f, (float)Math.Max(0.5, s.Width) + 0.01f);

        static SKPath Boundary(IReadOnlyList<SKRect> boxes)
        {
            using var region = new SKRegion();
            foreach (var b in boxes)
                region.Op(
                    new SKRectI(
                        (int)Math.Floor(b.Left), (int)Math.Floor(b.Top), (int)Math.Ceiling(b.Right),
                        (int)Math.Ceiling(b.Bottom)),
                    SKRegionOperation.Union);
            using var boundary = region.GetBoundaryPath();
            // Fora das linhas inteiras e das metades, onde ficam as paredes geradas: bordas que
            // coincidem são o ponto fraco do Skia.
            var shifted = new SKPath();
            boundary.Transform(SKMatrix.CreateTranslation(0.0213f, 0.0171f), shifted);
            return shifted;
        }

        SKPath Within(SKPath cleaned, SKPath raw)
        {
            // As três contas usam a mesma janela, para os dois pedaços continuarem se encaixando.
            foreach (var shift in Nudges)
            {
                using var window = Nudged(near, shift);
                using var here = OnWindow(cleaned, window, SKPathOp.Intersect);
                using var elsewhere = OnWindow(raw, window, SKPathOp.Difference);
                if (here is not null && elsewhere is not null && here.Op(elsewhere, SKPathOp.Union) is { } result)
                    return result;
            }
            return Spliced(cleaned, raw);
        }

        // Quando o Skia não consegue tirar a janela do mapa inteiro (nem deslocada), a costura é feita
        // pelas diferenças: ao chão bruto se somam e dele se tiram só os pedaços que a limpeza mudou ali.
        SKPath Spliced(SKPath cleaned, SKPath raw)
        {
            using var rawHere = OnWindow(raw, near, SKPathOp.Intersect);
            using var cleanHere = OnWindow(cleaned, near, SKPathOp.Intersect);
            if (rawHere is null || cleanHere is null) return Require(null);
            using var added = Required(cleanHere, rawHere, SKPathOp.Difference);
            using var removed = Required(rawHere, cleanHere, SKPathOp.Difference);
            using (var grown = TryOp(raw, added, SKPathOp.Union))
                if (grown is not null && TryOp(grown, removed, SKPathOp.Difference) is { } whole)
                    return whole;

            // Um pedaço de cada vez: o que não sair fica como no chão bruto, só ali.
            var result = new SKPath(raw);
            foreach (var (part, op) in new[] { (added, SKPathOp.Union), (removed, SKPathOp.Difference) })
            {
                foreach (var piece in Pieces(Contours.Exact(part)))
                {
                    using var area = Contours.ToPath(piece);
                    if (TryOp(result, area, op) is not { } next)
                    {
                        Skipped("conserto junto do que foi feito à mão");
                        continue;
                    }
                    result.Dispose();
                    result = next;
                }
            }
            return result;
        }
    }

    private static (SKPath Floor, SKPath Rooms) Clean(
        IReadOnlyList<SketchShape> shapes, SKPath rawFloor, SKPath rawRooms, SKPath inside)
    {
        if (rawFloor.IsEmpty) return (rawFloor, rawRooms);

        // Onde o chão muda em relação à união das formas.
        var changed = new List<SKRect>();
        // Mapas só de quadrados inteiros não têm frestas.
        var solid = shapes.All(s => s.Kind is ShapeKind.Room or ShapeKind.CorridorArea)
            ? rawFloor
            : CloseSlits(rawFloor, inside, changed);
        // Em forma canônica: o conserto não pode depender do sentido nem do começo que o Skia escolheu.
        var exact = Contours.Canonical(Contours.Exact(solid));
        var loops = new List<List<Vec2>>(exact.Count);
        foreach (var loop in exact)
        {
            var tidy = Contours.Tidy(loop);
            if (tidy.Count >= 3 && Math.Abs(Geo.SignedArea(tidy)) >= TinyLoop) loops.Add(tidy);
            else changed.Add(Geo.Bounds(loop));
        }
        var cleaned = ContourCleanup.Clean(loops, CleanupContext(shapes, exact));
        changed.AddRange(cleaned.Touched);

        var floor = rawFloor;
        var rooms = rawRooms;
        if (cleaned.Changes > 0 || changed.Count > 0)
        {
            var depths = Contours.Depths(loops);
            if (!Contours.Depths(cleaned.Loops).SequenceEqual(depths))
                throw new CleanupFailedException("A limpeza mudaria o que está dentro de quê.");
            using var polygons = Contours.ToPath(cleaned.Loops);
            floor = Clipped(polygons, inside); // nada passa da faixa de rocha da borda
            CheckPlausible(loops, depths, cleaned, floor);

            var windows = changed.Select(r => Inflated(r, 0.3f)).ToList();
            var grown = Optional("chão novo das salas", rawRooms, r => GrownRooms(rawFloor, floor, r, windows));
            try
            {
                rooms = Trimmed(rawFloor, floor, grown, windows);
            }
            catch (CleanupFailedException)
            {
                rooms = SafeOp(grown, floor, SKPathOp.Intersect);
            }
        }

        rooms = Optional("bolsões de corredor", rooms, r => ReclaimPockets(shapes, floor, r));
        rooms = Optional("lascas de corredor", rooms, r => ReclaimSlivers(shapes, floor, r));
        return (floor, rooms);
    }

    /// <summary>O que a limpeza consulta no desenho; cada parte só é calculada se for preciso.</summary>
    private static ContourCleanup.Context CleanupContext(IReadOnlyList<SketchShape> shapes, List<List<Vec2>> floor)
    {
        var kinds = new Lazy<OutlineKinds>(() => new OutlineKinds(shapes));
        var ground = new Lazy<RegionIndex>(() => new RegionIndex(floor));
        Func<Vec2, bool>? erased = null;
        if (shapes.Any(s => s.Kind == ShapeKind.Erase))
        {
            var area = new Lazy<RegionIndex>(() => ErasedArea(shapes));
            erased = p => area.Value.Contains(p);
        }
        return new ContourCleanup.Context((a, b) => kinds.Value.Of(a, b), p => ground.Value.Contains(p), erased);
    }

    /// <summary>Por onde a borracha passou.</summary>
    private static RegionIndex ErasedArea(IReadOnlyList<SketchShape> shapes)
    {
        var erasers = shapes.Where(s => s.Kind == ShapeKind.Erase).Select(Outline).ToList();
        using var union = UnionAll(null, erasers);
        foreach (var eraser in erasers) eraser.Dispose();
        return new RegionIndex(Contours.Exact(union));
    }

    /// <summary>
    /// Fecha as frestas de rocha finíssimas entre dois trechos de frente um para o outro (traços que quase
    /// se encostam): sem isso virariam uma parede inteira no meio do chão, separando as duas partes.
    /// </summary>
    /// <param name="changed">Recebe onde as frestas foram fechadas.</param>
    private static SKPath CloseSlits(SKPath floor, SKPath inside, List<SKRect> changed)
    {
        // O chão fica do lado Perp de cada trecho; a ordem canônica faz os remendos saírem sempre iguais.
        var loops = Contours.Reordered(Contours.Oriented(Contours.Exact(floor)));
        var starts = new List<Vec2>();
        var ends = new List<Vec2>();
        foreach (var loop in loops)
        {
            for (var i = 0; i < loop.Count; i++)
            {
                starts.Add(loop[i]);
                ends.Add(loop[(i + 1) % loop.Count]);
            }
        }
        var grid = new SegmentGrid([.. starts], [.. ends]);
        var ground = new Lazy<RegionIndex>(() => new RegionIndex(loops));
        var patches = new List<SKPath>();
        var near = new List<int>();
        for (var i = 0; i < starts.Count; i++)
        {
            Vec2 a = starts[i], b = ends[i];
            var length = Vec2.Distance(a, b);
            if (length < 0.02) continue;
            var along = (b - a) / length;
            var rock = -along.Perp;
            grid.Query(
                Math.Min(a.X, b.X) - SlitWidth, Math.Min(a.Y, b.Y) - SlitWidth,
                Math.Max(a.X, b.X) + SlitWidth, Math.Max(a.Y, b.Y) + SlitWidth, near);
            foreach (var j in near)
            {
                if (j <= i) continue;
                Vec2 c = starts[j], d = ends[j];
                if (along.Dot((d - c).Unit) > -0.99) continue; // precisam estar de frente (até uns 8 graus)
                double at = (c - a).Dot(along), to = (d - a).Dot(along);
                double from = Math.Max(0, Math.Min(at, to)), until = Math.Min(length, Math.Max(at, to));
                if (until - from < 0.02) continue;
                // A largura da fresta, medida só onde os dois trechos estão lado a lado.
                double gapC = (c - a).Dot(rock), gapD = (d - a).Dot(rock);
                double Gap(double s) => gapC + (gapD - gapC) * (s - at) / (to - at);
                double first = Gap(from), second = Gap(until);
                if (Math.Min(first, second) < -1e-4 || Math.Min(first, second) >= SlitWidth ||
                    Math.Max(first, second) <= 1e-4) continue;
                // Onde a fresta passa da largura, ela fica: a ponta fina de uma cunha de rocha acaba romba.
                if (first > SlitWidth) from = at + (SlitWidth - gapC) / (gapD - gapC) * (to - at);
                if (second > SlitWidth) until = at + (SlitWidth - gapC) / (gapD - gapC) * (to - at);
                if (until - from < 0.02) continue;

                var middle = (from + until) / 2;
                if (ground.Value.Contains(a + along * middle + rock * (Gap(middle) / 2))) continue;
                Vec2[] patch =
                [
                    a + along * from - rock * 0.004, a + along * until - rock * 0.004,
                    a + along * until + rock * (Gap(until) + 0.004), a + along * from + rock * (Gap(from) + 0.004),
                ];
                patches.Add(Polygon(patch.Select(v => v.ToSKPoint()).ToArray(), close: true));
                changed.Add(Geo.Bounds(patch));
            }
        }
        if (patches.Count == 0) return floor;

        using var gaps = UnionAll(null, patches);
        foreach (var patch in patches) patch.Dispose();
        // Sem conseguir juntar os remendos, as frestas ficam, mas o resto da limpeza continua.
        if (TryOp(floor, gaps, SKPathOp.Union) is not { } filled)
        {
            Skipped("fechar frestas");
            return floor;
        }
        using (filled) return Clipped(filled, inside);
    }

    /// <summary>
    /// O chão que a limpeza criou (um canto refeito, um entalhe fechado) vira sala quando encosta mais em
    /// sala que em corredor; o que prolonga um corredor continua corredor.
    /// </summary>
    /// <param name="windows">Onde o chão mudou.</param>
    private static SKPath GrownRooms(SKPath rawFloor, SKPath floor, SKPath rooms, List<SKRect> windows)
    {
        if (rooms.IsEmpty || windows.Count == 0) return rooms;
        using var newFloor = Local(floor, windows);
        using var oldFloor = Local(rawFloor, windows);
        using var added = Required(newFloor, oldFloor, SKPathOp.Difference);
        if (added.IsEmpty) return rooms;
        // Fiapos de poucos centésimos virariam espinhos no contorno da sala (e vãos tortos).
        using var solid = Opened(added, GainSliver);
        var ground = new RegionIndex(Contours.Exact(newFloor));
        return Absorb(rooms, solid, (piece, roomIndex, _) =>
        {
            double room = 0, corridor = 0;
            foreach (var loop in piece)
            {
                foreach (var (beyond, length) in Border(loop))
                {
                    if (roomIndex.Contains(beyond)) room += length;
                    else if (ground.Contains(beyond)) corridor += length;
                }
            }
            return room > 0 && room >= corridor;
        });
    }

    /// <summary>As salas sem o chão que a limpeza tirou: sala nenhuma passa do chão limpo.</summary>
    private static SKPath Trimmed(SKPath rawFloor, SKPath floor, SKPath rooms, List<SKRect> windows)
    {
        if (rooms.IsEmpty || windows.Count == 0) return rooms;
        using var newFloor = Local(floor, windows);
        using var oldFloor = Local(rawFloor, windows);
        using var removed = Required(oldFloor, newFloor, SKPathOp.Difference);
        return removed.IsEmpty ? rooms : Required(rooms, removed, SKPathOp.Difference);
    }

    /// <summary>
    /// A parte da área dentro das janelas. Só os contornos que tocam uma janela entram na conta (os
    /// outros não mudam o que está dentro delas), então o custo não cresce com o resto do mapa.
    /// </summary>
    private static SKPath Local(SKPath area, List<SKRect> windows)
    {
        var loops = Contours.Exact(area)
            .Where(loop =>
            {
                var bounds = Geo.Bounds(loop);
                return windows.Any(w => w.IntersectsWithInclusive(bounds));
            })
            .ToList();
        using var near = Contours.ToPath(loops);
        // A união das janelas, arredondadas para quadrados inteiros: a região do Skia junta centenas
        // de retângulos sobrepostos num contorno limpo.
        using var region = new SKRegion();
        foreach (var w in windows)
            region.Op(
                new SKRectI(
                    (int)Math.Floor(w.Left), (int)Math.Floor(w.Top), (int)Math.Ceiling(w.Right),
                    (int)Math.Ceiling(w.Bottom)),
                SKRegionOperation.Union);
        using var union = region.GetBoundaryPath();
        foreach (var shift in Nudges)
        {
            using var window = Nudged(union, shift);
            if (OnWindow(near, window, SKPathOp.Intersect) is { } result) return result;
        }
        return Require(null);
    }

    /// <summary>
    /// Uma conta entre uma área e uma janela reta. Em mapas grandes o Skia pode desistir por causa de um
    /// contorno que se toca longe dali: aí tenta com a área recortada só em volta da janela (o que sobra
    /// dentro dela é o mesmo) e, por último, simplificada.
    /// </summary>
    internal static SKPath? OnWindow(SKPath area, SKPath window, SKPathOp op)
    {
        if (area.Op(window, op) is { } direct) return direct;
        if (op == SKPathOp.Intersect)
        {
            using var cut = CutAround(area, SKRect.Inflate(window.Bounds, 2, 2));
            if (cut.Op(window, op) is { } result) return result;
        }
        using var simple = area.Simplify();
        return simple?.Op(window, op);
    }

    /// <summary>
    /// A área recortada num retângulo, contorno por contorno (Sutherland-Hodgman): dentro dele ela
    /// continua igual, porque o número de voltas em torno de cada ponto não muda.
    /// </summary>
    private static SKPath CutAround(SKPath area, SKRect box)
    {
        using var builder = new SKPathBuilder { FillType = area.FillType };
        foreach (var loop in Contours.Exact(area))
        {
            var cut = Side(loop, p => p.X - box.Left);
            cut = Side(cut, p => box.Right - p.X);
            cut = Side(cut, p => p.Y - box.Top);
            cut = Side(cut, p => box.Bottom - p.Y);
            if (cut.Count >= 3) builder.AddPoly(cut.Select(v => v.ToSKPoint()).ToArray(), close: true);
        }
        return builder.Detach();

        // Fica o lado em que "dentro" não é negativo; onde o contorno cruza a borda, entra o ponto do cruzamento.
        static List<Vec2> Side(List<Vec2> loop, Func<Vec2, double> inside)
        {
            var kept = new List<Vec2>(loop.Count + 4);
            for (var i = 0; i < loop.Count; i++)
            {
                Vec2 from = loop[(i + loop.Count - 1) % loop.Count], to = loop[i];
                double a = inside(from), b = inside(to);
                if ((a < 0) != (b < 0)) kept.Add(Vec2.Lerp(from, to, a / (a - b)));
                if (b >= 0) kept.Add(to);
            }
            return kept;
        }
    }

    /// <summary>
    /// Bordas que coincidem (paredes geradas sobre linhas inteiras) são o ponto fraco do Skia, ainda mais
    /// em mapas grandes: quando uma conta com uma janela falha, ela é refeita com a janela deslocada por
    /// um fio. A primeira tentativa é sempre sem deslocar.
    /// </summary>
    private static readonly SKPoint[] Nudges = [new(0, 0), new(0.0137f, 0.0191f), new(-0.0171f, -0.0113f)];

    private static SKPath Nudged(SKPath area, SKPoint shift)
    {
        var moved = new SKPath();
        area.Transform(SKMatrix.CreateTranslation(shift.X, shift.Y), moved);
        return moved;
    }

    private static SKRect Inflated(SKRect rect, float margin) => SKRect.Inflate(rect, margin, margin);

    /// <summary>Uma caixa por trecho dos traços dados, com a largura deles e a margem pedida.</summary>
    private static List<SKRect> Around(IEnumerable<SketchShape> shapes, float margin)
    {
        var boxes = new List<SKRect>();
        foreach (var shape in shapes)
        {
            // Traços compridos viram poucos trechos retos.
            var points = StrokeRecognizer.Simplify(shape.Points, 0.5);
            var reach = (float)Math.Max(0.5, shape.Width) / 2 + margin;
            for (var i = 0; i < Math.Max(1, points.Count - 1); i++)
            {
                StrokePoint a = points[i], b = points[Math.Min(i + 1, points.Count - 1)];
                boxes.Add(new SKRect(
                    (float)Math.Min(a.X, b.X) - reach, (float)Math.Min(a.Y, b.Y) - reach,
                    (float)Math.Max(a.X, b.X) + reach, (float)Math.Max(a.Y, b.Y) + reach));
            }
        }
        return boxes;
    }

    private static void CheckPlausible(
        List<List<Vec2>> loops, int[] depths, ContourCleanup.Result cleaned, SKPath floor)
    {
        var before = Contours.Area(loops, depths);
        var after = Contours.Area(Contours.Tidied(floor));
        var perimeter = loops.Sum(Geo.Perimeter);
        if (Math.Abs(after - before) > 2 + 0.05 * perimeter + 0.02 * before ||
            cleaned.SweptArea > 3 + 0.15 * perimeter || (before > 1 && floor.IsEmpty))
            throw new CleanupFailedException($"A limpeza mudaria demais o chão: {before:F1} viraria {after:F1}.");
    }

    /// <summary>
    /// Chão que já foi sala (apagado e redesenhado com um corredor por cima) e está cercado de sala
    /// volta a ter o piso de sala.
    /// </summary>
    private static SKPath ReclaimPockets(IReadOnlyList<SketchShape> shapes, SKPath floor, SKPath rooms)
    {
        // Só onde a borracha passou pode ter sobrado chão que já foi sala.
        var erased = Around(shapes.Where(s => s.Kind == ShapeKind.Erase), 0.05f);
        if (erased.Count == 0 || rooms.IsEmpty) return rooms;
        var outlines = new List<SKPath>();
        foreach (var shape in shapes.Where(s => s.Kind is ShapeKind.Room or ShapeKind.RoomBrush))
        {
            var outline = Outline(shape);
            if (erased.Any(box => box.IntersectsWithInclusive(outline.Bounds))) outlines.Add(outline);
            else outline.Dispose();
        }
        if (outlines.Count == 0) return rooms;

        using var everRoom = UnionAll(null, outlines);
        foreach (var outline in outlines) outline.Dispose();
        // As salas também entram só com o pedaço perto da borracha: o contorno inteiro de uma caverna
        // enorme fazia o Skia desistir, e o bolsão ficava com piso de corredor.
        var around = erased.Select(r => Inflated(r, 1.5f)).ToList();
        using var nearFloor = Local(floor, erased);
        using var nearEver = Local(everRoom, around);
        using var nearRooms = Local(rooms, around);
        using var wasRoom = Required(nearFloor, nearEver, SKPathOp.Intersect);
        using var pockets = Required(wasRoom, nearRooms, SKPathOp.Difference);
        return Absorb(rooms, pockets, (piece, roomIndex, area) =>
        {
            var share = RoomShare(piece, roomIndex);
            return share >= LargePocketShare || (share >= PocketShare && area <= LargePocket);
        });
    }

    /// <summary>
    /// Lascas de corredor finas demais grudadas numa sala viram sala. Um trecho fino que liga dois
    /// pedaços de corredor (um corredor passando rente à sala) continua corredor.
    /// </summary>
    private static SKPath ReclaimSlivers(IReadOnlyList<SketchShape> shapes, SKPath floor, SKPath rooms)
    {
        // Mapas em grade não têm lascas: só perto do que foi riscado ou apagado à mão.
        var windows = Around(
            shapes.Where(s => !s.Exact && s.Kind is ShapeKind.Corridor or ShapeKind.Erase), SliverReach);
        if (windows.Count == 0 || rooms.IsEmpty) return rooms;
        using var nearFloor = Local(floor, windows);
        using var nearRooms = Local(rooms, windows.Select(r => Inflated(r, 1.5f)).ToList());
        using var corridors = Required(nearFloor, nearRooms, SKPathOp.Difference);
        if (corridors.IsEmpty) return rooms;

        // Um pedaço de corredor de cada vez (encolher e engordar um traçado enorme de uma vez é lento), e
        // só os que encostam em alguma sala.
        var roomIndex = new RegionIndex(Contours.Exact(rooms));
        var wide = new List<List<Vec2>>();
        var thin = new List<List<Vec2>>();
        foreach (var piece in Pieces(Contours.Exact(corridors)))
        {
            if (!piece.Any(loop => Border(loop).Any(s => roomIndex.Contains(s.Beyond)))) continue;
            using var area = Contours.ToPath(piece);
            using var open = Opened(area, SliverRadius);
            using var narrow = Required(area, open, SKPathOp.Difference);
            wide.AddRange(Contours.Exact(open));
            thin.AddRange(Contours.Exact(narrow));
        }
        if (thin.Count == 0) return rooms;
        using var slivers = Contours.ToPath(thin);
        var corridor = new RegionIndex(wide);

        // Pedaços encostados na borda de uma janela são sobras do recorte.
        bool Inside(Vec2 p) => windows.Any(w =>
            p.X > w.Left + 0.1 && p.X < w.Right - 0.1 && p.Y > w.Top + 0.1 && p.Y < w.Bottom - 0.1);

        return Absorb(rooms, slivers, (piece, current, _) =>
            RoomShare(piece, current) >= PocketShare && piece[0].All(Inside) && Contacts(piece, corridor) < 2);
    }

    /// <summary>Separa os contornos em pedaços: cada borda de fora com os buracos dela, orientados.</summary>
    private static IEnumerable<List<List<Vec2>>> Pieces(List<List<Vec2>> loops)
    {
        if (loops.Count == 0) yield break;
        var depths = Contours.Depths(loops);
        var oriented = Contours.Oriented(loops, depths);
        var bounds = oriented.Select(Geo.Bounds).ToArray();
        var holes = Enumerable.Range(0, loops.Count).Where(i => depths[i] % 2 == 1).ToList();
        for (var i = 0; i < loops.Count; i++)
        {
            if (depths[i] % 2 != 0) continue;
            var piece = new List<List<Vec2>> { oriented[i] };
            foreach (var hole in holes)
            {
                if (depths[hole] != depths[i] + 1) continue;
                var probe = Vec2.Lerp(oriented[hole][0], oriented[hole][1], 0.5);
                if (bounds[i].Contains((float)probe.X, (float)probe.Y) && Geo.PointInPolygon(oriented[i], probe))
                    piece.Add(oriented[hole]);
            }
            yield return piece;
        }
    }

    /// <summary>Encolhe e engorda de volta: o que for mais fino que o dobro do raio some.</summary>
    private static SKPath Opened(SKPath area, float radius)
    {
        using var ring = Stroked(area, 2 * radius, SKStrokeJoin.Miter);
        var eroded = Required(area, ring, SKPathOp.Difference);
        if (eroded.IsEmpty) return eroded;
        using (eroded)
        {
            using var grow = Stroked(eroded, 2 * radius, SKStrokeJoin.Miter);
            return Required(eroded, grow, SKPathOp.Union);
        }
    }

    private static SKPath Stroked(SKPath area, float width, SKStrokeJoin join)
    {
        using var pen = new SKPaint
        {
            Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeJoin = join, StrokeMiter = 2,
        };
        return Require(pen.GetFillPath(area));
    }

    /// <summary>
    /// Passa para as salas os pedaços de <paramref name="candidates"/> que <paramref name="accept"/>
    /// aprovar, dados o pedaço, as salas atuais e a área dele.
    /// </summary>
    private static SKPath Absorb(
        SKPath rooms, SKPath candidates, Func<List<List<Vec2>>, RegionIndex, double, bool> accept)
    {
        var loops = Contours.Exact(candidates);
        if (loops.Count == 0) return rooms;
        var roomIndex = new RegionIndex(Contours.Exact(rooms));
        var chosen = new List<List<Vec2>>();
        foreach (var piece in Pieces(loops))
        {
            var area = piece.Sum(Geo.SignedArea);
            if (area >= 0.02 && accept(piece, roomIndex, area)) chosen.AddRange(piece);
        }
        if (chosen.Count == 0) return rooms;

        // Os candidatos são pedaços do próprio chão: basta juntar.
        using var gained = Contours.ToPath(chosen);
        return Required(rooms, gained, SKPathOp.Union);
    }

    /// <summary>A fração da borda do pedaço que encosta em sala.</summary>
    private static double RoomShare(List<List<Vec2>> piece, RegionIndex rooms)
    {
        double shared = 0, total = 0;
        foreach (var loop in piece)
        {
            foreach (var (beyond, length) in Border(loop))
            {
                total += length;
                if (rooms.Contains(beyond)) shared += length;
            }
        }
        return total <= 0 ? 0 : shared / total;
    }

    /// <summary>Em quantos trechos separados da borda o pedaço encosta na área dada.</summary>
    private static int Contacts(List<List<Vec2>> piece, RegionIndex area)
    {
        var contacts = 0;
        foreach (var loop in piece)
        {
            // Um trecho é uma sequência de amostras encostadas, de pelo menos 0,1 de comprimento.
            var samples = Border(loop).Select(s => (Touching: area.Contains(s.Beyond), s.Length)).ToList();
            var start = samples.FindIndex(s => !s.Touching);
            if (start < 0)
            {
                if (samples.Count > 0) contacts++;
                continue;
            }
            var run = 0.0;
            for (var k = 1; k <= samples.Count; k++)
            {
                var (touching, length) = samples[(start + k) % samples.Count];
                if (touching)
                {
                    run += length;
                    continue;
                }
                if (run >= 0.1) contacts++;
                run = 0;
            }
        }
        return contacts;
    }

    /// <summary>Pontos logo do lado de fora de um contorno (com o interior do lado Perp), com o trecho de cada um.</summary>
    private static IEnumerable<(Vec2 Beyond, double Length)> Border(List<Vec2> loop)
    {
        for (var i = 0; i < loop.Count; i++)
        {
            Vec2 a = loop[i], b = loop[(i + 1) % loop.Count];
            var length = Vec2.Distance(a, b);
            if (length < 1e-6) continue;
            var outward = -(b - a).Unit.Perp;
            var count = Math.Max(1, (int)(length / 0.05));
            for (var s = 0; s < count; s++)
                yield return (Vec2.Lerp(a, b, (s + 0.5) / count) + outward * 0.05, length / count);
        }
    }

    // ---------- Vãos ----------

    /// <summary>
    /// O que fica entre cada vão e o contorno da sala vira sala, para o piso mudar exatamente embaixo
    /// da porta. Null se não houver nada a mudar.
    /// </summary>
    private static SKPath? SnapRooms(SKPath rooms, SKPath floor, IReadOnlyList<Opening> openings)
    {
        var bands = new List<SKPath>();
        var windows = new List<SKRect>();
        foreach (var opening in openings)
        {
            List<Vec2> band = [opening.Chord.A, .. opening.BoundaryRun, opening.Chord.B];
            if (Math.Abs(Geo.SignedArea(band)) < 0.002) continue; // a corda já é a borda da sala
            bands.Add(Polygon(band.Select(v => v.ToSKPoint()).ToArray(), close: true));
            // Um centésimo a mais ao longo do contorno antigo fecha o fiapo entre ele (com os milésimos do
            // arredondamento) e a faixa.
            bands.Add(Seam(opening.BoundaryRun));
            windows.Add(Inflated(Geo.Bounds(band), 0.1f));
        }
        if (bands.Count == 0) return null;

        using var together = UnionAll(null, bands);
        foreach (var band in bands) band.Dispose();
        using var nearFloor = Local(floor, windows);
        using var onFloor = TryOp(together, nearFloor, SKPathOp.Intersect);
        var snapped = onFloor is null ? null : TryOp(rooms, onFloor, SKPathOp.Union);
        if (snapped is null) Skipped("piso sob os vãos");
        return snapped;
    }

    /// <summary>Uma tira fina ao longo da linha.</summary>
    private static SKPath Seam(IReadOnlyList<Vec2> line)
    {
        using var path = Polygon(line.Select(v => v.ToSKPoint()).ToArray(), close: false);
        using var pen = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 2 * BandSeal };
        return pen.GetFillPath(path) ?? new SKPath();
    }

    /// <summary>As áreas dos corredores riscados à mão, para saber quais vãos ganham porta sozinhos.</summary>
    private sealed class HandCorridors(IReadOnlyList<SketchShape> shapes) : IDisposable
    {
        private readonly List<(SKPath Path, SKRect Bounds)> _outlines = shapes
            // Os corredores de mapas gerados (Exact) já vêm com as portas deles.
            .Where(s => s.Kind == ShapeKind.Corridor && (!s.Exact || s.Brush))
            .Select(s =>
            {
                var path = Outline(s);
                return (path, path.Bounds);
            })
            .ToList();

        public bool Contains(Vec2 point)
        {
            var (x, y) = ((float)point.X, (float)point.Y);
            return _outlines.Any(o => o.Bounds.Contains(x, y) && o.Path.Contains(x, y));
        }

        public void Dispose()
        {
            foreach (var (path, _) in _outlines) path.Dispose();
        }
    }
}
