namespace DungeonPainter.Core;

/// <summary>Um segmento de reta que atravessa uma passagem, com as pontas na linha das paredes.</summary>
public readonly record struct Chord(Vec2 A, Vec2 B)
{
    public double Width => Vec2.Distance(A, B);
    public Vec2 Middle => Vec2.Lerp(A, B, 0.5);

    /// <summary>De A para B, com comprimento 1.</summary>
    public Vec2 Direction => (B - A).Unit;

    /// <summary>A direção de A para B em graus: a rotação de uma porta desenhada deitada.</summary>
    public double AngleDeg => (B - A).AngleDeg;

    /// <summary>Atravessado na corda (o sentido da passagem): <see cref="Direction"/> girado 90 graus.</summary>
    public Vec2 Normal => Direction.Perp;

    public double DistanceTo(Vec2 point) => Geo.DistanceToSegment(point, A, B);
}

/// <summary>Um trecho reto de parede, no contorno do chão.</summary>
/// <param name="Inward">Perpendicular ao trecho, apontando para o chão.</param>
/// <param name="Loop">O contorno a que pertence, como posição em <see cref="FloorMap.Loops"/>.</param>
public readonly record struct WallSegment(Vec2 A, Vec2 B, Vec2 Inward, int Loop)
{
    public double Length => Vec2.Distance(A, B);
    public Vec2 Direction => (B - A).Unit;
    public Vec2 Middle => Vec2.Lerp(A, B, 0.5);
}

/// <summary>Um ponto numa parede.</summary>
/// <param name="Inward">
/// A normal para dentro do chão, suavizada com as paredes vizinhas de direção parecida, para um
/// dente pequeno não entortar o que se encosta nela. A exata está em <c>Walls[Wall].Inward</c>.
/// </param>
/// <param name="Wall">O trecho, como posição em <see cref="FloorMap.Walls"/>.</param>
public readonly record struct WallHit(Vec2 Point, double Distance, Vec2 Inward, int Wall);

/// <summary>Um vão por onde um corredor entra numa sala: o lugar natural de uma porta.</summary>
/// <param name="Chord">
/// De parede a parede. Percorrida de A para B, o corredor fica do lado de <see cref="Chord.Normal"/>.
/// Numa entrada torta ela fica um pouco para dentro do corredor, atravessada nele.
/// </param>
/// <param name="TowardCorridor">Perpendicular à corda, para o lado do corredor (igual a Chord.Normal).</param>
/// <param name="CorridorWidth">A largura do corredor logo depois do vão.</param>
/// <param name="HandDrawn">O corredor foi riscado à mão. Só esses vãos ganham porta sozinhos.</param>
/// <param name="BoundaryRun">
/// O trecho do contorno que a sala tinha ali antes do ajuste do piso, da ponta perto de A até a ponta
/// perto de B. O que fica entre ele e a corda vira piso de sala, para o piso mudar embaixo da porta.
/// </param>
public sealed record Opening(
    Chord Chord, Vec2 TowardCorridor, double CorridorWidth, bool HandDrawn, IReadOnlyList<Vec2> BoundaryRun)
{
    /// <summary>
    /// A distância de um ponto até o vão: a corda, a boca na parede da sala e o que há entre as duas
    /// (zero ali dentro). Numa entrada torta a corda fica para dentro do corredor, longe de um clique
    /// feito na boca.
    /// </summary>
    public double DistanceTo(Vec2 point)
    {
        List<Vec2> area = [Chord.A, .. BoundaryRun, Chord.B];
        if (Geo.PointInPolygon(area, point)) return 0;
        var best = double.MaxValue;
        for (var i = 0; i < area.Count; i++)
            best = Math.Min(best, Geo.DistanceToSegment(point, area[i], area[(i + 1) % area.Count]));
        return best;
    }
}

/// <summary>
/// Perguntas sobre o chão de um desenho: as paredes (contornos exatos e limpos), os vãos entre salas
/// e corredores, linha de visão, a parede mais próxima, a largura de uma passagem. Tudo em células.
/// Uma grade espacial deixa cada pergunta rápida mesmo em mapas 200x200. Depois de pronto, não muda:
/// quando o desenho muda, <see cref="FreeSketch.Map"/> entrega um novo.
/// </summary>
public sealed class FloorMap
{
    private const double SmoothRadius = 0.5;    // paredes parecidas a esta distância entram na normal suavizada
    private const double SmoothSpacing = 0.25;  // a normal suavizada é calculada a cada tanto do trecho
    private const int FanStep = 6;              // graus entre os raios do leque, depois refinado de 1 em 1
    private const double Facing = 0.7;          // as duas paredes precisam olhar de volta para o ponto...
    private const double Opposite = -0.97;      // ...e uma para a outra, quase paralelas (até 14 graus)
    private const double TunnelStep = 0.6;      // onde a passagem é conferida, para os dois lados
    private const double FrameDepth = 0.12;     // um vão curto precisa de parede reta até aqui, nos dois sentidos
    private const double OnBoundary = 1e-4;     // pontos em cima da parede ainda contam como chão

