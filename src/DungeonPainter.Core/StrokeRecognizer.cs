namespace DungeonPainter.Core;

/// <summary>Um ponto de um traço à mão livre, em células (com fração).</summary>
public readonly record struct StrokePoint(double X, double Y);

public enum StrokeKind
{
    /// <summary>Pequeno demais para significar algo, como um clique.</summary>
    None,
    Room,
    Corridor,
}

/// <param name="Points">O contorno da sala ou a linha do corredor, já sem o tremor da mão.</param>
public sealed record RecognizedStroke(StrokeKind Kind, IReadOnlyList<StrokePoint> Points);

/// <summary>
/// Entende um desenho à mão livre, sem o usuário dizer o que está desenhando:
/// um contorno fechado é uma sala, uma área rabiscada também, e um risco aberto é um corredor.
/// A forma desenhada é mantida; só o tremor é tirado, e o que é quase reto fica reto.
/// </summary>
public static class StrokeRecognizer
{
    private const double MinLength = 1.2;
    private const double MinRoomSide = 2.5;

    // Contorno: as pontas quase se encontram e o traço cerca uma área de verdade.
    private const double ClosingGap = 2.5;
    private const double ClosingGapOfLength = 0.15;
    private const double MinEnclosedOfBox = 0.3;
    private const double MinEnclosedArea = 6;

    // Rabisco: bem mais comprido que a volta por fora dele, e cobrindo boa parte do espaço.
    // Um contorno, mesmo recortado, não passa muito do comprimento dessa volta.
    private const double ScribbleOfHull = 1.6;
    private const double ScribbleCoverage = 0.35;

    // Vira retângulo o que preenche bem o seu retângulo (um círculo preenche uns 79%) e quase
    // não se afasta dos lados dele.
    private const double RectangleFill = 0.82;
    private const double RectangleSlack = 0.9;          // células
    private const double RectangleSlackOfSide = 0.07;   // nas salas grandes, a folga cresce junto
    private const double RectanglePoints = 0.93;        // fração dos pontos que precisa estar perto dos lados
    private const double Spacing = 0.25;                // o contorno é reamostrado a esta distância

    private const double OutlineTolerance = 0.4;
    private const double CorridorTolerance = 0.9;
    private const double AxisSnap = 0.36;        // corredor: até uns 20 graus vira horizontal ou vertical
    private const double OutlineAxisSnap = 0.11; // contorno: só o que está a uns 6 graus
    private const double GentleTurn = 40;        // graus; curvas suaves são arredondadas, quinas ficam
    private const double SharpTurn = 65;         // no contorno de sala, daqui para cima é sempre quina
    // Quina de verdade no próprio traço: virar tanto assim em uns 3/4 de célula para cada lado.
    private const double CornerTurn = 33;
    private const int CornerArm = 3;             // em amostras de Spacing
    private const int CornerSearch = 3;          // a ponta simplificada pode cair a tantas amostras da quina
    private const double Reach = 3.5;            // quanto a ponta de um corredor procura o que ligar

    // Ao fechar um contorno a mão passa do começo: a sobra, procurada nas pontas do traço, é cortada.
    private const double OvershootShare = 0.2;   // fração do traço, em cada ponta
    private const double MinOvershootSpan = 3;   // mas pelo menos estas células (e no máximo um terço)
    private const double NearMiss = 1.0;         // passar a menos disto do começo conta como fechar
    private const double MinTail = 0.4;          // sobra menor que isto não faz gancho
    // Só sai o que é mesmo sobra: pontas curtas, ou que cercam bem pouco. Uma câmara ligada por um
    // gargalo que o traço cruzou fica.
    private const double ShortTail = 3;          // sobra deste comprimento sai sempre
    private const double LeftoverShare = 0.1;    // uma mais comprida só se cercar menos que esta fração da sala...
    // ...e menos que MinEnclosedArea (uma área do tamanho de uma sala é de propósito)

