namespace DungeonPainter.Core;

/// <summary>Como uma porta se encaixou no desenho.</summary>
internal enum DoorPlace
{
    /// <summary>Atravessada numa passagem, onde foi pintada.</summary>
    Passage,

    /// <summary>No vão de uma sala.</summary>
    Mouth,

    /// <summary>Na própria parede.</summary>
    InWall,

    /// <summary>No meio do chão, com um poste de cada lado.</summary>
    Loose,

    /// <summary>Num vão de cerca ou de jaula, de poste a poste (ver <see cref="DoorFence"/>).</summary>
    Fence,

    /// <summary>Pintada fundo na rocha, sem chão por perto (só vem de arquivo).</summary>
    Rock,
}

/// <summary>Onde uma porta fica: a corda de batente a batente, a forma e o jeito do encaixe.</summary>
internal readonly record struct DoorFit(Chord Chord, DoorForm Form, DoorPlace Place);

/// <summary>
/// As contas de encaixe das portas sobre as paredes prontas do desenho. Uma porta posta à mão segue
/// esta ordem: passagem no ponto (deslizando até o vão, se ele estiver a até 0,75), vão ali perto,
/// passagem ali perto, vão bem em frente, parede de sala (a porta fica nela) e, por fim, solta no chão.
/// As contas só olham o que está perto do ponto.
/// </summary>
internal sealed class DoorSnapper
{
    // Larguras de batente a batente, em células.
    public const double SingleMax = 1.55;
    public const double DoubleMax = 2.65;
    public const double MaxSpan = 5.05;        // nenhuma porta atravessa mais que o corredor mais largo do pincel (5)
    private const double MinSpan = 0.35;
    private const double RoomSpan = 2.65;      // em chão de sala, mais largo que isto só num estreitamento
    private const double WideProbe = 6.5;      // até onde se reconhece uma passagem larga demais para porta

    // Quanto a porta pode sair do lugar pintado.
    private const double MouthReach = 0.75;    // desliza até o vão no sentido da passagem
    private const double FrontReach = 1.6;     // clique na sala bem em frente a um vão
    private const double OnMouth = 0.25;       // clique praticamente em cima de um vão atravessado
    private const double EndReach = 0.35;      // clique encostado na parede do fundo de um corredor
    private const double WallReach = 0.6;      // porta na parede de sala
    private const double WideWallReach = 1.0;  // idem, numa passagem larga demais
    private const double RockReach = 1.1;      // clique na rocha (só vem de arquivo) volta para o chão

    // Paredes dos lados da passagem.
    private const double SideDot = 0.43;       // a parede de cada ponta foge no máximo uns 25 graus do caminho
    private const double AxisDot = 0.57;       // paredes até uns 35 graus contam para o eixo
    private const double AxisWindow = 1.2;
    private const double MaxTurn = 25;         // o acerto de esquadro nunca gira mais que isto
    private const double MaxSkew = 15;         // passagem que continua mais torta que isto não serve

    private static readonly double[] StoredOffsets = [0, 0.12, -0.12, 0.25, -0.25];
    private static readonly double[] Backs = [0.01, 0.05, 0.12, 0.2, 0.3];
    private static readonly double[] Slides = [0, -0.1, 0.1, -0.2, 0.2, -0.3, 0.3, -0.45, 0.45, -0.6, 0.6, -0.72, 0.72];
    private static readonly double[] WallLengths = [1.0, 0.8, 0.65];

    private static readonly double[] WallShifts =
        [0, .. Enumerable.Range(1, 15).SelectMany(k => new[] { 0.05 * k, -0.05 * k })];

    private static readonly Vec2[] SearchOffsets =
    [
        .. from y in Enumerable.Range(-3, 7)
           from x in Enumerable.Range(-3, 7)
           let offset = new Vec2(x * 0.25, y * 0.25)
           where offset.Length <= MouthReach + 1e-9 && (x != 0 || y != 0)
           orderby offset.LengthSquared, y, x
           select offset,
    ];

