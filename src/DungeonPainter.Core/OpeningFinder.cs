namespace DungeonPainter.Core;

/// <summary>
/// Acha os vãos: os trechos do contorno das salas por onde se passa para um corredor. Um vão tem
/// um corredor de verdade logo depois, não é um contato de lado, abre numa sala mais larga que ele e
/// tem rocha atrás dos dois batentes. Numa entrada torta, a corda é posta atravessada no corredor,
/// logo fora da sala.
/// </summary>
internal static class OpeningFinder
{
    public const double MaxWidth = 6;          // corredor mais largo que isto não tem vão
    private const int ParallelFrom = 64;       // com menos candidatos que isto não compensa paralelizar
    private const int CrossingCells = 3;       // até quantas células de distância se procuram vãos repetidos

    private const double SampleStep = 0.05;
    private const double Beyond = 0.1;         // logo fora da sala precisa haver chão, não rocha
    private const double MaxGap = 0.15;        // falhas menores que isto não dividem um trecho
    private const double EndReach = 0.06;      // quanto a ponta de um trecho pode crescer (SnapJamb faz o resto)
    private const double JambSnap = 0.15;
    private const double MinWidth = 0.5;
    private const double WidestMouth = 1.7;    // boca maior que isto x o corredor (+0,35) é contato de lado
    private const double WidestCorridor = 1.5; // ...e corredor maior que isto x a boca (+0,5) não entra por ela
    private const double MinBehind = 0.4;      // chão necessário atrás da corda
    private const double Oblique = 1.3;        // boca maior que isto x o corredor é uma entrada torta...
    private const double ObliqueTilt = 0.2;    // ...assim como uma boca virada mais que uns 12 graus
    private const double InsideDepth = 0.7;    // até onde a sala precisa abrir mais que a boca
    private const double CornerLedge = 1.05;   // de um lado, a parede de lado da sala pode estar até aqui do batente
    private const double FlushLedge = 0.12;    // ...ou só encostada nele, quando a boca não é reta
    private const double StraightRun = 0.3;    // boca reta: o contorno não se afasta da corda mais que isto
    private const double DeepestRun = 0.35;    // nenhuma boca faz barriga maior que isto x o corredor (ou 1)
    private const double FrameDepth = 0.12;    // rocha necessária atrás de cada batente
    private const double BandShare = 1.2;      // a faixa de uma entrada torta tem até isto x a largura ao quadrado...
    private const double BandSlack = 0.4;      // ...mais isto (a 60 graus ela tem 0,87)
    private const double ForkMouth = 2.2;      // a boca de um V é no máximo desta largura,
    private const double ForkTip = 2;          // ...a cunha de rocha entre os dois braços está a até isto dela
    private const double ForkBranch = 1.55;    // ...e cada braço, no máximo desta

    /// <summary>Um ponto do contorno de sala que separa sala de corredor.</summary>
    private readonly record struct Sample(
        double Position, double Half, double From, double To, Vec2 Outward);

    private sealed record Run(double Start, double End, Vec2 Outward);

    /// <param name="isHandCorridor">Se um ponto está num corredor riscado à mão.</param>
    public static List<Opening> Find(FloorMap map, Func<Vec2, bool> isHandCorridor)
    {
        // Os trechos candidatos e a conferência de cada um só leem o mapa: num mapa grande vão em paralelo.
        var candidates = new List<(List<Vec2> Run, Vec2 Outward)>();
        foreach (var loopRuns in InParallel(map.RoomLoops.Count, i =>
                 {
                     var loop = map.RoomLoops[i];
                     var positions = Positions(loop);
                     return Runs(map, loop, positions)
                         .Select(run => (Polyline(loop, positions, run), run.Outward))
                         .ToList();
                 }))
        {
            candidates.AddRange(loopRuns);
        }
        var examined = InParallel(candidates.Count, i => Examine(map, candidates[i].Run, candidates[i].Outward));

        var openings = new List<Opening>();
        var found = new Dictionary<(int, int), List<int>>(); // por quadrado do meio da corda
        foreach (var result in examined)
        {
            if (result is not var (opening, probe)) continue;
            // Os testes nos corredores usam o Skia, um de cada vez.
            var handDrawn = isHandCorridor(opening.Chord.Middle + opening.TowardCorridor * 0.2) ||
                            isHandCorridor(probe);
            AddUnique(openings, found, opening with { HandDrawn = handDrawn });
        }
        return openings;
    }