    /// <param name="isFloor">Diz se há chão num ponto do desenho atual, para ligar pontas de corredor.</param>
    /// <param name="lineOnly">O traço é sempre um corredor, mesmo fechado ou rabiscado.</param>
    public static RecognizedStroke Recognize(
        IReadOnlyList<StrokePoint> stroke, Func<StrokePoint, bool>? isFloor = null, bool lineOnly = false)
    {
        var nothing = new RecognizedStroke(StrokeKind.None, []);
        if (stroke.Count < 2) return nothing;

        var length = Length(stroke);
        if (length < MinLength) return nothing;

        double minX = stroke.Min(p => p.X), maxX = stroke.Max(p => p.X);
        double minY = stroke.Min(p => p.Y), maxY = stroke.Max(p => p.Y);
        double width = maxX - minX, height = maxY - minY;

        if (!lineOnly && Math.Min(width, height) >= MinRoomSide)
        {
            var hull = Hull(stroke);
            if (hull.Count >= 3 && length >= ScribbleOfHull * Length([.. hull, hull[0]]) &&
                Coverage(stroke, minX, minY, maxX, maxY) >= ScribbleCoverage)
                return new RecognizedStroke(StrokeKind.Room, CleanOutline(hull));

            var area = Area(stroke);
            var closed = Distance(stroke[0], stroke[^1]) <= Math.Max(ClosingGap, ClosingGapOfLength * length);
            if (closed && area >= MinEnclosedArea && area >= MinEnclosedOfBox * width * height)
                return new RecognizedStroke(StrokeKind.Room, CleanOutline(stroke));
        }

        return new RecognizedStroke(StrokeKind.Corridor, CleanLine(stroke, isFloor ?? (_ => false)));
    }

    // ---------- Sala ----------