    private readonly FloorMap _map;
    private readonly DoorOpeningIndex _openings;
    private readonly Dictionary<Opening, Chord> _mouthChords = new(ReferenceEqualityComparer.Instance);

    public DoorSnapper(FloorMap map)
    {
        _map = map;
        _openings = new DoorOpeningIndex(map.Openings);
    }

    public static DoorForm FormFor(double width) =>
        width <= SingleMax ? DoorForm.Single : width <= DoubleMax ? DoorForm.Double : DoorForm.Gate;

    // ---------- Portas postas à mão ----------

    public DoorFit Fit(SketchItem item)
    {
        var at = new Vec2(item.X, item.Y);
        if (OnFloor(at) is not { } q) return InRock(at, item.Angle);

        // O gerador e os mapas em grade gravam o ângulo da barra: vale se fechar de parede a parede.
        if (item.Angle is { } stored && AlongStored(q, stored) is { } framed) return framed;

        var section = SectionAt(q);
        if (Mouth(q, section) is { } mouth) return Across(MouthChord(mouth), DoorPlace.Mouth);
        if (section is { } here) return AtEndWall(q, here) ?? Across(here, DoorPlace.Passage);
        if (Search(q) is { } near) return Across(near, DoorPlace.Passage);
        if (FrontMouth(q) is { } front) return Across(MouthChord(front), DoorPlace.Mouth);

        if (InWall(q, WallReach) is { } inWall) return inWall;
        var wide = WideAcross(q);
        if (wide is not null && InWall(q, WideWallReach) is { } farther) return farther;
        return Loose(q, item.Angle ?? wide?.AngleDeg ?? FreeAngle(q));
    }

    private static DoorFit Across(Chord chord, DoorPlace place) => new(chord, FormFor(chord.Width), place);

    private static DoorFit InRock(Vec2 at, double? angle)
    {
        var half = Vec2.FromAngle(angle ?? 0) * 0.5;
        return new DoorFit(new Chord(at - half, at + half), DoorForm.Loose, DoorPlace.Rock);
    }

    /// <summary>
    /// O próprio ponto, se está no chão; um pouco na rocha (ou em cima da parede), o chão logo ao
    /// lado; null se não há chão por perto.
    /// </summary>
    private Vec2? OnFloor(Vec2 at) =>
        _map.IsFloor(at) && _map.DistanceToWall(at, 0.05) >= 0.02 ? at : _map.MoveOntoFloor(at, 0.03, RockReach);

    /// <summary>
    /// A corda no ângulo gravado, se fechar de parede a parede. Um vão pintado em cima da linha da sala
    /// pode pedir a corda um pouco de lado, já no corredor; o ângulo que contradiz a passagem não vale.
    /// </summary>
    private DoorFit? AlongStored(Vec2 at, double angle)
    {
        var direction = Vec2.FromAngle(angle);
        var side = direction.Perp;
        Chord? best = null;
        var (bestOffset, bestScore) = (0.0, double.PositiveInfinity);
        foreach (var offset in StoredOffsets)
        {
            if (Cast(at + side * offset, direction, MaxSpan) is not { } chord || !Accepts(chord)) continue;
            var score = chord.Width + 0.5 * Math.Abs(offset);
            if (score >= bestScore - 0.02) continue;
            (best, bestOffset, bestScore) = (chord, offset, score);
        }
        if (best is not { } found) return null;

        // De volta para a linha pintada, quando as pontas continuam na parede.
        var painted = new Chord(found.A - side * bestOffset, found.B - side * bestOffset);
        var onWalls = _map.DistanceToWall(painted.A, 0.1) <= 0.03 && _map.DistanceToWall(painted.B, 0.1) <= 0.03;
        return Across(onWalls ? painted : found, DoorPlace.Passage);
    }

    // ---------- Passagens ----------

    /// <summary>A passagem que contém o ponto, no esquadro com as paredes; null se não houver porta ali.</summary>
    private Chord? SectionAt(Vec2 at) =>
        Section(at, MaxSpan) is { } raw && Square(raw) is var (chord, skew) && skew <= MaxSkew && Accepts(chord)
            ? chord
            : null;