    private static readonly Vec2[] Fan =
        Enumerable.Range(0, 180 / FanStep).Select(i => Vec2.FromAngle(i * FanStep)).ToArray();

    private readonly IReadOnlyList<Vec2>[] _loops;
    private readonly int[] _depths;
    private readonly WallSegment[] _walls;
    private readonly SegmentGrid _grid;
    private readonly RegionIndex _floor;
    private readonly Vec2[]?[] _smooth;
    private IReadOnlyList<IReadOnlyList<Vec2>> _roomLoops = [];
    private RegionIndex _rooms = new([]);

    /// <param name="floorLoops">Contornos do chão (par-ímpar), sem arestas se cruzando.</param>
    /// <param name="roomLoops">Contornos do chão que é sala.</param>
    internal FloorMap(IReadOnlyList<List<Vec2>> floorLoops, IReadOnlyList<List<Vec2>> roomLoops)
    {
        // Em ordem canônica: a numeração das paredes não pode mudar porque o Skia devolveu os mesmos
        // contornos em outra ordem (os empates e as contas parede a parede dependem dela).
        var ordered = Contours.Reordered(Contours.Oriented(floorLoops));
        _loops = [.. ordered];
        _depths = Contours.Depths(ordered);

        var walls = new List<WallSegment>();
        for (var loop = 0; loop < _loops.Length; loop++)
        {
            var points = _loops[loop];
            for (var i = 0; i < points.Count; i++)
            {
                Vec2 a = points[i], b = points[(i + 1) % points.Count];
                if (Vec2.DistanceSquared(a, b) < 1e-12) continue;
                walls.Add(new WallSegment(a, b, (b - a).Unit.Perp, loop)); // o chão fica sempre desse lado
            }
        }
        _walls = [.. walls];
        _grid = new SegmentGrid(_walls.Select(w => w.A).ToArray(), _walls.Select(w => w.B).ToArray());
        _floor = new RegionIndex(_loops);
        _smooth = new Vec2[]?[_walls.Length];
        SetRooms(roomLoops);
    }

    internal void SetRooms(IReadOnlyList<List<Vec2>> roomLoops)
    {
        _roomLoops = [.. Contours.Reordered(Contours.Oriented(roomLoops))];
        _rooms = new RegionIndex(_roomLoops);
    }

    internal void SetOpenings(IReadOnlyList<Opening> openings) => Openings = openings;

    /// <summary>
    /// Os contornos do chão, com os vértices exatos. As bordas de fora giram no sentido horário na
    /// tela e os buracos no anti-horário: o chão fica sempre à direita de quem anda por eles.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<Vec2>> Loops => _loops;

    /// <summary>Os mesmos contornos trecho a trecho, na ordem de cada contorno.</summary>
    public IReadOnlyList<WallSegment> Walls => _walls;

    /// <summary>Os contornos do chão que é sala, orientados como <see cref="Loops"/>.</summary>
    public IReadOnlyList<IReadOnlyList<Vec2>> RoomLoops => _roomLoops;

    /// <summary>Os vãos entre salas e corredores, calculados uma vez só.</summary>
    public IReadOnlyList<Opening> Openings { get; private set; } = [];

    public bool IsFloor(Vec2 point) => _floor.Contains(point.X, point.Y);

    public bool IsRoom(Vec2 point) => _rooms.Contains(point.X, point.Y);

    /// <summary>
    /// A área de chão ligada que tem o ponto, como a posição em <see cref="Loops"/> da borda de fora
    /// dela; -1 na rocha.
    /// </summary>
    public int RegionAt(Vec2 point)
    {
        if (!IsFloor(point)) return -1;
        var region = -1;
        for (var i = 0; i < _loops.Length; i++)
            if (_depths[i] % 2 == 0 && (region < 0 || _depths[i] > _depths[region]) &&
                Geo.PointInPolygon(_loops[i], point))
                region = i;
        return region;
    }

    // ---------- Paredes ----------