    /// <summary>f(0), f(1)... na ordem; em paralelo quando há trabalho que compense.</summary>
    private static T[] InParallel<T>(int count, Func<int, T> f)
    {
        var results = new T[count];
        if (count < ParallelFrom)
        {
            for (var i = 0; i < count; i++) results[i] = f(i);
        }
        else Parallel.For(0, count, i => results[i] = f(i));
        return results;
    }

    /// <summary>A distância de cada vértice ao começo, andando pelo contorno; o último é o perímetro.</summary>
    private static double[] Positions(IReadOnlyList<Vec2> loop)
    {
        var positions = new double[loop.Count + 1];
        for (var i = 0; i < loop.Count; i++)
            positions[i + 1] = positions[i] + Vec2.Distance(loop[i], loop[(i + 1) % loop.Count]);
        return positions;
    }

    /// <summary>
    /// Os trechos seguidos do contorno por onde se passa para o corredor. Primeiro tira o que
    /// coincide com paredes (aí só há rocha do lado de fora); no resto, confere se logo adiante há
    /// chão (uma lasca fina de corredor ao lado da sala não conta).
    /// </summary>
    private static List<Run> Runs(FloorMap map, IReadOnlyList<Vec2> loop, double[] positions)
    {
        var samples = new List<Sample>();
        var near = new List<int>();
        var covered = new List<(double From, double To)>();
        for (var i = 0; i < loop.Count; i++)
        {
            Vec2 a = loop[i], b = loop[(i + 1) % loop.Count];
            var length = Vec2.Distance(a, b);
            if (length < 1e-6) continue;
            var direction = (b - a) / length;
            var outward = -direction.Perp; // a sala fica do lado Perp

            covered.Clear();
            map.QueryWalls(
                Math.Min(a.X, b.X) - 0.02, Math.Min(a.Y, b.Y) - 0.02,
                Math.Max(a.X, b.X) + 0.02, Math.Max(a.Y, b.Y) + 0.02, near);
            foreach (var index in near)
            {
                var wall = map.Walls[index];
                if (Math.Abs(direction.Cross(wall.Direction)) > 0.02 ||
                    Math.Abs((wall.A - a).Cross(direction)) > 0.012 ||
                    Math.Abs((wall.B - a).Cross(direction)) > 0.012) continue;
                double from = (wall.A - a).Dot(direction), to = (wall.B - a).Dot(direction);
                if (from > to) (from, to) = (to, from);
                from = Math.Max(from, 0);
                to = Math.Min(to, length);
                if (to > from) covered.Add((from, to));
            }
            covered.Sort();
            covered.Add((length, length));

            var free = 0.0;
            foreach (var (from, to) in covered)
            {
                if (from - free > 0.01) SampleSpan(free, from);
                free = Math.Max(free, to);
            }

            void SampleSpan(double from, double to)
            {
                var count = (int)Math.Ceiling((to - from) / SampleStep);
                var half = (to - from) / count / 2;
                for (var k = 0; k < count; k++)
                {
                    var s = from + (2 * k + 1) * half;
                    if (map.IsFloor(a + direction * s + outward * Beyond))
                        samples.Add(new Sample(positions[i] + s, half, positions[i] + from, positions[i] + to, outward));
                }
            }
        }
        if (samples.Count == 0) return [];

        // Junta as amostras vizinhas; o contorno é fechado, então o último trecho pode emendar no primeiro.
        var perimeter = positions[^1];
        var groups = new List<List<Sample>> { new() { samples[0] } };
        for (var i = 1; i < samples.Count; i++)
        {
            Sample previous = samples[i - 1], next = samples[i];
            if (next.Position - next.Half - (previous.Position + previous.Half) > MaxGap) groups.Add([]);
            groups[^1].Add(next);
        }
        if (groups.Count > 1)
        {
            Sample first = groups[0][0], last = groups[^1][^1];
            if (first.Position - first.Half + perimeter - (last.Position + last.Half) <= MaxGap)
            {
                groups[^1].AddRange(groups[0]);
                groups.RemoveAt(0);
            }
        }

        return groups.Select(group =>
        {
            Sample first = group[0], last = group[^1];
            var start = first.Position - first.From <= EndReach ? first.From : first.Position - first.Half;
            var end = last.To - last.Position <= EndReach ? last.To : last.Position + last.Half;
            if (end < start) end += perimeter;
            var outward = group.Aggregate(Vec2.Zero, (sum, s) => sum + s.Outward * s.Half);
            return new Run(start, end, outward.Unit);
        }).ToList();
    }