    // Toda corda pelo ponto mede pelo menos o dobro da folga até a parede: no meio de uma sala nem se procura.
    private Chord? Section(Vec2 at, double maxWidth) =>
        _map.DistanceToWall(at, maxWidth) > maxWidth / 2 ? null : _map.CrossSection(at, maxWidth);

    /// <summary>De parede a parede, com as paredes dos lados correndo ao longo da passagem.</summary>
    private bool Accepts(Chord chord) =>
        chord.Width is >= MinSpan and <= MaxSpan && EndsOnSideWalls(chord) &&
        (chord.Width <= RoomSpan || !_map.IsRoom(chord.Middle) || Pinched(chord));

    private bool EndsOnSideWalls(Chord chord) =>
        EndsOnSideWall(chord.A, chord.Direction) && EndsOnSideWall(chord.B, -chord.Direction);

    /// <summary>
    /// Se a ponta encosta numa parede que corre ao longo da passagem. Num canto de sala ou na quina
    /// de um L a corda sai torta e uma das pontas bate numa parede atravessada.
    /// </summary>
    private bool EndsOnSideWall(Vec2 end, Vec2 toward)
    {
        var shortSegment = false;
        foreach (var i in _map.WallsNear(end, 0.06))
        {
            var wall = _map.Walls[i];
            if (Math.Abs(wall.Direction.Dot(toward)) <= SideDot) return true;
            shortSegment |= wall.Length < 0.35;
        }
        // Num dente miúdo vale a direção das paredes em volta.
        return shortSegment && AxisNear([(end, toward)]) is { } axis && Math.Abs(axis.Dot(toward)) <= SideDot;
    }

    /// <summary>Num chão de sala, uma passagem larga só é passagem se logo ao lado ela se abre.</summary>
    private bool Pinched(Chord chord)
    {
        for (var side = -1; side <= 1; side += 2)
        {
            var beside = chord.Middle + chord.Normal * (side * 1.0);
            if (_map.IsFloor(beside) && Cast(beside, chord.Direction, chord.Width * 1.35) is null) return true;
        }
        return false;
    }

    /// <summary>A corda que passa por um ponto numa direção, de parede a parede; null se passar do limite.</summary>
    private Chord? Cast(Vec2 through, Vec2 direction, double maxWidth)
    {
        if (!_map.IsFloor(through) || _map.Raycast(through, direction, maxWidth) is not { } ahead ||
            _map.Raycast(through, -direction, maxWidth - ahead.Distance) is not { } behind) return null;
        return new Chord(through - direction * behind.Distance, through + direction * ahead.Distance);
    }

    /// <summary>
    /// A direção das paredes dos dois lados perto das pontas. As compridas pesam bem mais (o peso é o
    /// comprimento ao quadrado), então os dentes de riscos emendados não entortam nada.
    /// </summary>
    private Vec2? SideAxis(Chord chord) => AxisNear([(chord.A, chord.Direction), (chord.B, -chord.Direction)]);

    private Vec2? AxisNear(ReadOnlySpan<(Vec2 End, Vec2 Toward)> ends)
    {
        double x = 0, y = 0;
        foreach (var (end, toward) in ends)
        {
            var probe = end + toward * 0.05;
            foreach (var i in _map.WallsNear(end, AxisWindow))
            {
                var wall = _map.Walls[i];
                if (Math.Abs(wall.Direction.Dot(toward)) > AxisDot || wall.Inward.Dot(toward) < 0.5) continue;
                var length = LengthWithin(wall, end, AxisWindow);
                if (length < 0.02) continue;
                var closest = Geo.ClosestOnSegment(end, wall.A, wall.B).Point;
                if (Vec2.Distance(closest, end) > 0.08 && !_map.Visible(probe, closest + wall.Inward * 0.03))
                    continue; // parede de outro lugar, atrás da rocha
                var weight = length * length;
                var angle = 2 * wall.Direction.AngleDeg * (Math.PI / 180);
                x += weight * Math.Cos(angle);
                y += weight * Math.Sin(angle);
            }
        }
        return x * x + y * y < 1e-8 ? null : Vec2.FromAngle(Math.Atan2(y, x) * (180 / Math.PI) / 2);
    }