    /// <summary>A parede mais próxima, até <paramref name="maxDistance"/>; null se não houver.</summary>
    public WallHit? NearestWall(Vec2 point, double maxDistance = double.PositiveInfinity)
    {
        if (!_grid.Nearest(point, maxDistance, out var wall, out var distance, out var t)) return null;
        return new WallHit(Vec2.Lerp(_walls[wall].A, _walls[wall].B, t), distance, SmoothNormal(wall, t), wall);
    }

    /// <summary>A distância até a parede mais próxima, limitada a <paramref name="max"/>.</summary>
    public double DistanceToWall(Vec2 point, double max = double.PositiveInfinity) =>
        _grid.Nearest(point, max, out _, out var distance, out _) ? distance : max;

    /// <summary>A folga em volta do ponto: a distância até a parede, negativa na rocha.</summary>
    public double Clearance(Vec2 point, double max = double.PositiveInfinity) =>
        IsFloor(point) ? DistanceToWall(point, max) : -DistanceToWall(point, max);

    /// <summary>Os trechos que podem tocar o retângulo, sem repetição.</summary>
    internal void QueryWalls(double left, double top, double right, double bottom, List<int> result) =>
        _grid.Query(left, top, right, bottom, result);

    /// <summary>Os trechos de parede a até <paramref name="radius"/> do ponto, como posições em Walls.</summary>
    public IReadOnlyList<int> WallsNear(Vec2 point, double radius)
    {
        var near = new List<int>();
        _grid.Query(point.X - radius, point.Y - radius, point.X + radius, point.Y + radius, near);
        near.RemoveAll(i => Geo.DistanceToSegment(point, _walls[i].A, _walls[i].B) > radius);
        return near;
    }

    /// <summary>A primeira parede no caminho de um raio; null se não houver até a distância dada.</summary>
    public WallHit? Raycast(Vec2 from, Vec2 direction, double maxDistance)
    {
        var unit = direction.Unit;
        if (unit == default || !_grid.Raycast(from, unit, maxDistance, out var wall, out var distance, out var t))
            return null;
        return new WallHit(from + unit * distance, distance, SmoothNormal(wall, t), wall);
    }

    /// <summary>Se o segmento fica todo sobre o chão, sem atravessar parede.</summary>
    public bool Visible(Vec2 a, Vec2 b)
    {
        var delta = b - a;
        var length = delta.Length;
        if (length < 1e-9) return OnFloor(a);

        // Entre um toque numa parede e o seguinte, o meio do caminho precisa ser chão.
        var cuts = new List<double> { 0, 1 };
        var near = new List<int>();
        var steps = (int)Math.Ceiling(length / 4);
        for (var step = 0; step < steps; step++)
        {
            Vec2 from = a + delta * ((double)step / steps), to = a + delta * ((double)(step + 1) / steps);
            _grid.Query(
                Math.Min(from.X, to.X) - OnBoundary, Math.Min(from.Y, to.Y) - OnBoundary,
                Math.Max(from.X, to.X) + OnBoundary, Math.Max(from.Y, to.Y) + OnBoundary, near);
            foreach (var i in near)
            {
                if (Geo.TryIntersect(a, b, _walls[i].A, _walls[i].B, out var t, out _))
                    cuts.Add(Math.Clamp(t, 0, 1));
                // Passando raspando numa quina, o cruzamento não aparece: a quina também corta o caminho.
                var (corner, along) = Geo.ClosestOnSegment(_walls[i].A, a, b);
                if (Vec2.Distance(corner, _walls[i].A) <= OnBoundary) cuts.Add(along);
            }
        }
        cuts.Sort();

        for (var i = 1; i < cuts.Count; i++)
        {
            if ((cuts[i] - cuts[i - 1]) * length < 1e-6) continue;
            if (!OnFloor(a + delta * ((cuts[i - 1] + cuts[i]) / 2))) return false;
        }
        return true;
    }

    private bool OnFloor(Vec2 point) => IsFloor(point) || _grid.Nearest(point, OnBoundary, out _, out _, out _);

    /// <summary>Média das normais das paredes próximas de direção parecida, pesada pelo comprimento.</summary>
    private Vec2 SmoothNormal(int wall, double t)
    {
        var samples = _smooth[wall] ??= SmoothNormals(wall);
        return samples[Math.Clamp((int)(t * samples.Length), 0, samples.Length - 1)];
    }

