namespace DungeonPainter.Core;

/// <summary>Uma parede perto de um ponto, com a normal acertada pelo eixo da sala.</summary>
/// <param name="Normal">Para dentro do chão, comprimento 1.</param>
internal readonly record struct FixtureWall(Vec2 Point, Vec2 Normal, double Distance, int Wall)
{
    /// <summary>Quão longe o ponto está da linha da parede, para o lado do chão (negativo na rocha).</summary>
    public double Depth(Vec2 at) => (at - Point).Dot(Normal);

    /// <summary>O ponto levado pela normal até ficar a <paramref name="depth"/> da linha da parede.</summary>
    public Vec2 At(Vec2 from, double depth) => from + Normal * (depth - Depth(from));
}

/// <summary>A passagem em que um ponto está: a corda de parede a parede e o eixo ao longo dela.</summary>
internal readonly record struct FixtureCorridor(Chord Chord, Vec2 Axis)
{
    public double Width => Chord.Width;

    /// <summary>Quanto o ponto está fora do meio, ao longo da corda (positivo do lado de B).</summary>
    public double Offset(Vec2 at) => (at - Chord.Middle).Dot(Chord.Direction);

    /// <summary>O ponto levado para o meio da passagem, sem andar ao longo dela.</summary>
    public Vec2 Centred(Vec2 at) => at - Chord.Direction * Offset(at);
}

/// <summary>Algo que uma peça sólida não pode cobrir além de <paramref name="Allowed"/> do menor.</summary>
internal readonly record struct Obstacle(OrientedBox Box, double Allowed);

/// <summary>
/// Um pedaço da silhueta de uma peça (no referencial dela, antes de girar) e a folga que ele precisa
/// ter até o contorno do chão.
/// </summary>
internal readonly record struct FitPart(Vec2 Offset, double Width, double Height, double Margin)
{
    public OrientedBox At(Vec2 center, double angleDeg) =>
        new(center + Offset.Rotate(angleDeg), Width, Height, angleDeg);
}

/// <summary>Uma grade simples para achar o que está perto, em ordem de chegada.</summary>
internal sealed class FixtureGrid<T>
{
    private const double Cell = 2;
    private readonly List<(T Item, double Left, double Top, double Right, double Bottom)> _items = [];
    private readonly Dictionary<(int, int), List<int>> _cells = [];
    private readonly List<int> _found = [];

    public void Add(T item, Vec2 a, Vec2 b, double pad = 0)
    {
        double left = Math.Min(a.X, b.X) - pad, right = Math.Max(a.X, b.X) + pad;
        double top = Math.Min(a.Y, b.Y) - pad, bottom = Math.Max(a.Y, b.Y) + pad;
        _items.Add((item, left, top, right, bottom));
        foreach (var key in Keys(left, top, right, bottom))
        {
            if (!_cells.TryGetValue(key, out var cell)) _cells[key] = cell = [];
            cell.Add(_items.Count - 1);
        }
    }

    /// <summary>Os itens cujo retângulo chega a até <paramref name="radius"/> do ponto.</summary>
    public List<T> Near(Vec2 at, double radius)
    {
        if (_items.Count == 0) return [];
        _found.Clear();
        double left = at.X - radius, right = at.X + radius, top = at.Y - radius, bottom = at.Y + radius;
        for (var x = Index(left); x <= Index(right); x++)
            for (var y = Index(top); y <= Index(bottom); y++)
                if (_cells.TryGetValue((x, y), out var cell))
                    foreach (var i in cell)
                    {
                        var e = _items[i];
                        if (e.Right >= left && e.Left <= right && e.Bottom >= top && e.Top <= bottom) _found.Add(i);
                    }
        _found.Sort();
        var result = new List<T>(_found.Count);
        for (var i = 0; i < _found.Count; i++)
            if (i == 0 || _found[i] != _found[i - 1]) result.Add(_items[_found[i]].Item);
        return result;
    }