    /// <summary>O comprimento do pedaço da parede que fica dentro do círculo.</summary>
    private static double LengthWithin(WallSegment wall, Vec2 center, double radius)
    {
        Vec2 d = wall.B - wall.A, f = wall.A - center;
        double qa = d.LengthSquared, qb = 2 * f.Dot(d), qc = f.LengthSquared - radius * radius;
        var discriminant = qb * qb - 4 * qa * qc;
        if (qa < 1e-18 || discriminant <= 0) return 0;
        var root = Math.Sqrt(discriminant);
        double t0 = Math.Max(0, (-qb - root) / (2 * qa)), t1 = Math.Min(1, (-qb + root) / (2 * qa));
        return t1 > t0 ? (t1 - t0) * wall.Length : 0;
    }

    /// <summary>
    /// A corda atravessada no caminho (perpendicular às paredes dos lados), pelo mesmo meio, e quantos
    /// graus ela ainda foge do esquadro (zero quando deu para acertar).
    /// </summary>
    private (Chord Chord, double Skew) Square(Chord chord)
    {
        var turn = SquareDirection(chord, out var direction);
        if (turn is not (> 0.5 and <= MaxTurn)) return (chord, turn);
        var along = direction.Perp;
        foreach (var slide in Slides)
        {
            if (Cast(chord.Middle + along * slide, direction, Wider(chord)) is { } turned &&
                turned.Width >= chord.Width * 0.8 - 0.1 && EndsOnSideWalls(turned))
                return (turned, 0);
        }
        return (chord, turn);
    }

    /// <summary>Quantos graus a corda foge do esquadro, e a direção no esquadro, no mesmo sentido dela.</summary>
    private double SquareDirection(Chord chord, out Vec2 direction)
    {
        direction = chord.Direction;
        if (SideAxis(chord) is not { } axis) return 0;
        var square = axis.Perp;
        if (square.Dot(chord.Direction) < 0) square = -square;
        direction = square;
        return Math.Acos(Math.Clamp(square.Dot(chord.Direction), -1, 1)) * (180 / Math.PI);
    }

    /// <summary>
    /// A porta de um vão, no esquadro com o corredor. Numa boca torta ela fica no último trecho
    /// estreito antes de a sala se abrir, onde acaba a primeira das duas paredes do corredor.
    /// </summary>
    public Chord MouthChord(Opening opening)
    {
        // Não depende do clique: vale a mesma para todas as portas que olharem este vão.
        if (!_mouthChords.TryGetValue(opening, out var door)) _mouthChords[opening] = door = SquareMouth(opening);
        return door;
    }

    private Chord SquareMouth(Opening opening)
    {
        var chord = opening.Chord;
        if (SquareDirection(chord, out var direction) is not (> 1.5 and <= MaxTurn)) return chord;

        var intoRoom = direction.Perp;
        if (intoRoom.Dot(opening.TowardCorridor) > 0) intoRoom = -intoRoom;
        var middle = chord.Middle;
        var end = Math.Min((chord.A - middle).Dot(intoRoom), (chord.B - middle).Dot(intoRoom));
        foreach (var back in Backs)
        {
            if (Cast(middle + intoRoom * (end - back), direction, Wider(chord)) is { } square &&
                square.Width >= chord.Width * 0.8 - 0.1 && EndsOnSideWalls(square))
                return square;
        }
        return chord;
    }

    // Uma corda acertada pode ficar um pouco mais larga, mas nunca além do que uma porta atravessa.
    private static double Wider(Chord chord) => Math.Min(chord.Width * 1.15 + 0.1, MaxSpan);