    /// <summary>O trecho do contorno entre as posições, com os vértices exatos.</summary>
    private static List<Vec2> Polyline(IReadOnlyList<Vec2> loop, double[] positions, Run run)
    {
        var perimeter = positions[^1];
        var points = new List<Vec2> { At(run.Start) };
        for (var lap = 0; lap < 2; lap++)
        {
            for (var i = 0; i < loop.Count; i++)
            {
                var position = positions[i] + lap * perimeter;
                if (position > run.Start + 1e-6 && position < run.End - 1e-6) points.Add(loop[i]);
            }
        }
        points.Add(At(run.End));
        return points;

        Vec2 At(double position)
        {
            position %= perimeter;
            var i = Array.BinarySearch(positions, position);
            if (i < 0) i = ~i - 1;
            i = Math.Clamp(i, 0, loop.Count - 1);
            var length = positions[i + 1] - positions[i];
            return Vec2.Lerp(loop[i], loop[(i + 1) % loop.Count], length < 1e-9 ? 0 : (position - positions[i]) / length);
        }
    }

    /// <summary>
    /// O vão de um trecho candidato, ainda sem saber se o corredor foi riscado à mão, e um ponto logo
    /// depois da boca para descobrir isso; null se o trecho não é um vão.
    /// </summary>
    private static (Opening Opening, Vec2 BeyondMouth)? Examine(FloorMap map, List<Vec2> run, Vec2 outward)
    {
        if (outward == Vec2.Zero) return null;
        var mouth = new Chord(SnapJamb(map, run[0]), SnapJamb(map, run[^1]));
        var width = mouth.Width;
        if (width < MinWidth || width > 1.4 * MaxWidth) return null;
        // Os batentes entram além das pontas do contorno, que ficam: senão a faixa entre a corda e o
        // trecho sairia do contorno da sala e sobraria um fiapo de corredor no meio.
        if (Vec2.Distance(mouth.A, run[0]) > 1e-6) run.Insert(0, mouth.A);
        if (Vec2.Distance(mouth.B, run[^1]) > 1e-6) run.Add(mouth.B);
        var middle = mouth.Middle;

        // Um pedaço de sala saindo para dentro da boca (um dente, uma quina) só é um vão se as paredes
        // dos dois batentes seguem juntas; senão é o corredor dando a volta num canto de sala.
        var along = JambAxis(map, mouth, outward);
        var side = mouth.Normal.Dot(outward) < 0 ? -mouth.Normal : mouth.Normal;
        var bulging = run.Any(p => (p - mouth.A).Dot(side) > Math.Max(0.3, 0.35 * width));
        if (bulging && along is null) return null;

        // Logo depois da boca há um corredor, com a largura e a direção dele.
        Vec2 axis;
        double corridorWidth;
        if (CorridorSection(map, mouth, outward, along) is { } across)
        {
            axis = across.Normal.Dot(outward) < 0 ? -across.Normal : across.Normal;
            corridorWidth = across.Width;
        }
        else if (ShortLink(map, middle, outward) is { } link)
        {
            axis = outward;
            corridorWidth = link.Width;
        }
        else if (!bulging && Fork(map, mouth, outward) is { } branch)
        {
            axis = outward;
            corridorWidth = branch;
        }
        else return null;

        if (bulging && axis.Dot(along!.Value) < 0.9) return null;
        // As paredes que saem dos batentes dizem a direção do corredor melhor que uma seção sozinha,
        // que pode sair torta logo antes de uma curva.
        if (along is { } walls && walls.Dot(outward) >= 0.3) axis = walls;

        // Um corredor quase paralelo à parede, ou uma boca larga demais para ele (a de um corredor
        // torto é mais larga mesmo), é um contato de lado.
        var tilt = axis.Dot(outward);
        if (tilt < 0.3 || width > Math.Max(WidestMouth, 1.2 / tilt) * corridorWidth + 0.35) return null;
        // E um corredor bem mais largo que a boca é um corredor passando, com uma ponta da sala nele.
        if (corridorWidth > WidestCorridor * width + 0.5) return null;
        // Uma boca é quase reta: um trecho que faz uma barriga grande é a própria curva da sala.
        if (run.Any(p => Geo.DistanceToSegment(p, mouth.A, mouth.B) > Math.Max(1, DeepestRun * corridorWidth)))
            return null;
        // Uma boca que dá a volta numa quina da sala só vale com a parede encostada no batente.
        var straight = run.All(p => Geo.DistanceToSegment(p, mouth.A, mouth.B) <= StraightRun);
        if (!OpensIntoRoom(map, mouth, outward, straight ? CornerLedge : FlushLedge) ||
            ClipsCorner(map, middle, axis, corridorWidth)) return null;

        var chord = mouth;
        var square = false;
        var inset = mouth.Direction * Math.Min(0.02, width / 4);
        var clear = !bulging && map.Visible(mouth.A + inset, mouth.B - inset);
        if (width > Oblique * corridorWidth || Math.Abs(mouth.Direction.Dot(axis)) > ObliqueTilt || !clear ||
            !Framed(map, mouth, outward))
        {
            if (Perpendicular(map, middle, axis, corridorWidth) is { } perpendicular &&
                BandFits(perpendicular, run, Math.Min(corridorWidth, perpendicular.Width)))
            {
                chord = perpendicular;
                corridorWidth = Math.Min(corridorWidth, perpendicular.Width);
                square = true;
            }
            else if (!clear) return null;
        }

        // A corda gira de modo que o corredor fique do lado Normal dela, e o trecho acompanha.
        var reference = square ? axis : outward;
        if (chord.Normal.Dot(reference) < 0) chord = new Chord(chord.B, chord.A);
        if (Vec2.Distance(chord.A, run[0]) + Vec2.Distance(chord.B, run[^1]) >
            Vec2.Distance(chord.A, run[^1]) + Vec2.Distance(chord.B, run[0]))
            run.Reverse();

        var toward = chord.Normal;
        // Um toco de poucos décimos com rocha logo atrás não é passagem: a porta não daria em lugar nenhum.
        if (!map.IsFloor(chord.Middle + toward * MinBehind)) return null;
        return (new Opening(chord, toward, corridorWidth, HandDrawn: false, run), middle + outward * 0.35);
    }