    private Vec2[] SmoothNormals(int wall)
    {
        var segment = _walls[wall];
        var samples = new Vec2[Math.Max(1, (int)Math.Ceiling(segment.Length / SmoothSpacing))];
        var near = new List<int>();
        for (var k = 0; k < samples.Length; k++)
        {
            var at = Vec2.Lerp(segment.A, segment.B, (k + 0.5) / samples.Length);
            _grid.Query(
                at.X - SmoothRadius, at.Y - SmoothRadius, at.X + SmoothRadius, at.Y + SmoothRadius, near);
            var sum = Vec2.Zero;
            foreach (var i in near)
            {
                var other = _walls[i];
                if (other.Inward.Dot(segment.Inward) < 0.5 ||
                    !DiscSpan(other.A, other.B, at, SmoothRadius, out var from, out var to)) continue;
                sum += other.Inward * ((to - from) * other.Length);
            }
            samples[k] = sum.Length < 1e-9 ? segment.Inward : sum.Unit;
        }
        return samples;
    }

    /// <summary>O pedaço do segmento (de t0 a t1) que fica dentro do círculo.</summary>
    private static bool DiscSpan(Vec2 a, Vec2 b, Vec2 center, double radius, out double t0, out double t1)
    {
        Vec2 d = b - a, f = a - center;
        double qa = d.LengthSquared, qb = 2 * f.Dot(d), qc = f.LengthSquared - radius * radius;
        var discriminant = qb * qb - 4 * qa * qc;
        t0 = t1 = 0;
        if (qa < 1e-18 || discriminant <= 0) return false;
        var root = Math.Sqrt(discriminant);
        t0 = Math.Max(0, (-qb - root) / (2 * qa));
        t1 = Math.Min(1, (-qb + root) / (2 * qa));
        return t1 > t0;
    }

    /// <summary>
    /// A direção dominante das paredes em volta do ponto, em graus e módulo 90 (de -45, exclusive,
    /// a 45): o "eixo da sala", para alinhar objetos. Pesa o comprimento e a proximidade de cada
    /// trecho. Zero se não houver parede por perto.
    /// </summary>
    public double Alignment(Vec2 point, double radius = 2.5)
    {
        var near = new List<int>();
        _grid.Query(point.X - radius, point.Y - radius, point.X + radius, point.Y + radius, near);
        double x = 0, y = 0, total = 0;
        foreach (var i in near)
        {
            var wall = _walls[i];
            if (!DiscSpan(wall.A, wall.B, point, radius, out var from, out var to)) continue;
            Vec2 a = Vec2.Lerp(wall.A, wall.B, from), b = Vec2.Lerp(wall.A, wall.B, to);
            var distance = Geo.DistanceToSegment(point, a, b);
            var weight = Vec2.Distance(a, b) / (1 + distance * distance);
            // Multiplicar o ângulo por 4 faz direções que diferem de 90 graus somarem juntas.
            var angle = 4 * wall.Direction.AngleDeg * (Math.PI / 180);
            x += weight * Math.Cos(angle);
            y += weight * Math.Sin(angle);
            total += weight;
        }
        if (total < 1e-9) return 0;

        // Direções misturadas (uma parede redonda): vale a tangente da mais próxima.
        if (Math.Sqrt(x * x + y * y) < 0.35 * total)
            return NearestWall(point, radius) is { } hit ? Quarter(hit.Inward.AngleDeg) : 0;
        return Quarter(Math.Atan2(y, x) * (180 / Math.PI) / 4);

        static double Quarter(double degrees)
        {
            var angle = Math.IEEERemainder(degrees, 90);
            return angle <= -45 + 1e-9 ? angle + 90 : angle;
        }
    }

    // ---------- Passagens ----------

    /// <summary>
    /// A largura da passagem que passa pelo ponto: a corda mais curta entre duas paredes de frente uma
    /// para a outra, que continua parecida um pouco adiante (ou é um vão com batentes retos). Null num
    /// canto de sala, em sala aberta ou numa passagem mais larga que <paramref name="maxWidth"/>.
    /// </summary>
    public Chord? CrossSection(Vec2 point, double maxWidth = 6)
    {
        if (!IsFloor(point) || NarrowestChord(point, maxWidth) is not { } chord) return null;

        // Um vão de verdade é um "túnel": para pelo menos um lado a largura se mantém, e para nenhum
        // lado ela se fecha (a cunha de um canto).
        var steady = false;
        for (var side = -1; side <= 1; side += 2)
        {
            var q = chord.Middle + chord.Normal * (side * TunnelStep);
            if (!IsFloor(q) || ChordNear(q, chord, maxWidth) is not { } near) continue; // fundo de corredor
            if (near.Width < 0.6 * chord.Width) return null;

            var alignment = near.Direction.Dot(chord.Direction);
            var (a, b) = alignment > 0 ? (near.A, near.B) : (near.B, near.A);
            // Num túnel as DUAS pontas andam junto; num leque preso a uma quina, uma fica parada.
            if (Math.Abs(alignment) > 0.9 && Vec2.Distance(a, chord.A) > 0.3 && Vec2.Distance(b, chord.B) > 0.3 &&
                Math.Abs(near.Width / chord.Width - 1) < 0.2)
                steady = true;
        }
        return steady || IsDoorframe(chord) ? chord : null;
    }