    /// <summary>
    /// A mesma porta deslizada pela passagem, do mais perto ao mais longe, sempre de parede a parede e a
    /// no máximo 0,75 do clique no sentido dela.
    /// </summary>
    public IEnumerable<Chord> SlidAlong(Chord chord, Vec2 click)
    {
        foreach (var slide in WallShifts.Skip(1))
        {
            var middle = chord.Middle + chord.Normal * slide;
            if (Math.Abs((middle - click).Dot(chord.Normal)) <= MouthReach + 0.01 &&
                Cast(middle, chord.Direction, Wider(chord)) is { } moved && EndsOnSideWalls(moved))
                yield return moved;
        }
    }

    // ---------- Vãos ----------

    /// <summary>O vão a até 0,75 do ponto que vale para esta passagem (ou qualquer um, sem passagem).</summary>
    private Opening? Mouth(Vec2 at, Chord? section) => Closest(at, MouthReach, (opening, distance) =>
    {
        if (opening.Chord.Width > MaxSpan || !Sees(at, opening, distance)) return false;
        return (section is not { } chord || distance <= OnMouth || SameMouth(chord, opening)) &&
               DoorStaysNear(at, opening);
    });

    /// <summary>
    /// Se a porta do vão fica perto do clique: ao lado dela (a até 0,8 no sentido da passagem), ou bem
    /// em frente, até 1,6 (numa boca torta e larga, em que a porta fica dentro do corredor, até 0,8 da
    /// largura). A área de um vão torto pode se estender bem longe da porta, e isso não vale.
    /// </summary>
    private bool DoorStaysNear(Vec2 at, Opening opening)
    {
        var door = MouthChord(opening);
        var from = at - door.Middle;
        double along = Math.Abs(from.Dot(door.Normal)), aside = Math.Abs(from.Dot(door.Direction)), half = door.Width / 2;
        return (along <= 0.8 && aside <= half + 0.6) ||
               (along <= Math.Max(FrontReach + 0.05, 0.8 * door.Width) && aside <= half + 0.2);
    }

    /// <summary>Um clique na sala bem em frente a um vão (nunca para o lado) é a porta dele.</summary>
    private Opening? FrontMouth(Vec2 at) => Closest(at, FrontReach, (opening, _) =>
    {
        if (opening.Chord.Width > MaxSpan) return false;
        var intoRoom = -opening.TowardCorridor;
        var from = at - opening.Chord.Middle;
        return from.Dot(intoRoom) is >= -0.35 and <= FrontReach + 0.05 &&
               Math.Abs(from.Dot(opening.Chord.Direction)) <= opening.Chord.Width / 2 + 0.4 &&
               _map.Visible(at, opening.Chord.Middle + intoRoom * 0.05) && DoorStaysNear(at, opening);
    });

    /// <summary>
    /// O vão aceito mais perto do ponto; no empate, o de meio mais perto e, por fim, a posição (nunca
    /// a ordem na lista, que muda quando se desenha longe dali).
    /// </summary>
    private Opening? Closest(Vec2 at, double reach, Func<Opening, double, bool> accept)
    {
        Opening? best = null;
        (double, double, double, double) bestKey = default;
        foreach (var (opening, distance) in _openings.Within(at, reach))
        {
            var middle = opening.Chord.Middle;
            var key = (Math.Round(distance, 2), Vec2.Distance(at, middle), middle.X, middle.Y);
            // A conferência (linha de visão) custa mais: só para quem ganharia.
            if ((best is not null && key.CompareTo(bestKey) >= 0) || !accept(opening, distance)) continue;
            best = opening;
            bestKey = key;
        }
        return best;
    }

    private bool Sees(Vec2 at, Opening opening, double distance) =>
        distance <= 1e-9 || _map.Visible(at, opening.Chord.Middle);

    /// <summary>Se a passagem é a mesma do vão: paralela, em linha com ele e a no máximo 0,75.</summary>
    private static bool SameMouth(Chord section, Opening opening)
    {
        var from = section.Middle - opening.Chord.Middle;
        return Math.Abs(section.Direction.Dot(opening.Chord.Direction)) >= 0.82 &&
               Math.Abs(from.Dot(opening.TowardCorridor)) <= MouthReach + 0.1 &&
               Math.Abs(from.Dot(opening.Chord.Direction)) <= Math.Max(section.Width, opening.Chord.Width) / 2;
    }