    /// <summary>
    /// Se o que fica entre a corda e a boca (que vira piso de sala) é só o canto de uma entrada torta. Uma
    /// faixa maior que isso quer dizer que a corda foi parar além de um entroncamento.
    /// </summary>
    private static bool BandFits(Chord chord, List<Vec2> run, double corridorWidth)
    {
        var straight = Vec2.Distance(chord.A, run[0]) + Vec2.Distance(chord.B, run[^1]) <=
                       Vec2.Distance(chord.A, run[^1]) + Vec2.Distance(chord.B, run[0]);
        List<Vec2> band = straight ? [chord.A, .. run, chord.B] : [chord.B, .. run, chord.A];
        return Math.Abs(Geo.SignedArea(band)) <= BandShare * corridorWidth * corridorWidth + BandSlack;
    }

    /// <summary>
    /// A seção mais estreita do corredor logo depois da boca. Procura reto para fora e também pela
    /// direção das paredes que saem dos batentes; numa entrada torta e larga, mais para dentro dele.
    /// </summary>
    private static Chord? CorridorSection(FloorMap map, Chord mouth, Vec2 outward, Vec2? jambAxis)
    {
        var middle = mouth.Middle;
        Chord? best = null;
        Probe(outward, [0.35]);
        // O caso comum: um corredor reto, da largura da boca e atravessado nela.
        if (best is { } plain && Math.Abs(plain.Width - mouth.Width) < 0.05 &&
            Math.Abs(plain.Normal.Dot(outward)) > 0.998) return best;
        Probe(outward, [0.6, 0.85]);
        if (jambAxis is { } along)
        {
            // Quanto a boca torta avança no corredor: antes disso a seção ainda entra na sala.
            var reach = mouth.Width / 2 * Math.Abs(mouth.Direction.Dot(along));
            if (along.Dot(outward) < 0.98) Probe(along, [0.35, 0.6, 0.85]);
            if (reach > 0.3) Probe(along, [reach + 0.35, reach + 0.65]);
        }
        return best;

        void Probe(Vec2 direction, ReadOnlySpan<double> depths)
        {
            foreach (var depth in depths)
            {
                if (map.CrossSection(middle + direction * depth, MaxWidth) is { } found &&
                    Math.Abs(found.Normal.Dot(direction)) > 0.7 &&
                    (best is null || found.Width < best.Value.Width) && !CrossesRoom(map, found))
                    best = found;
            }
        }
    }