    /// <summary>Um vão curto, como numa parede grossa: das duas pontas a parede segue reta pela passagem.</summary>
    private bool IsDoorframe(Chord chord)
    {
        var axis = chord.Normal;
        var near = new List<int>();
        foreach (var end in (ReadOnlySpan<Vec2>)[chord.A, chord.B])
        {
            foreach (var depth in (ReadOnlySpan<double>)[-FrameDepth, FrameDepth])
            {
                var probe = end + axis * depth;
                _grid.Query(probe.X - 0.04, probe.Y - 0.04, probe.X + 0.04, probe.Y + 0.04, near);
                if (!near.Any(i => Math.Abs(_walls[i].Direction.Dot(axis)) > 0.97 &&
                                   Geo.DistanceToSegment(probe, _walls[i].A, _walls[i].B) < 0.04))
                    return false;
            }
        }
        return true;
    }

    /// <summary>A corda mais estreita perto de outra: num corredor reto, a paralela já responde.</summary>
    private Chord? ChordNear(Vec2 point, Chord reference, double maxWidth)
    {
        var best = Math.Min(maxWidth, 1.05 * reference.Width) + 1e-9;
        Chord? parallel = null;
        if (TryChord(point, reference.Direction, maxWidth, ref best, ref parallel) &&
            parallel!.Value.Width > 0.95 * reference.Width)
            return parallel;
        return NarrowestChord(point, maxWidth);
    }

    private Chord? NarrowestChord(Vec2 point, double maxWidth)
    {
        var best = maxWidth + 1e-9;
        Chord? chord = null;
        var angle = 0;
        for (var i = 0; i < Fan.Length; i++)
            if (TryChord(point, Fan[i], maxWidth, ref best, ref chord)) angle = i * FanStep;
        if (chord is null) return null;

        var coarse = angle;
        for (var offset = 1 - FanStep; offset < FanStep; offset++)
            if (offset != 0) TryChord(point, Vec2.FromAngle(coarse + offset), maxWidth, ref best, ref chord);
        return chord;
    }

    private bool TryChord(Vec2 point, Vec2 u, double maxWidth, ref double best, ref Chord? chord)
    {
        var limit = Math.Min(best, maxWidth);
        if (!_grid.Raycast(point, u, limit, out var first, out var d1, out var t1) ||
            !_grid.Raycast(point, -u, limit - d1, out var second, out var d2, out var t2)) return false;
        var width = d1 + d2;
        if (width >= best || width > maxWidth || width < 1e-6) return false;

        // As duas paredes olham uma para a outra: um canto de sala não passa.
        Vec2 n1 = SmoothNormal(first, t1), n2 = SmoothNormal(second, t2);
        if (n1.Dot(-u) < Facing || n2.Dot(u) < Facing || n1.Dot(n2) > Opposite) return false;
        best = width;
        chord = new Chord(point + u * d1, point - u * d2);
        return true;
    }

    /// <summary>
    /// A melhor passagem perto de um clique: estreita, e com o clique perto dela. É onde uma porta
    /// posta à mão se encaixa. Null se não houver passagem até <paramref name="radius"/>.
    /// </summary>
    public Chord? SnapPassage(Vec2 click, double radius = 1.25, double maxWidth = 6)
    {
        const double step = 0.25;
        var reach = (int)Math.Floor(radius / step + 1e-9);
        var offsets =
            from y in Enumerable.Range(-reach, 2 * reach + 1)
            from x in Enumerable.Range(-reach, 2 * reach + 1)
            let offset = new Vec2(x * step, y * step)
            where offset.Length <= radius + 1e-9
            orderby offset.LengthSquared, y, x
            select offset;

        var onFloor = IsFloor(click);
        Chord? best = null;
        var bestScore = double.PositiveInfinity;
        foreach (var offset in offsets)
        {
            var p = click + offset;
            if (!IsFloor(p)) continue;
            // Toda corda por p mede pelo menos o dobro da distância até a parede: nem adianta tentar.
            if (2 * DistanceToWall(p, maxWidth) >= bestScore) continue;
            if (onFloor && !Visible(click, p)) continue; // do outro lado da rocha é outra passagem
            if (CrossSection(p, maxWidth) is not { } section) continue;

            var offAxis = Math.Abs((click - section.Middle).Dot(section.Normal));
            var score = section.Width + 0.8 * offAxis + 0.4 * Vec2.Distance(click, section.Middle);
            if (score >= bestScore) continue;
            best = section;
            bestScore = score;
        }
        return best;
    }