    // ---------- Sem passagem no ponto ----------

    /// <summary>
    /// A melhor passagem ali do lado (num L, num entroncamento, rente a uma quina): a porta anda no
    /// máximo 0,75 no sentido dela.
    /// </summary>
    private Chord? Search(Vec2 at)
    {
        // Longe de toda parede, ou sem duas paredes de frente uma para a outra, não há passagem por
        // perto (e a busca sairia cara).
        if (_map.DistanceToWall(at, MaxSpan) > MaxSpan / 2 + MouthReach || !FacingWallsNear(at)) return null;

        Chord? best = null;
        var bestScore = double.PositiveInfinity;
        foreach (var offset in SearchOffsets)
        {
            var p = at + offset;
            if (!_map.IsFloor(p) || 2 * _map.DistanceToWall(p, MaxSpan) >= Math.Min(bestScore, MaxSpan) ||
                !_map.Visible(at, p) || SectionAt(p) is not { } section) continue;

            var from = at - section.Middle;
            var along = Math.Abs(from.Dot(section.Normal));
            if (along > MouthReach + 0.01 || Math.Abs(from.Dot(section.Direction)) > section.Width / 2 + 0.6)
                continue;
            var score = section.Width + 0.8 * along + 0.4 * from.Length;
            if (score >= bestScore - 1e-9) continue;
            best = section;
            bestScore = score;
        }
        return best;
    }

    /// <summary>
    /// Se há perto do ponto duas paredes que se olham e podem ser os lados de uma passagem ao alcance
    /// da busca. Numa passagem aceita (largura w), o ponto fica a até 0,75 dela no sentido dela e a até
    /// 0,6 além das pontas: a parede de perto fica a até hipot(máx(w/2, 0,6); 0,75) dele e a de longe a
    /// até hipot(w + 0,6; 0,75).
    /// </summary>
    private bool FacingWallsNear(Vec2 at)
    {
        const double along = MouthReach + 0.1; // com uma folga para paredes um pouco tortas
        static double Reach(double aside) => Math.Sqrt(aside * aside + along * along);

        // A parede de perto, de um par, está sempre a até este tanto: só elas começam um par.
        var closeLimit = Reach(MaxSpan / 2 + 0.2);
        var near = _map.WallsNear(at, Reach(MaxSpan + 0.8));
        foreach (var i in near)
        {
            var first = _map.Walls[i];
            var from = Geo.ClosestOnSegment(at, first.A, first.B).Point;
            var firstDistance = Vec2.Distance(at, from);
            if (firstDistance > closeLimit) continue;
            foreach (var j in near)
            {
                var second = _map.Walls[j];
                if (first.Inward.Dot(second.Inward) > -0.85) continue;
                var width = (Geo.ClosestOnSegment(from, second.A, second.B).Point - from).Dot(first.Inward);
                if (width is <= 0.05 or > MaxSpan + 0.3 ||
                    firstDistance > Reach(Math.Max(width / 2, 0.6) + 0.2)) continue;
                if (Geo.DistanceToSegment(at, second.A, second.B) <= Reach(width + 0.8)) return true;
            }
        }
        return false;
    }

    /// <summary>O clique encostado na parede do fundo (não nas dos lados) é uma porta nela.</summary>
    private DoorFit? AtEndWall(Vec2 at, Chord section)
    {
        for (var side = -1; side <= 1; side += 2)
        {
            if (_map.Raycast(at, section.Normal * side, EndReach) is not { } hit) continue;
            var wall = _map.Walls[hit.Wall];
            if (wall.Length >= 0.7 && Math.Abs(wall.Direction.Dot(section.Normal)) <= SideDot &&
                InWall(hit.Point + wall.Inward * 0.05, EndReach) is { } fit)
                return fit;
        }
        return null;
    }

    /// <summary>A passagem larga demais para porta que passa pelo ponto ou se abre ali em frente.</summary>
    private Chord? WideAcross(Vec2 at)
    {
        if (Section(at, WideProbe) is { Width: > MaxSpan } wide) return wide;
        return Closest(at, FrontReach, (o, distance) => o.Chord.Width > MaxSpan && Sees(at, o, distance))?.Chord;
    }