    /// <summary>A direção das paredes do corredor que saem das pontas da boca; null se não concordarem.</summary>
    private static Vec2? JambAxis(FloorMap map, Chord mouth, Vec2 outward)
    {
        Vec2? first = null;
        var sum = Vec2.Zero;
        foreach (var jamb in (ReadOnlySpan<Vec2>)[mouth.A, mouth.B])
        {
            Vec2? side = null;
            var longest = 0.2;
            foreach (var index in map.WallsNear(jamb, 0.05))
            {
                var wall = map.Walls[index];
                foreach (var (from, to) in (ReadOnlySpan<(Vec2, Vec2)>)[(wall.A, wall.B), (wall.B, wall.A)])
                {
                    var direction = (to - from).Unit;
                    var length = Vec2.Distance(from, to);
                    if (Vec2.Distance(from, jamb) > 0.05 || direction.Dot(outward) < 0.25 || length <= longest)
                        continue;
                    side = direction;
                    longest = length;
                }
            }
            if (side is not { } found) continue;
            if (first is { } other && other.Dot(found) < 0.85) return null;
            first ??= found;
            sum += found;
        }
        return first is null ? null : sum.Unit;
    }

    /// <summary>
    /// Um corredor que só corta um canto: seguindo reto para dentro da sala, ele logo sai de novo, e de
    /// um dos lados do caminho quase não há sala.
    /// </summary>
    private static bool ClipsCorner(FloorMap map, Vec2 middle, Vec2 axis, double corridorWidth)
    {
        var reach = 2 * corridorWidth + 2;
        for (var depth = 0.3; depth <= reach; depth += 0.1)
        {
            var p = middle - axis * depth;
            if (map.IsRoom(p)) continue;
            if (!map.IsFloor(p)) return false;

            var center = middle - axis * (depth / 2);
            var aside = axis.Perp * (corridorWidth / 2 + 0.95);
            return !map.IsRoom(center + aside) || !map.IsRoom(center - aside);
        }
        return false;
    }

    /// <summary>Se a seção passa por dentro de uma sala: então não é a largura de um corredor.</summary>
    private static bool CrossesRoom(FloorMap map, Chord section)
    {
        for (var i = 1; i <= 9; i += 2)
            if (map.IsRoom(Vec2.Lerp(section.A, section.B, i / 10.0))) return true;
        return false;
    }