    private static List<StrokePoint> CleanOutline(IReadOnlyList<StrokePoint> stroke)
    {
        var outline = TrimOvershoot(stroke);
        var dense = Resample(outline);
        if (TryRectangle(dense, Area(outline)) is { } rectangle) return rectangle;

        var corners = Simplify(outline, OutlineTolerance);
        // As duas pontas do traço são o mesmo canto.
        if (corners.Count > 3 && Distance(corners[0], corners[^1]) < 1.5) corners.RemoveAt(corners.Count - 1);
        // Num círculo pequeno a simplificação deixa uns 8 vértices que viram 45 a 55 graus, e ele virava
        // um octógono: o que é quina se decide no traço, não no polígono simplificado.
        var real = corners.Select(c => IsCorner(dense, c)).ToList();

        for (var i = 0; i < corners.Count; i++)
        {
            var j = (i + 1) % corners.Count;
            double dx = corners[j].X - corners[i].X, dy = corners[j].Y - corners[i].Y;
            // Só o lado que sai de uma quina é uma parede reta: numa curva, endireitar uma corda dela achata
            // o círculo e cria uma quina onde não havia.
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) < 2 || (!real[i] && !real[j])) continue;
            if (Math.Abs(dx) <= OutlineAxisSnap * Math.Abs(dy))
            {
                var x = (corners[i].X + corners[j].X) / 2;
                corners[i] = corners[i] with { X = x };
                corners[j] = corners[j] with { X = x };
            }
            else if (Math.Abs(dy) <= OutlineAxisSnap * Math.Abs(dx))
            {
                var y = (corners[i].Y + corners[j].Y) / 2;
                corners[i] = corners[i] with { Y = y };
                corners[j] = corners[j] with { Y = y };
            }
        }

        var sharp = corners.Where((_, i) => real[i]).ToHashSet();
        return Round(Round(Round(corners, closed: true, sharp), closed: true, sharp), closed: true, sharp);
    }

    /// <summary>Se o traço (reamostrado, fechado) vira de repente junto do ponto.</summary>
    private static bool IsCorner(IReadOnlyList<StrokePoint> dense, StrokePoint at)
    {
        var nearest = 0;
        for (var i = 1; i < dense.Count; i++)
            if (Distance(dense[i], at) < Distance(dense[nearest], at)) nearest = i;

        StrokePoint Sample(int i) => dense[(i % dense.Count + dense.Count) % dense.Count];
        for (var k = -CornerSearch; k <= CornerSearch; k++)
            if (TurnDegrees(Sample(nearest + k - CornerArm), Sample(nearest + k), Sample(nearest + k + CornerArm)) >=
                CornerTurn)
                return true;
        return false;
    }

    private static double TurnDegrees(StrokePoint a, StrokePoint p, StrokePoint b) => Math.Abs(Math.IEEERemainder(
        Math.Atan2(b.Y - p.Y, b.X - p.X) - Math.Atan2(p.Y - a.Y, p.X - a.X), 2 * Math.PI)) * 180 / Math.PI;

    /// <summary>
    /// Corta o que sobra depois que o contorno fecha. Se o fim cruza o começo, fica a volta que o
    /// cruzamento fecha; se passa rente ao começo e segue adiante (ou o começo passa do fim), a ponta
    /// que sobra sai. Sem isso ela viraria um gancho na parede. Uma parte grande do desenho nunca sai:
    /// aí o traço fica inteiro.
    /// </summary>
    internal static IReadOnlyList<StrokePoint> TrimOvershoot(IReadOnlyList<StrokePoint> stroke)
    {
        if (stroke.Count < 4) return stroke;
        var along = new double[stroke.Count];
        for (var i = 1; i < stroke.Count; i++) along[i] = along[i - 1] + Distance(stroke[i - 1], stroke[i]);
        var length = along[^1];
        var span = Math.Min(length / 3, Math.Max(MinOvershootSpan, OvershootShare * length));

        // Os cruzamentos entre o começo e o fim; vale o que fecha a maior área.
        List<StrokePoint>? closed = null;
        var largest = 0.0;
        for (var i = 0; i + 1 < stroke.Count && along[i] <= span; i++)
        {
            for (var j = stroke.Count - 2; j > i + 1 && along[j + 1] >= length - span; j--)
            {
                if (!Geo.TryIntersect(stroke[i], stroke[i + 1], stroke[j], stroke[j + 1], out var t, out var u))
                    continue;
                var crossing = Vec2.Lerp(stroke[i], stroke[i + 1], t).ToStrokePoint();
                var loop = new List<StrokePoint> { crossing };
                for (var k = i + 1; k <= j; k++) loop.Add(stroke[k]);
                var area = Area(loop);
                if (area <= largest + 1e-9) continue;

                // Sai o que vem depois do cruzamento e o que vem antes dele.
                var head = along[i] + t * (along[i + 1] - along[i]);
                var tail = length - along[j] - u * (along[j + 1] - along[j]);
                var leftover = new List<StrokePoint> { crossing };
                leftover.AddRange(stroke.Skip(j + 1));
                leftover.AddRange(stroke.Take(i + 1));
                if (!IsLeftover(Math.Max(head, tail), leftover, area)) continue;
                closed = loop;
                largest = area;
            }
        }
        if (closed is not null) return closed;

        // O fim passa rente ao começo e segue adiante; depois, o mesmo do lado do começo.
        var trimmed = TrimTail(stroke, span);
        var reversed = TrimTail(trimmed.Reverse().ToList(), span);
        return reversed.Reverse().ToList();
    }

    /// <summary>Se o que se quer cortar é só a sobra de quem fechou o contorno.</summary>
    private static bool IsLeftover(double longest, IReadOnlyList<StrokePoint> cutOff, double kept)
    {
        if (longest <= ShortTail) return true;
        var area = Area(cutOff);
        return area < MinEnclosedArea && area < LeftoverShare * kept;
    }

    private static IReadOnlyList<StrokePoint> TrimTail(IReadOnlyList<StrokePoint> stroke, double span)
    {
        var start = stroke[0];
        var closest = NearMiss;
        (int Segment, StrokePoint Point, double After)? passing = null;
        var after = 0.0; // quanto do traço vem depois do ponto
        for (var j = stroke.Count - 2; j >= 2 && after <= span; j--)
        {
            var (point, t) = Geo.ClosestOnSegment(start, stroke[j], stroke[j + 1]);
            var segment = Distance(stroke[j], stroke[j + 1]);
            var d = Vec2.Distance(start, point);
            if (d < closest && after + (1 - t) * segment >= MinTail && Distance(stroke[^1], start) > d + 0.3)
            {
                closest = d;
                passing = (j, point.ToStrokePoint(), after + (1 - t) * segment);
            }
            after += segment;
        }
        if (passing is not { } cut) return stroke;
        var kept = stroke.Take(cut.Segment + 1).Append(cut.Point).ToList();
        var removed = stroke.Skip(cut.Segment + 1).Prepend(cut.Point).ToList();
        return IsLeftover(cut.After, removed, Area(kept)) ? kept : stroke;
    }

    /// <summary>O retângulo que o contorno queria ser, ou null se ele tem outro formato.</summary>
    private static List<StrokePoint>? TryRectangle(IReadOnlyList<StrokePoint> points, double area)
    {
        double minX = points.Min(p => p.X), maxX = points.Max(p => p.X);
        double minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
        if (area < RectangleFill * (maxX - minX) * (maxY - minY)) return null;

        // Cada ponto vai para o lado mais próximo: esquerda, direita, cima ou baixo.
        List<double>[] sides = [[], [], [], []];
        var slack = Math.Max(RectangleSlack, RectangleSlackOfSide * Math.Min(maxX - minX, maxY - minY));
        var near = 0;
        foreach (var p in points)
        {
            double[] distances = [p.X - minX, maxX - p.X, p.Y - minY, maxY - p.Y];
            var side = Array.IndexOf(distances, distances.Min());
            sides[side].Add(side < 2 ? p.X : p.Y);
            if (distances[side] <= slack) near++;
        }
        if (near < RectanglePoints * points.Count || sides.Any(s => s.Count == 0)) return null;

        // A mediana de cada lado ignora o tremor. O resultado encaixa nos quadrados do mapa pronto.
        double Edge(int side) => Math.Round(sides[side].Order().ElementAt(sides[side].Count / 2));
        double left = Edge(0), right = Math.Max(left + 2, Edge(1));
        double top = Edge(2), bottom = Math.Max(top + 2, Edge(3));
        return [new(left, top), new(right, top), new(right, bottom), new(left, bottom)];
    }

    /// <summary>Pontos igualmente espaçados pelo contorno fechado: um mouse rápido deixa buracos.</summary>
    private static List<StrokePoint> Resample(IReadOnlyList<StrokePoint> outline)
    {
        var points = new List<StrokePoint>();
        for (var i = 0; i < outline.Count; i++)
        {
            StrokePoint a = outline[i], b = outline[(i + 1) % outline.Count];
            var steps = Math.Max(1, (int)Math.Round(Distance(a, b) / Spacing));
            for (var s = 0; s < steps; s++)
                points.Add(new StrokePoint(a.X + (b.X - a.X) * s / steps, a.Y + (b.Y - a.Y) * s / steps));
        }
        return points;
    }

    // ---------- Corredor ----------

    private static List<StrokePoint> CleanLine(IReadOnlyList<StrokePoint> stroke, Func<StrokePoint, bool> isFloor)
    {
        var line = Simplify(stroke, CorridorTolerance);

        // Trechos quase retos ficam retos e no meio de uma fileira de quadrados.
        for (var i = 1; i < line.Count; i++)
        {
            double dx = line[i].X - line[i - 1].X, dy = line[i].Y - line[i - 1].Y;
            if (Math.Abs(dx) <= AxisSnap * Math.Abs(dy))
            {
                var x = Math.Floor(line[i - 1].X) + 0.5;
                line[i - 1] = line[i - 1] with { X = x };
                line[i] = line[i] with { X = x };
            }
            else if (Math.Abs(dy) <= AxisSnap * Math.Abs(dx))
            {
                var y = Math.Floor(line[i - 1].Y) + 0.5;
                line[i - 1] = line[i - 1] with { Y = y };
                line[i] = line[i] with { Y = y };
            }
        }

        // Quem risca de uma sala a outra costuma parar um pouco antes: a ponta completa o caminho.
        if (line.Count >= 2)
        {
            line[0] = Extend(line[0], line[1], isFloor);
            line[^1] = Extend(line[^1], line[^2], isFloor);
        }
        return Round(Round(Round(line, closed: false), closed: false), closed: false);
    }

    /// <summary>Se houver chão logo adiante da ponta, estica a linha até entrar nele.</summary>
    private static StrokePoint Extend(StrokePoint end, StrokePoint before, Func<StrokePoint, bool> isFloor)
    {
        var distance = Distance(before, end);
        if (distance < 0.01 || isFloor(end)) return end;
        double dx = (end.X - before.X) / distance, dy = (end.Y - before.Y) / distance;

        for (var step = 0.25; step <= Reach; step += 0.25)
        {
            var probe = new StrokePoint(end.X + dx * step, end.Y + dy * step);
            if (isFloor(probe)) return new StrokePoint(probe.X + dx * 0.5, probe.Y + dy * 0.5);
        }
        return end;
    }

    // ---------- Geometria ----------

    /// <summary>Arredonda as curvas suaves cortando o canto (Chaikin); as quinas continuam vivas.</summary>
    /// <param name="corners">
    /// No contorno de sala, os vértices onde o próprio traço vira de repente: entre as viradas suaves e as
    /// fechadas, só eles ficam vivos. Null (corredores) = decide só a virada.
    /// </param>
    private static List<StrokePoint> Round(List<StrokePoint> points, bool closed, HashSet<StrokePoint>? corners = null)
    {
        if (points.Count < 3) return points;

        var result = new List<StrokePoint>(points.Count * 2);
        for (var i = 0; i < points.Count; i++)
        {
            if (!closed && (i == 0 || i == points.Count - 1))
            {
                result.Add(points[i]);
                continue;
            }

            StrokePoint a = points[(i - 1 + points.Count) % points.Count], p = points[i],
                b = points[(i + 1) % points.Count];
            var turn = TurnDegrees(a, p, b);
            var keep = corners is null
                ? turn is < 4 or > GentleTurn
                : turn is < 4 or > SharpTurn || (turn > GentleTurn && corners.Contains(p));
            if (keep)
            {
                result.Add(p);
                continue;
            }
            result.Add(new StrokePoint(p.X + (a.X - p.X) * 0.25, p.Y + (a.Y - p.Y) * 0.25));
            result.Add(new StrokePoint(p.X + (b.X - p.X) * 0.25, p.Y + (b.Y - p.Y) * 0.25));
        }
        return result;
    }

    internal static double Distance(StrokePoint a, StrokePoint b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static double Length(IReadOnlyList<StrokePoint> points)
    {
        var length = 0.0;
        for (var i = 1; i < points.Count; i++) length += Distance(points[i - 1], points[i]);
        return length;
    }

    /// <summary>Área do polígono formado ligando a última ponta à primeira.</summary>
    private static double Area(IReadOnlyList<StrokePoint> polygon)
    {
        var sum = 0.0;
        for (var i = 0; i < polygon.Count; i++)
        {
            StrokePoint a = polygon[i], b = polygon[(i + 1) % polygon.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(sum) / 2;
    }

    /// <summary>Fração das células do retângulo do traço por onde ele passa.</summary>
    private static double Coverage(
        IReadOnlyList<StrokePoint> stroke, double minX, double minY, double maxX, double maxY)
    {
        var cells = new HashSet<(int, int)>();
        for (var i = 1; i < stroke.Count; i++)
        {
            StrokePoint a = stroke[i - 1], b = stroke[i];
            var steps = Math.Max(1, (int)Math.Ceiling(Distance(a, b) * 3));
            for (var s = 0; s <= steps; s++)
            {
                var t = (double)s / steps;
                cells.Add(((int)Math.Floor(a.X + (b.X - a.X) * t), (int)Math.Floor(a.Y + (b.Y - a.Y) * t)));
            }
        }
        var box = (Math.Floor(maxX) - Math.Floor(minX) + 1) * (Math.Floor(maxY) - Math.Floor(minY) + 1);
        return cells.Count / box;
    }

    /// <summary>O contorno por fora de um conjunto de pontos (envoltória convexa).</summary>
    internal static List<StrokePoint> Hull(IReadOnlyList<StrokePoint> points)
    {
        var sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (sorted.Count < 3) return sorted;

        static double Turn(StrokePoint o, StrokePoint a, StrokePoint b) =>
            (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

        static List<StrokePoint> Half(IEnumerable<StrokePoint> ordered)
        {
            var half = new List<StrokePoint>();
            foreach (var p in ordered)
            {
                while (half.Count >= 2 && Turn(half[^2], half[^1], p) <= 0) half.RemoveAt(half.Count - 1);
                half.Add(p);
            }
            half.RemoveAt(half.Count - 1);
            return half;
        }

        var hull = Half(sorted);
        hull.AddRange(Half(Enumerable.Reverse(sorted)));
        return hull;
    }

    /// <summary>Ramer-Douglas-Peucker: remove os pontos que mal se afastam da reta entre os vizinhos.</summary>
    internal static List<StrokePoint> Simplify(IReadOnlyList<StrokePoint> stroke, double tolerance)
    {
        var keep = new bool[stroke.Count];
        keep[0] = keep[^1] = true;

        var pending = new Stack<(int First, int Last)>();
        pending.Push((0, stroke.Count - 1));
        while (pending.TryPop(out var range))
        {
            var (first, last) = range;
            var farthest = -1;
            var distance = tolerance;
            for (var i = first + 1; i < last; i++)
            {
                var d = DistanceToSegment(stroke[i], stroke[first], stroke[last]);
                if (d <= distance) continue;
                farthest = i;
                distance = d;
            }
            if (farthest < 0) continue;
            keep[farthest] = true;
            pending.Push((first, farthest));
            pending.Push((farthest, last));
        }

        return stroke.Where((_, i) => keep[i]).ToList();
    }

    private static double DistanceToSegment(StrokePoint p, StrokePoint a, StrokePoint b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var lengthSquared = dx * dx + dy * dy;
        var t = lengthSquared == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSquared, 0, 1);
        return Distance(p, new StrokePoint(a.X + t * dx, a.Y + t * dy));
    }
}