    // ---------- Na parede ou solta ----------

    /// <summary>
    /// Uma porta na própria parede: centrada na linha dela, ao longo dela. Perto de uma quina, escorrega
    /// pela parede (até 0,75) ou encolhe um pouco para não sobrar no ar.
    /// </summary>
    private DoorFit? InWall(Vec2 at, double reach)
    {
        if (_map.NearestWall(at, reach) is not { } hit) return null;
        var wall = _map.Walls[hit.Wall];
        // A direção faz Perp apontar para o chão, como em WallSegment.
        var direction = wall.Length >= 0.5 ? wall.Direction : -hit.Inward.Perp;
        var inward = direction.Perp;
        foreach (var length in WallLengths)
        {
            foreach (var shift in WallShifts)
            {
                var near = hit.Point + direction * shift + inward * 0.15;
                if (_map.Raycast(near, -inward, 0.3) is not { } onWall || !_map.IsFloor(near)) continue;
                var center = onWall.Point;
                if (Vec2.Distance(center, at) > reach + 0.35 || !OnStraightWall(center, direction, length)) continue;
                var half = direction * (length / 2);
                return new DoorFit(new Chord(center - half, center + half), DoorForm.InWall, DoorPlace.InWall);
            }
        }
        return null;
    }

    /// <summary>Se a linha da parede segue reta (a 0,06) ao longo do comprimento todo.</summary>
    private bool OnStraightWall(Vec2 center, Vec2 direction, double length)
    {
        var inward = direction.Perp;
        var reach = length / 2 - 0.04;
        foreach (var t in (ReadOnlySpan<double>)[-reach, -reach / 2, 0, reach / 2, reach])
        {
            var p = center + direction * t;
            if (!_map.IsFloor(p + inward * 0.06) || _map.IsFloor(p - inward * 0.06)) return false;
        }
        return true;
    }

    private DoorFit Loose(Vec2 at, double angle)
    {
        var direction = Vec2.FromAngle(angle);
        // Rente a um canto, encurta para nenhuma ponta ficar na rocha.
        var half = 0.5;
        while (half > 0.3 && (!_map.IsFloor(at + direction * half) || !_map.IsFloor(at - direction * half)))
            half -= 0.05;
        return new DoorFit(new Chord(at - direction * half, at + direction * half), DoorForm.Loose, DoorPlace.Loose);
    }

    /// <summary>
    /// A barra de uma porta solta segue os eixos da sala, atravessada no caminho até o vão à vista
    /// mais próximo (até 6); sem vão, de frente para a parede mais próxima.
    /// </summary>
    private double FreeAngle(Vec2 at)
    {
        var axis = RoomAxis(at);
        Vec2 first = Vec2.FromAngle(axis), second = first.Perp;
        Vec2? toward = null;
        if (_openings.Near(at, 6)
                .Where(o => Vec2.Distance(o.Chord.Middle, at) <= 6)
                .OrderBy(o => Vec2.Distance(o.Chord.Middle, at))
                .ThenBy(o => o.Chord.Middle.X)
                .ThenBy(o => o.Chord.Middle.Y)
                .FirstOrDefault(o => _map.Visible(at, o.Chord.Middle)) is { } mouth)
            toward = (mouth.Chord.Middle - at).Unit;
        else if (_map.NearestWall(at, 3) is { } wall) toward = wall.Inward;
        if (toward is not { } look) return axis;
        return Math.Abs(first.Dot(look)) <= Math.Abs(second.Dot(look)) ? axis : axis + 90;
    }