    /// <summary>A ponta do trecho vai para a quina de parede ali do lado, ou para a parede.</summary>
    private static Vec2 SnapJamb(FloorMap map, Vec2 end)
    {
        var best = end;
        var distance = JambSnap;
        foreach (var index in map.WallsNear(end, JambSnap))
        {
            var wall = map.Walls[index];
            foreach (var corner in (ReadOnlySpan<Vec2>)[wall.A, wall.B])
            {
                var d = Vec2.Distance(end, corner);
                if (d >= distance) continue;
                best = corner;
                distance = d;
            }
        }
        if (distance < JambSnap) return best;
        return map.NearestWall(end, JambSnap) is { } hit ? hit.Point : end;
    }

    /// <summary>Um corredor tão curto que logo acaba em outra sala, com paredes dos dois lados.</summary>
    private static Chord? ShortLink(FloorMap map, Vec2 middle, Vec2 outward)
    {
        for (var gap = 0.1; gap <= 1.6; gap += 0.05)
        {
            var p = middle + outward * gap;
            if (!map.IsFloor(p)) return null;
            if (!map.IsRoom(p)) continue;

            var center = middle + outward * (gap / 2);
            var u = outward.Perp;
            if (map.Raycast(center, u, MaxWidth) is not { } first ||
                map.Raycast(center, -u, MaxWidth - first.Distance) is not { } second ||
                first.Inward.Dot(-u) < 0.7 || second.Inward.Dot(u) < 0.7) return null;
            return new Chord(first.Point, second.Point);
        }
        return null;
    }

    /// <summary>
    /// Dois corredores estreitos que se juntam num V logo antes da sala: a boca é uma só. Há uma cunha
    /// de rocha logo atrás dela e, um pouco além da ponta, um corredor de cada lado.
    /// </summary>
    /// <returns>A largura do braço mais estreito; null se não for um V.</returns>
    private static double? Fork(FloorMap map, Chord mouth, Vec2 outward)
    {
        var middle = mouth.Middle;
        if (mouth.Width > ForkMouth || !map.IsFloor(middle + outward * 0.05) ||
            map.Raycast(middle + outward * 0.05, outward, ForkTip) is not { } tip) return null;
        var past = tip.Point + outward * 0.6;
        if (map.IsFloor(past)) return null; // não é uma cunha: só um dente ou um pilar fino

        var narrowest = double.MaxValue;
        foreach (var side in (ReadOnlySpan<double>)[-1, 1])
        {
            double? found = null;
            for (var aside = 0.1; aside <= 1.6 && found is null; aside += 0.1)
            {
                var p = past + outward.Perp * (side * aside);
                if (!map.IsFloor(p)) continue;
                if (map.CrossSection(p + outward.Perp * (side * 0.15), MaxWidth) is { } section &&
                    section.Width >= MinWidth && section.Width <= ForkBranch &&
                    Math.Abs(section.Normal.Dot(outward)) > 0.7 && !CrossesRoom(map, section))
                    found = section.Width;
            }
            if (found is not { } width) return null;
            narrowest = Math.Min(narrowest, width);
        }
        return narrowest;
    }

    /// <summary>
    /// Do lado de dentro a sala precisa ser mais larga que a boca, para os dois lados: um corredor
    /// que só passa rente não conta. Numa boca perto de um canto, vale um lado só, se do outro a
    /// parede de lado da sala vem logo depois do batente (encostada nele ou com um degrau curto).
    /// </summary>
    /// <param name="maxLedge">Quão longe do batente a parede de lado pode estar, nesse caso.</param>
    private static bool OpensIntoRoom(FloorMap map, Chord mouth, Vec2 outward, double maxLedge)
    {
        var direction = mouth.Direction;
        var inside = mouth.Middle - outward * InsideDepth;
        var half = mouth.Width / 2 + 0.35;
        bool plus = map.IsRoom(inside + direction * half), minus = map.IsRoom(inside - direction * half);
        if (plus && minus) return true;
        if ((!plus && !minus) || !map.IsRoom(inside) || Math.Abs(direction.Dot(outward)) > 0.35) return false;

        var side = plus ? -1.0 : 1.0; // o lado que falhou
        var jamb = side > 0 ? mouth.B : mouth.A;
        var away = direction * side;
        // A parede de lado segue reta para dentro da sala, na direção da passagem.
        var ledge = double.NaN;
        foreach (var depth in (ReadOnlySpan<double>)[0.35, InsideDepth])
        {
            var q = jamb - outward * depth - away * 0.2;
            if (!map.IsRoom(q) || map.Raycast(q, away, 0.2 + maxLedge) is not { } wall ||
                wall.Inward.Dot(-away) < 0.94 || Math.Abs(wall.Distance - ledge) > 0.12) return false;
            ledge = wall.Distance;
        }
        return true;
    }