    private static int Index(double value) => (int)Math.Floor(value / Cell);

    private static IEnumerable<(int, int)> Keys(double left, double top, double right, double bottom)
    {
        for (var x = Index(left); x <= Index(right); x++)
            for (var y = Index(top); y <= Index(bottom); y++)
                yield return (x, y);
    }
}

/// <summary>
/// O que as peças orientadas enxergam num passo: o chão, as portas e vãos, as cercas, as peças já
/// postas e a procura de um lugar onde uma peça caiba perto de onde foi pintada. Montado no começo de
/// cada passo, para as perguntas serem rápidas mesmo num mapa enorme.
/// </summary>
internal sealed class FixtureWorld
{
    /// <summary>Quanto duas peças sólidas podem se sobrepor, em relação à menor.</summary>
    public const double SolidOverlap = 0.15;

    private readonly FixtureGrid<Chord> _doorways = new();
    private readonly FixtureGrid<(Vec2 A, Vec2 B)> _fences = new();
    private readonly FixtureGrid<(Vec2 A, Vec2 B)> _barriers = new(); // portas de verdade e cercas
    private readonly FixtureGrid<Vec2> _targets = new();
    private readonly FixtureGrid<OrientedBox> _solids = new();
    private readonly FixtureGrid<OrientedBox> _stairs = new();
    private readonly FixtureGrid<OrientedBox> _pits = new();
    private readonly FixtureGrid<(Vec2 Anchor, OrientedBox Box)> _chests = new();
    private readonly Dictionary<Vec2, FixtureCorridor?> _corridors = [];
    private readonly Dictionary<(int, int, bool), double> _axes = [];