    /// <summary>
    /// O eixo da sala, em graus (módulo 90). Perto de uma parede, o de <see cref="FloorMap.Alignment"/>;
    /// no meio de uma sala grande as paredes ficam além dos 4 quadrados, e vale a direção delas até um
    /// pouco além da mais próxima, se uma dominar (numa sala redonda, nenhuma: 0).
    /// </summary>
    private double RoomAxis(Vec2 at)
    {
        var nearest = _map.DistanceToWall(at, 6);
        if (nearest <= 3) return _map.Alignment(at, 4);

        var radius = Math.Min(nearest + 2.5, 8);
        double x = 0, y = 0, total = 0;
        foreach (var i in _map.WallsNear(at, radius))
        {
            var wall = _map.Walls[i];
            // Só as paredes desta sala: viradas para o ponto e à vista (as de outra sala, atrás da rocha, não).
            var closest = Geo.ClosestOnSegment(at, wall.A, wall.B).Point;
            if (wall.Inward.Dot(at - closest) <= 0 || !_map.Visible(at, closest + wall.Inward * 0.03)) continue;
            var weight = LengthWithin(wall, at, radius);
            var angle = 4 * wall.Direction.AngleDeg * (Math.PI / 180); // paredes a 90 graus somam juntas
            x += weight * Math.Cos(angle);
            y += weight * Math.Sin(angle);
            total += weight;
        }
        return total > 0 && Math.Sqrt(x * x + y * y) >= 0.5 * total ? Math.Atan2(y, x) * (180 / Math.PI) / 4 : 0;
    }
}

/// <summary>Os vãos numa grade, para cada porta olhar só os de perto.</summary>
internal sealed class DoorOpeningIndex
{
    private const double CellSize = 4;

    /// <param name="Area">A corda e a boca: a mesma área de <see cref="Opening.DistanceTo"/>, montada uma vez.</param>
    /// <param name="Extent">Até onde a área se estende a partir do meio da corda.</param>
    private sealed record Entry(Opening Opening, Vec2[] Area, double Extent);

    private readonly Dictionary<(int, int), List<Entry>> _cells = [];
    private readonly double _largest;

    public DoorOpeningIndex(IReadOnlyList<Opening> openings)
    {
        foreach (var opening in openings)
        {
            Vec2[] area = [opening.Chord.A, .. opening.BoundaryRun, opening.Chord.B];
            var middle = opening.Chord.Middle;
            var extent = area.Max(p => Vec2.Distance(p, middle));
            var key = Cell(middle);
            if (!_cells.TryGetValue(key, out var list)) _cells[key] = list = [];
            list.Add(new Entry(opening, area, extent));
            _largest = Math.Max(_largest, extent);
        }
    }

    private static (int, int) Cell(Vec2 p) => ((int)Math.Floor(p.X / CellSize), (int)Math.Floor(p.Y / CellSize));

    private IEnumerable<Entry> Candidates(Vec2 at, double reach)
    {
        var radius = reach + _largest;
        var (left, top) = Cell(at - new Vec2(radius, radius));
        var (right, bottom) = Cell(at + new Vec2(radius, radius));
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                if (!_cells.TryGetValue((x, y), out var list)) continue;
                foreach (var entry in list)
                    if (Vec2.Distance(at, entry.Opening.Chord.Middle) <= reach + entry.Extent + 1e-9)
                        yield return entry;
            }
        }
    }

    /// <summary>Os vãos que podem estar a até <paramref name="reach"/> do ponto.</summary>
    public IEnumerable<Opening> Near(Vec2 at, double reach) => Candidates(at, reach).Select(e => e.Opening);

    /// <summary>Os vãos a até <paramref name="reach"/> do ponto, com a distância de <see cref="Opening.DistanceTo"/>.</summary>
    public IEnumerable<(Opening Opening, double Distance)> Within(Vec2 at, double reach)
    {
        foreach (var entry in Candidates(at, reach))
        {
            var distance = 0.0;
            if (!Geo.PointInPolygon(entry.Area, at))
            {
                distance = double.MaxValue;
                for (var i = 0; i < entry.Area.Length; i++)
                    distance = Math.Min(distance,
                        Geo.DistanceToSegment(at, entry.Area[i], entry.Area[(i + 1) % entry.Area.Length]));
            }
            if (distance <= reach + 1e-9) yield return (entry.Opening, distance);
        }
    }
}