    /// <summary>
    /// Atrás de cada ponta da corda há rocha, onde os batentes se apoiam: de um dos lados da linha
    /// (num mapa em grade o corredor pode virar logo na boca, e a rocha fica do lado da sala).
    /// </summary>
    private static bool Framed(FloorMap map, Chord chord, Vec2 outward)
    {
        var direction = chord.Direction;
        bool Backed(Vec2 beyond) => !map.IsFloor(beyond + outward * 0.04) || !map.IsFloor(beyond - outward * 0.04);
        return Backed(chord.A - direction * FrameDepth) && Backed(chord.B + direction * FrameDepth);
    }

    /// <summary>
    /// A primeira seção atravessada no corredor, saindo da sala, que está toda fora dela, tem a largura
    /// do corredor e rocha atrás dos dois batentes.
    /// </summary>
    private static Chord? Perpendicular(FloorMap map, Vec2 start, Vec2 axis, double corridorWidth)
    {
        for (var step = 0; step <= 25; step++)
        {
            var depth = step * 0.1;
            if (!map.IsFloor(start + axis * depth)) break;
            if (SquareAt(depth) is not { } found) continue;

            // O mais perto possível da sala.
            for (var back = 3; back >= 1; back--)
                if (depth - back * 0.025 >= 0 && SquareAt(depth - back * 0.025) is { } earlier)
                    return earlier;
            return found;
        }
        return null;

        Chord? SquareAt(double depth)
        {
            var center = start + axis * depth;
            var u = axis.Perp;
            var reach = 1.25 * corridorWidth + 0.3;
            if (map.Raycast(center, u, reach) is not { } first ||
                map.Raycast(center, -u, reach) is not { } second) return null;
            var width = first.Distance + second.Distance;
            if (width < MinWidth || width > 1.2 * corridorWidth + 0.12 || first.Inward.Dot(-u) < 0.7 ||
                second.Inward.Dot(u) < 0.7 || first.Inward.Dot(second.Inward) > -0.75) return null;

            var chord = new Chord(second.Point, first.Point);
            for (var i = 1; i <= 9; i += 2)
                if (map.IsRoom(Vec2.Lerp(chord.A, chord.B, i / 10.0) + axis * 0.02)) return null;
            return Framed(map, chord, axis) ? chord : null;
        }
    }

    /// <summary>
    /// Dois pedaços do mesmo vão (a mesma boca vista duas vezes) viram um só, e de duas cordas que se
    /// cruzam (um nicho entre salas) fica a mais estreita.
    /// </summary>
    private static void AddUnique(List<Opening> openings, Dictionary<(int, int), List<int>> found, Opening opening)
    {
        var chord = opening.Chord;
        var middle = chord.Middle;
        var (column, row) = ((int)Math.Floor(middle.X), (int)Math.Floor(middle.Y));
        for (var y = row - CrossingCells; y <= row + CrossingCells; y++)
        {
            for (var x = column - CrossingCells; x <= column + CrossingCells; x++)
            {
                if (!found.TryGetValue((x, y), out var here)) continue;
                foreach (var i in here)
                {
                    var other = openings[i].Chord;
                    var twice = Vec2.Distance(other.Middle, middle) < 0.45 &&
                                Math.Abs(other.Direction.Dot(chord.Direction)) >= 0.9;
                    if (!twice && !Geo.SegmentsCross(other.A, other.B, chord.A, chord.B)) continue;
                    if (chord.Width < other.Width) openings[i] = opening;
                    return;
                }
            }
        }
        if (!found.TryGetValue((column, row), out var list)) found[(column, row)] = list = [];
        list.Add(openings.Count);
        openings.Add(opening);
    }
}