    /// <param name="doorways">As passagens que ficam livres: portas e, antes delas, também os vãos.</param>
    /// <param name="doors">Só as portas, que ninguém atravessa ao se ajeitar.</param>
    private FixtureWorld(PlacementContext context, IEnumerable<Chord> doorways, IEnumerable<Chord> doors)
    {
        Context = context;
        foreach (var door in doors) _barriers.Add((door.A, door.B), door.A, door.B);
        foreach (var chord in doorways)
        {
            _doorways.Add(chord, chord.A, chord.B);
            _targets.Add(chord.Middle, chord.Middle, chord.Middle);
        }
        foreach (var opening in context.Map.Openings)
            _targets.Add(opening.Chord.Middle, opening.Chord.Middle, opening.Chord.Middle);
        foreach (var (a, b) in context.FenceSegments) AddFence(a, b);
        foreach (var box in context.Solids) _solids.Add(box, box.Center, box.Center, FixtureMath.Radius(box));
        foreach (var piece in context.Pieces)
        {
            switch (piece)
            {
                case StairsPiece stairs:
                {
                    var box = new OrientedBox(stairs.Center, stairs.Width, stairs.Height, stairs.AngleDeg);
                    _stairs.Add(box, box.Center, box.Center, FixtureMath.Radius(box));
                    break;
                }

                case PitPiece pit:
                    foreach (var box in pit.Footprint())
                        _pits.Add(box, box.Center, box.Center, FixtureMath.Radius(box));
                    break;

                case TreasurePiece treasure:
                    foreach (var chest in treasure.Chests)
                    {
                        var box = new OrientedBox(chest.Center, chest.Width, chest.Depth, chest.AngleDeg);
                        foreach (var source in treasure.Sources)
                            _chests.Add((new Vec2(source.X, source.Y), box), box.Center, box.Center,
                                FixtureMath.Radius(box));
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// Antes das portas: as passagens que valem são os vãos do desenho e onde as portas postas à mão
    /// vão ficar (só as de perto dos pontos dados).
    /// </summary>
    public static FixtureWorld BeforeDoors(PlacementContext context, IReadOnlyList<Vec2> around)
    {
        var chords = new List<Chord>();
        DoorSnapper? snapper = null;
        var fences = DoorFence.Of(context);
        foreach (var item in context.Items)
        {
            if (item.Type != Tile.Door) continue;
            var at = new Vec2(item.X, item.Y);
            if (!around.Any(p => Vec2.Distance(p, at) < 3.5)) continue;
            // A mesma conta do passo das portas, para a escada sair do lugar onde a porta vai mesmo ficar.
            var fit = fences.Apply((snapper ??= new DoorSnapper(context.Map)).Fit(item), at);
            if (fit.Place != DoorPlace.Rock) chords.Add(fit.Chord);
        }
        var doors = chords.ToList();
        chords.AddRange(context.Map.Openings
            .Where(o => around.Any(p => o.DistanceTo(p) < 3.5))
            .Select(o => o.Chord));
        var world = new FixtureWorld(context, chords, doors);
        foreach (var (a, b) in PaintedFences(context, around)) world.AddFence(a, b);
        return world;
    }

    /// <summary>
    /// As cercas que o passo delas ainda vai montar, perto dos pontos dados: um trecho entre cada duas
    /// barras vizinhas à vista uma da outra.
    /// </summary>
    private static IEnumerable<(Vec2 A, Vec2 B)> PaintedFences(PlacementContext context, IReadOnlyList<Vec2> around)
    {
        var bars = context.Traps
            .Where(t => t.Behavior is TrapBehavior.Fence or TrapBehavior.Grate or TrapBehavior.Barricade &&
                        around.Any(p => Vec2.Distance(p, t.At) < 4))
            .Select(t => t.At)
            .ToList();
        for (var i = 0; i < bars.Count; i++)
            for (var j = i + 1; j < bars.Count; j++)
                if (Vec2.Distance(bars[i], bars[j]) <= 1.5 && context.Map.Visible(bars[i], bars[j]))
                    yield return (bars[i], bars[j]);
    }

    private void AddFence(Vec2 a, Vec2 b)
    {
        _fences.Add((a, b), a, b, 0.2);
        _barriers.Add((a, b), a, b);
    }

    /// <summary>Depois das portas: valem as portas já arrumadas.</summary>
    public static FixtureWorld AfterDoors(PlacementContext context)
    {
        var doors = context.Doors.Select(d => d.Chord).ToList();
        return new FixtureWorld(context, doors, doors);
    }

    public PlacementContext Context { get; }
    public FloorMap Map => Context.Map;

    /// <summary>Metade da espessura da parede.</summary>
    public double W => Context.WallHalf;

    // ---------- O que já está posto ----------

    /// <summary>Registra uma peça sólida, para as próximas desviarem dela.</summary>
    public void Block(OrientedBox box, bool low = false)
    {
        Context.Block(box, low);
        _solids.Add(box, box.Center, box.Center, FixtureMath.Radius(box));
    }

    /// <summary>Uma escada posta neste passo, para a próxima sair de cima dela.</summary>
    public void AddStairs(OrientedBox box) => _stairs.Add(box, box.Center, box.Center, FixtureMath.Radius(box));

    public List<OrientedBox> StairsNear(Vec2 at, double radius) => _stairs.Near(at, radius);
    public List<OrientedBox> PitsNear(Vec2 at, double radius) => _pits.Near(at, radius);
    public List<OrientedBox> SolidsNear(Vec2 at, double radius) => _solids.Near(at, radius);

    /// <summary>As pegadas dos baús, com o ponto em que cada baú foi pintado.</summary>
    public List<(Vec2 Anchor, OrientedBox Box)> ChestsNear(Vec2 at, double radius) => _chests.Near(at, radius);

    public IEnumerable<Chord> DoorwaysNear(Vec2 at, double radius) => _doorways.Near(at, radius);

    /// <summary>A faixa que cada porta ou vão deixa livre, com <paramref name="depth"/> de fundo.</summary>
    public IEnumerable<OrientedBox> DoorZones(Vec2 at, double radius, double depth) =>
        _doorways.Near(at, radius).Select(c => new OrientedBox(c.Middle, c.Width, depth, c.AngleDeg));

    /// <summary>As cercas como faixas finas.</summary>
    public IEnumerable<OrientedBox> FenceBoxes(Vec2 at, double radius) =>
        _fences.Near(at, radius).Select(s =>
            new OrientedBox(Vec2.Lerp(s.A, s.B, 0.5), Vec2.Distance(s.A, s.B), 0.24, (s.B - s.A).AngleDeg));

    // ---------- Medidas ----------

    /// <summary>
    /// O eixo das paredes em volta, entre -45 e 45 graus. No meio de uma sala grande o alcance cresce
    /// até as paredes: sem isso o eixo viraria o da imagem, e a peça ficaria torta numa sala girada.
    /// </summary>
    public double Axis(Vec2 at)
    {
        // Medido no ponto arredondado a 0,5 e guardado: perguntas vizinhas dão a mesma resposta.
        var key = ((int)Math.Round(at.X * 2), (int)Math.Round(at.Y * 2), false);
        if (_axes.TryGetValue(key, out var axis)) return axis;
        var sample = new Vec2(key.Item1 / 2.0, key.Item2 / 2.0);
        axis = RoomAxis(sample, Math.Max(4, Map.DistanceToWall(sample, 12) + 2));
        _axes[key] = axis;
        return axis;
    }

    /// <summary>
    /// Como <see cref="FloorMap.Alignment"/>, mas sem direção dominante (uma sala redonda) vale a
    /// parede mais próxima só se estiver perto (até 3); no meio dela, o eixo 0.
    /// </summary>
    private double RoomAxis(Vec2 at, double radius)
    {
        double x = 0, y = 0, total = 0;
        foreach (var i in Map.WallsNear(at, radius))
        {
            var wall = Map.Walls[i];
            var distance = Geo.DistanceToSegment(at, wall.A, wall.B);
            var weight = Math.Min(wall.Length, 2 * radius) / (1 + distance * distance);
            var angle = 4 * wall.Direction.AngleDeg * (Math.PI / 180);
            x += weight * Math.Cos(angle);
            y += weight * Math.Sin(angle);
            total += weight;
        }
        if (total < 1e-9) return 0;
        if (Math.Sqrt(x * x + y * y) >= 0.35 * total)
            return FixtureMath.Quarter(Math.Atan2(y, x) * (180 / Math.PI) / 4);
        return Map.NearestWall(at, 3) is { } near ? FixtureMath.Quarter(near.Inward.AngleDeg) : 0;
    }

    /// <summary>Como <see cref="Axis"/> num ponto em cima de uma parede (o alcance de 4 basta).</summary>
    private double WallAxis(Vec2 onWall)
    {
        var key = ((int)Math.Round(onWall.X * 2), (int)Math.Round(onWall.Y * 2), true);
        if (!_axes.TryGetValue(key, out var axis))
            _axes[key] = axis = Map.Alignment(new Vec2(key.Item1 / 2.0, key.Item2 / 2.0), 4);
        return axis;
    }

    // ---------- Quando não cabe ----------

    /// <summary>
    /// Quando nada cabe: o desejado, sem passar do quanto a peça pode andar, um pouco afastado da
    /// parede se der (senão ela some metade dentro dela) e puxado da rocha no máximo 0,5 (o que ainda
    /// sobrar para fora é recortado no chão).
    /// </summary>
    public Vec2 Fallback(Vec2 desired, Vec2 anchor, double budget)
    {
        var offset = desired - anchor;
        var point = offset.Length <= budget ? desired : anchor + offset.Unit * budget;
        var onFloor = Map.IsFloor(anchor);
        var limit = onFloor ? budget : Math.Min(budget, 0.5);
        var barriers = BarriersAround(anchor, budget + 0.5);
        foreach (var clearance in (ReadOnlySpan<double>)[0.25, 0.15])
            if (Map.MoveOntoFloor(point, clearance, 0.5) is { } inside &&
                Vec2.Distance(inside, anchor) <= limit + 1e-6 && (!onFloor || Map.Visible(anchor, inside)) &&
                !Crosses(barriers, anchor, inside))
                return inside;
        if (Map.IsFloor(point) && !Crosses(barriers, anchor, point)) return point;
        var pushed = OnFloor(anchor, 0.5);
        return Vec2.Distance(pushed, anchor) <= budget ? pushed : point;
    }

    /// <summary>
    /// As portas e cercas que uma peça pintada ali não pode atravessar ao se ajeitar. Quem foi pintado
    /// em cima de uma delas pode ir para qualquer um dos lados.
    /// </summary>
    private List<(Vec2 A, Vec2 B)> BarriersAround(Vec2 anchor, double reach) => _barriers.Near(anchor, reach)
        .Where(s => Geo.DistanceToSegment(anchor, s.A, s.B) > 0.15)
        .ToList();

    private static bool Crosses(List<(Vec2 A, Vec2 B)> barriers, Vec2 from, Vec2 to)
    {
        foreach (var (a, b) in barriers)
            if (Geo.SegmentsCross(from, to, a, b)) return true;
        return false;
    }

    /// <summary>Se ir do ponto pintado até ali atravessa uma porta ou uma cerca.</summary>
    public bool CrossesBarrier(Vec2 anchor, Vec2 to) =>
        Crosses(BarriersAround(anchor, Vec2.Distance(anchor, to) + 0.5), anchor, to);

    /// <summary>Se dois pontos podem ser do mesmo grupo: chão o caminho todo, sem porta nem cerca.</summary>
    public bool Linked(Vec2 a, Vec2 b)
    {
        if (!Map.Visible(OnFloor(a, 0.5), OnFloor(b, 0.5))) return false;
        var middle = Vec2.Lerp(a, b, 0.5);
        var reach = Vec2.Distance(a, b) / 2 + 0.5;
        return !_doorways.Near(middle, reach).Any(d => Geo.SegmentsCross(a, b, d.A, d.B)) &&
               !_fences.Near(middle, reach).Any(f => Geo.SegmentsCross(a, b, f.A, f.B));
    }

    /// <summary>O ponto no chão: o próprio, ou puxado da rocha até <paramref name="maxMove"/>.</summary>
    public Vec2 OnFloor(Vec2 at, double maxMove = 0.5) =>
        Map.IsFloor(at) ? at : Map.MoveOntoFloor(at, 0.02, maxMove) ?? at;

    /// <summary>A parede mais próxima, até a distância, com a normal grudada no eixo da sala.</summary>
    public FixtureWall? Wall(Vec2 at, double reach)
    {
        if (Map.NearestWall(at, reach) is not { } hit) return null;
        var angle = FixtureMath.Snap(hit.Inward.AngleDeg, WallAxis(hit.Point), 12);
        return new FixtureWall(hit.Point, Vec2.FromAngle(angle), hit.Distance, hit.Wall);
    }

    /// <summary>
    /// Se há mesmo parede atrás de uma peça encostada. O ponto de parede mais próximo pode ser a ponta
    /// de um trecho (uma quina de fora): a linha dele segue pelo chão aberto, onde nada se prende.
    /// </summary>
    /// <param name="reach">Do centro até a linha da parede, com a folga.</param>
    /// <param name="halfWidth">Quanto a peça se estende para cada lado, ao longo da parede.</param>
    public bool Backed(Vec2 center, Vec2 normal, double reach, double halfWidth)
    {
        foreach (var side in (ReadOnlySpan<double>)[0, -1, 1])
        {
            var from = center + normal.Perp * (side * halfWidth);
            if (Map.IsFloor(from) && Map.Raycast(from, -normal, reach) is null) return false;
        }
        return true;
    }

    /// <summary>Duas paredes que formam um canto aberto para o ponto, a mais próxima primeiro.</summary>
    public (FixtureWall First, FixtureWall Second)? Corner(Vec2 at, double reach)
    {
        if (Wall(at, reach) is not { } first) return null;
        FixtureWall? second = null;
        var nearest = reach + 1e-9;
        foreach (var i in Map.WallsNear(at, reach))
        {
            var segment = Map.Walls[i];
            var turn = Math.Abs(FixtureMath.Diff(segment.Inward.AngleDeg, first.Normal.AngleDeg));
            if (turn is < 60 or > 135) continue;
            if ((at - segment.A).Dot(segment.Inward) <= 0) continue; // o canto tem de olhar para o ponto
            var (point, _) = Geo.ClosestOnSegment(at, segment.A, segment.B);
            var distance = Vec2.Distance(at, point);
            if (distance >= nearest || segment.Length < 0.4) continue;
            nearest = distance;
            var angle = FixtureMath.Snap(segment.Inward.AngleDeg, WallAxis(point), 12);
            second = new FixtureWall(point, Vec2.FromAngle(angle), distance, i);
        }
        return second is { } other ? (first, other) : null;
    }

    /// <summary>Quanto de parede segue de um ponto dela na direção dada (até 8).</summary>
    public double WallRun(FixtureWall wall, Vec2 along)
    {
        var start = wall.Point + wall.Normal * 0.3;
        var free = Map.Raycast(start, along, 8)?.Distance ?? 8;
        for (var d = 0.5; d < free; d += 0.5)
            if (Map.DistanceToWall(start + along * d, 0.45) >= 0.45 - 1e-9) return d; // a parede se afastou
        return free;
    }

    /// <summary>A passagem de até <paramref name="maxWidth"/> em que o ponto está; null fora de corredor.</summary>
    public FixtureCorridor? Corridor(Vec2 at, double maxWidth)
    {
        if (!_corridors.TryGetValue(at, out var found)) _corridors[at] = found = FindCorridor(at);
        return found is { } corridor && corridor.Width <= maxWidth + 1e-9 ? corridor : null;
    }

    private const double WidestCorridor = 3.6;

    private FixtureCorridor? FindCorridor(Vec2 at)
    {
        // Uma corda de até 3,6 pelo ponto tem uma ponta a no máximo 1,8 dele: no meio de uma sala nem
        // vale procurar (a procura é cara, com dezenas de raios).
        if (Map.DistanceToWall(at, WidestCorridor / 2 + 0.05) > WidestCorridor / 2 + 0.01) return null;
        if (Map.CrossSection(at, WidestCorridor) is not { } chord) return null;

        // Já no eixo da sala (até 3 graus): é um corredor reto, não precisa de mais medidas.
        var axis = Axis(at);
        if (Math.Abs(FixtureMath.Diff(chord.Normal.AngleDeg, axis, 90)) <= 3)
            return new FixtureCorridor(chord, Vec2.FromAngle(FixtureMath.Snap(chord.Normal.AngleDeg, axis, 3)));

        // O eixo é a média de cordas um pouco antes e depois: entalhes não entortam a peça.
        var sum = chord.Normal;
        foreach (var side in (ReadOnlySpan<double>)[-0.45, 0.45])
        {
            var probe = chord.Middle + chord.Normal * side;
            if (!Map.IsFloor(probe) || Map.CrossSection(probe, WidestCorridor) is not { } other ||
                Math.Abs(other.Width / chord.Width - 1) > 0.3) continue;
            var normal = other.Normal.Dot(chord.Normal) < 0 ? -other.Normal : other.Normal;
            if (normal.Dot(chord.Normal) > 0.9) sum += normal;
        }
        var angle = FixtureMath.Snap(sum.AngleDeg, axis, 8);
        return new FixtureCorridor(chord, Vec2.FromAngle(angle));
    }

    /// <summary>
    /// Para onde olha quem vigia daqui: a porta ou o vão mais próximo à vista (até 6 quadrados); sem
    /// nenhum, o lado mais aberto.
    /// </summary>
    public Vec2 Threat(Vec2 at, double reach = 6)
    {
        var seen = _targets.Near(at, reach)
            .Where(p => Vec2.Distance(p, at) is > 0.5 and var d && d <= reach)
            .OrderBy(p => Vec2.Distance(p, at))
            .ThenBy(p => p.X)
            .ThenBy(p => p.Y);
        foreach (var target in seen)
            if (Map.Visible(at, target)) return (target - at).Unit;

        // Longe das paredes todos os lados se anulam: o resultado já é conhecido, sem lançar raios.
        if (Map.IsFloor(at) && Map.DistanceToWall(at, reach) >= reach - 1e-9) return new Vec2(0, 1);
        var open = Vec2.Zero;
        for (var k = 0; k < 24; k++)
        {
            var direction = Vec2.FromAngle(k * 15);
            var distance = Map.Raycast(at, direction, reach)?.Distance ?? reach;
            open += direction * (distance * distance);
        }
        return open.Length > 0.5 ? open.Unit : new Vec2(0, 1);
    }

    /// <summary>Quanto de chão há à frente, na direção dada (até 8).</summary>
    public double Ahead(Vec2 from, Vec2 direction, double max = 8) =>
        Map.IsFloor(from) ? Map.Raycast(from, direction, max)?.Distance ?? max : 0;

    // ---------- Cabe aqui? ----------

    private bool PartsOnFloor(Vec2 center, double angleDeg, IReadOnlyList<FitPart> parts)
    {
        if (!Map.IsFloor(center)) return false;
        foreach (var part in parts)
        {
            var box = part.At(center, angleDeg);
            if (!Map.RectOnFloor(box.Center, box.Width, box.Height, angleDeg, part.Margin)) return false;
        }
        return true;
    }

    private static bool Free(in OrientedBox mine, List<Obstacle> obstacles)
    {
        foreach (var obstacle in obstacles)
            if (Covers(mine, obstacle)) return false;
        return true;
    }

    private static bool Covers(in OrientedBox mine, Obstacle obstacle)
    {
        var area = FixtureMath.OverlapArea(mine, obstacle.Box);
        if (area <= FixtureMath.Touch) return false;
        return area > obstacle.Allowed * Math.Min(FixtureMath.Area(mine), FixtureMath.Area(obstacle.Box)) + 1e-9;
    }

    /// <summary>
    /// O lugar mais perto do desejado onde a peça cabe, a no máximo <paramref name="budget"/> do ponto
    /// pintado e sem atravessar rocha. Null se não houver: quem chama encolhe ou desiste da regra.
    /// </summary>
    public Vec2? Settle(
        Vec2 desired, double angleDeg, IReadOnlyList<FitPart> parts, double width, double height,
        Vec2 anchor, double budget, IReadOnlyList<Obstacle> obstacles)
    {
        Vec2? start = Map.IsFloor(anchor) ? anchor : Map.MoveOntoFloor(anchor, 0.02, budget);
        if (start is null && Map.DistanceToWall(anchor, budget + 0.5) > budget) return null; // fundo na rocha

        // Todo candidato fica a até `budget` do ponto pintado: do desejado, a no máximo `farthest`.
        var farthest = budget + Vec2.Distance(desired, anchor);
        var reach = Math.Min(1.1, farthest);
        var size = Math.Sqrt(width * width + height * height) / 2;
        // Só interessa o que pode encostar em algum candidato.
        var near = obstacles
            .Where(o => Vec2.Distance(o.Box.Center, desired) < size + FixtureMath.Radius(o.Box) + farthest + 0.05)
            .ToList();
        // Longe das paredes, nenhum candidato precisa conferir o chão.
        var clear = size + farthest + 0.05 + parts.Max(p => Math.Max(0, p.Margin));
        var open = Map.IsFloor(desired) && Vec2.Distance(anchor, desired) < clear &&
                   Map.DistanceToWall(desired, clear) >= clear - 1e-9;

        var barriers = BarriersAround(anchor, budget + 0.5);
        bool Good(Vec2 c) =>
            Vec2.Distance(c, anchor) <= budget + 1e-6 && !Crosses(barriers, anchor, c) &&
            Free(new OrientedBox(c, width, height, angleDeg), near) &&
            (open || (PartsOnFloor(c, angleDeg, parts) && (start is not { } from || Map.Visible(from, c))));

        // Primeiro empurra para fora do que estiver atrapalhando.
        var candidate = Within(desired, anchor, budget);
        for (var step = 0; step < 8; step++)
        {
            if (Good(candidate)) return candidate;
            var push = Push(candidate, angleDeg, parts, width, height, near, open);
            if (push.Length < 0.002) break;
            var next = Within(candidate + push, anchor, budget);
            if (Vec2.Distance(next, candidate) < 0.002) break;
            candidate = next;
        }

        // Depois procura em anéis em volta do desejado.
        for (var radius = 0.06; radius <= reach + 1e-9; radius += 0.1)
        {
            var count = Math.Max(8, (int)Math.Ceiling(2 * Math.PI * radius / 0.18));
            for (var i = 0; i < count; i++)
            {
                var c = desired + Vec2.FromAngle(angleDeg + 360.0 * i / count) * radius;
                if (Good(c)) return c;
            }
        }
        return null;
    }

    private static Vec2 Within(Vec2 point, Vec2 anchor, double budget)
    {
        var offset = point - anchor;
        return offset.Length <= budget ? point : anchor + offset.Unit * budget;
    }

    /// <summary>O passo que tira a peça das paredes e do que ela cobre demais.</summary>
    private Vec2 Push(
        Vec2 center, double angleDeg, IReadOnlyList<FitPart> parts, double width, double height,
        List<Obstacle> obstacles, bool open)
    {
        var push = Vec2.Zero;
        var near = new List<int>();
        foreach (var part in open ? [] : parts)
        {
            var box = part.At(center + push, angleDeg);
            double w = box.Width + 2 * part.Margin, h = box.Height + 2 * part.Margin;
            if (w <= 0 || h <= 0) continue;
            var inflated = box with { Width = w, Height = h };
            var radius = FixtureMath.Radius(inflated) + 0.05;
            Map.QueryWalls(
                box.Center.X - radius, box.Center.Y - radius, box.Center.X + radius, box.Center.Y + radius, near);
            var local = Vec2.Zero;
            foreach (var i in near)
            {
                var wall = Map.Walls[i];
                var moved = inflated with { Center = inflated.Center + local };
                if (!FixtureMath.CrossesBox(moved, wall.A, wall.B)) continue;
                var lowest = moved.Corners().Min(c => (c - wall.A).Dot(wall.Inward));
                if (lowest < 0) local += wall.Inward * Math.Min(0.4, 0.004 - lowest);
            }
            push += local;
        }
        if (push == Vec2.Zero && !Map.IsFloor(center) && Map.MoveOntoFloor(center, 0.05, 0.8) is { } onFloor)
            push = onFloor - center;

        foreach (var obstacle in obstacles)
        {
            var mine = new OrientedBox(center + push, width, height, angleDeg);
            if (!Covers(mine, obstacle)) continue;
            var away = FixtureMath.Separation(mine, obstacle.Box);
            push += away * (obstacle.Allowed > 0 ? 0.55 : 1.0) + away.Unit * 0.01;
        }
        return push;
    }
}