    // ---------- Cabe aqui? ----------

    /// <summary>Se um retângulo girado, com a margem dada em volta, fica inteiro sobre o chão.</summary>
    public bool RectOnFloor(Vec2 center, double width, double height, double angleDeg, double margin = 0)
    {
        double halfWidth = width / 2 + margin, halfHeight = height / 2 + margin;
        var along = Vec2.FromAngle(angleDeg);
        var across = along.Perp;
        if (!OnFloor(center)) return false;
        foreach (var (u, v) in (ReadOnlySpan<(int, int)>)[(-1, -1), (1, -1), (1, 1), (-1, 1)])
            if (!OnFloor(center + along * (u * halfWidth) + across * (v * halfHeight))) return false;

        // Nenhuma parede entra no retângulo (nem uma pilastra de rocha no meio dele).
        var reach = Math.Sqrt(halfWidth * halfWidth + halfHeight * halfHeight);
        var near = new List<int>();
        _grid.Query(center.X - reach, center.Y - reach, center.X + reach, center.Y + reach, near);
        foreach (var i in near)
        {
            Vec2 a = _walls[i].A - center, b = _walls[i].B - center;
            if (CrossesBox(
                    new Vec2(a.Dot(along), a.Dot(across)), new Vec2(b.Dot(along), b.Dot(across)),
                    halfWidth - 1e-6, halfHeight - 1e-6))
                return false;
        }
        return true;
    }

    /// <summary>Se um círculo fica inteiro sobre o chão.</summary>
    public bool DiscOnFloor(Vec2 center, double radius) =>
        IsFloor(center) && DistanceToWall(center, radius) >= radius - 1e-9;

    private static bool CrossesBox(Vec2 a, Vec2 b, double halfWidth, double halfHeight)
    {
        if (halfWidth <= 0 || halfHeight <= 0) return false;
        double t0 = 0, t1 = 1;
        var d = b - a;
        return Cut(-d.X, a.X + halfWidth) && Cut(d.X, halfWidth - a.X) &&
               Cut(-d.Y, a.Y + halfHeight) && Cut(d.Y, halfHeight - a.Y) && t0 < t1;

        bool Cut(double p, double q)
        {
            if (Math.Abs(p) < 1e-15) return q > 0;
            var r = q / p;
            if (p < 0) t0 = Math.Max(t0, r);
            else t1 = Math.Min(t1, r);
            return t0 <= t1;
        }
    }

    /// <summary>
    /// O ponto mais próximo com a folga pedida até a parede, andando no máximo
    /// <paramref name="maxMove"/>: para puxar de volta o que ficou na rocha ou em cima da parede.
    /// Null se não houver lugar assim por perto.
    /// </summary>
    public Vec2? MoveOntoFloor(Vec2 point, double clearance, double maxMove)
    {
        bool Fits(Vec2 q) => IsFloor(q) && DistanceToWall(q, clearance) >= clearance - 1e-6;
        if (Fits(point)) return point;

        // Primeiro tenta sair reto pela normal da parede; num canto, procura em anéis.
        if (NearestWall(point, maxMove + clearance + 0.5) is { } hit)
        {
            var pushed = hit.Point + hit.Inward * (clearance + 0.001);
            if (Vec2.Distance(point, pushed) <= maxMove && Fits(pushed)) return pushed;
        }
        for (var k = 1; k * 0.05 <= maxMove + 1e-9; k++)
        {
            var radius = k * 0.05;
            var count = Math.Max(16, (int)Math.Ceiling(2 * Math.PI * radius / 0.1));
            for (var i = 0; i < count; i++)
            {
                var candidate = point + Vec2.FromAngle(360.0 * i / count) * radius;
                if (Fits(candidate)) return candidate;
            }
        }
        return null;
    }
}
