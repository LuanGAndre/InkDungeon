namespace DungeonPainter.Core;

/// <summary>
/// Endireita um trecho: o que foi pintado quase em linha reta fica reto de verdade (alinhado ao eixo
/// da sala quando a intenção é clara), curvas ficam como foram desenhadas e as quinas se fecham.
/// Nenhuma barra sai a mais de 0,3 de onde foi pintada.
/// </summary>
internal static class BarrierStraighten
{
    /// <summary>Quanto uma barra pode ficar longe de onde foi pintada.</summary>
    public const double Budget = 0.3;

    private const double CornerTurn = 30;  // virou isto ou mais num poste: é uma quina
    private const double HalfWidth = 0.2;  // um trecho reto cabe numa faixa com esta meia largura
    private const double NetTurn = 20;     // ...e não muda de rumo mais que isto do começo ao fim
    private const double AxisSnap = 10;    // perto assim do eixo da sala, fica no eixo

    // Crisp: cada elo, como foi pintado, já seguia o rumo da reta.
    private sealed record Line(Vec2 Point, Vec2 Direction, List<int> Members, bool OnAxis, bool Crisp)
    {
        public Vec2 Project(Vec2 p) => Point + Direction * (p - Point).Dot(Direction);
    }

    /// <summary>
    /// As posições arrumadas, na ordem. <c>Index</c> é a posição do ponto de entrada, ou -1 num
    /// poste novo posto numa quina.
    /// </summary>
    public static List<(Vec2 At, int Index)> Beautify(
        BarrierFloor floor, IReadOnlyList<Vec2> p, IReadOnlyList<bool> held, bool closed)
    {
        var n = p.Count;
        var lines = FindLines(floor, p, held, closed);
        var output = p.ToArray();

        var linesAt = Enumerable.Range(0, n).Select(_ => new List<Line>()).ToArray();
        foreach (var line in lines)
            foreach (var i in line.Members)
                linesAt[i].Add(line);

        for (var i = 0; i < n; i++)
        {
            if (held[i] || linesAt[i].Count == 0) continue;
            if (linesAt[i].Count == 1)
            {
                output[i] = linesAt[i][0].Project(p[i]);
                continue;
            }
            Line a = linesAt[i][0], b = linesAt[i][1];
            if (Geo.LineIntersection(a.Point, a.Direction, b.Point, b.Direction) is { } corner &&
                Vec2.Distance(corner, p[i]) <= Budget)
                output[i] = corner;
            else
            {
                Vec2 onA = a.Project(p[i]), onB = b.Project(p[i]);
                output[i] = Vec2.Distance(onA, p[i]) <= Vec2.Distance(onB, p[i]) ? onA : onB;
            }
        }

        // Quinas que o arraste "pulou": dois trechos retos ligados por um elo.
        var inserted = new List<(int After, Vec2 At)>();
        var count = closed ? n : n - 1;
        for (var i = 0; i < count; i++)
        {
            var j = (i + 1) % n;
            if (linesAt[i].Any(linesAt[j].Contains)) continue;
            var before = (i + n - 1) % n;
            var after = (j + 1) % n;
            var a = linesAt[i].FirstOrDefault(l => l.Members.Contains(before));
            var b = linesAt[j].FirstOrDefault(l => l.Members.Contains(after));
            if (a is null || b is null || a == b) continue;
            var turn = BarrierMath.AngleBetween(a.Direction, b.Direction);
            if (turn is < 40 or > 140) continue;
            if (Geo.LineIntersection(a.Point, a.Direction, b.Point, b.Direction) is not { } x) continue;
            // A quina fica à frente do primeiro trecho e antes do segundo.
            if ((x - output[before]).Dot(a.Direction) < 0.25 || (output[after] - x).Dot(b.Direction) < 0.25) continue;

            if (!held[i] && Vec2.Distance(x, p[i]) <= Budget) output[i] = x;
            else if (!held[j] && Vec2.Distance(x, p[j]) <= Budget) output[j] = x;
            else if (RightAngle(a, b, turn) && Vec2.Distance(x, p[i]) <= 0.95 && Vec2.Distance(x, p[j]) <= 0.95)
                inserted.Add((i, x)); // o canto vivo de um retângulo ganha um poste
        }

        var result = new List<(Vec2 At, int Index)>(n + inserted.Count);
        for (var i = 0; i < n; i++)
        {
            result.Add((output[i], i));
            foreach (var corner in inserted)
                if (corner.After == i) result.Add((corner.At, -1));
        }
        return result;
    }

    // Dois braços compridos num ângulo quase reto; ou um braço de três barras bem retas, quando os
    // dois estão no eixo da sala, a 90 graus.
    private static bool RightAngle(Line a, Line b, double turn)
    {
        var (shorter, longer) = a.Members.Count <= b.Members.Count ? (a, b) : (b, a);
        if (shorter.Members.Count >= 4) return Math.Abs(turn - 90) <= 20;
        return shorter.Members.Count == 3 && longer.Members.Count >= 4 && shorter.Crisp &&
               a.OnAxis && b.OnAxis && Math.Abs(turn - 90) <= 1;
    }

    // O pincel que pula uma quina divide a volta em dois postes: o que virou menos também é quina,
    // quando dos dois lados vem uma reta e as duas viradas juntas fazem um ângulo reto.
    private static void MarkSplitCorners(IReadOnlyList<Vec2> p, bool[] corner, bool closed)
    {
        var n = p.Count;
        double TurnAt(int i) => !closed && (i <= 0 || i >= n - 1) ? double.NaN
            : Geo.Turn(p[(i + n - 1) % n], p[i % n], p[(i + 1) % n]);

        var count = closed ? n : n - 1;
        for (var i = 0; i < count; i++)
        {
            var j = (i + 1) % n;
            if (corner[i] == corner[j]) continue;
            double first = TurnAt(i), second = TurnAt(j);
            var smaller = Math.Min(Math.Abs(first), Math.Abs(second));
            if (!(smaller >= 15) || Math.Sign(first) != Math.Sign(second) ||
                Math.Abs(first + second) is not (>= 75 and <= 105)) continue;
            if (!(Math.Abs(TurnAt((i + n - 1) % n)) <= 8) || !(Math.Abs(TurnAt((j + 1) % n)) <= 8)) continue;
            corner[i] = corner[j] = true;
        }
    }

    /// <summary>Os trechos retos: entre quinas e, nas curvas, só os pedaços longos que são retos mesmo.</summary>
    private static List<Line> FindLines(
        BarrierFloor floor, IReadOnlyList<Vec2> p, IReadOnlyList<bool> held, bool closed)
    {
        var n = p.Count;
        var lines = new List<Line>();
        if (n < 3) return lines;

        // Um trecho aberto inteiro quase reto é uma linha só, mesmo com tremidas.
        var all = Enumerable.Range(0, n).ToList();
        if (!closed && Fits(p, all, HalfWidth, 25, 40))
        {
            if (MakeLine(floor, p, held, all) is { } whole) lines.Add(whole);
            return lines;
        }

        var corner = new bool[n];
        for (var i = 0; i < n; i++)
        {
            var inner = closed || (i > 0 && i < n - 1);
            corner[i] = held[i] || !inner ||
                        Math.Abs(Geo.Turn(p[(i + n - 1) % n], p[i], p[(i + 1) % n])) >= CornerTurn;
        }
        MarkSplitCorners(p, corner, closed);

        var first = Array.IndexOf(corner, true);
        if (first < 0)
        {
            AddStraightPieces(floor, p, held, all, lines); // uma volta sem quinas: uma curva
            return lines;
        }

        var sequence = closed
            ? Enumerable.Range(first, n + 1).Select(i => i % n).ToList()
            : all;
        var start = 0;
        for (var k = 1; k < sequence.Count; k++)
        {
            if (!corner[sequence[k]] && k < sequence.Count - 1) continue;
            var section = sequence.GetRange(start, k - start + 1);
            start = k;
            if (section.Count < 3) continue;
            if (Fits(p, section, HalfWidth, NetTurn, 35) && MakeLine(floor, p, held, section) is { } line)
                lines.Add(line);
            else AddStraightPieces(floor, p, held, section, lines);
        }
        return lines;
    }

    // Dentro de uma curva, só pedaços de quatro barras ou mais bem retos.
    private static void AddStraightPieces(
        BarrierFloor floor, IReadOnlyList<Vec2> p, IReadOnlyList<bool> held, List<int> section, List<Line> lines)
    {
        var i = 0;
        while (i + 3 < section.Count)
        {
            var j = i + 3;
            if (!Fits(p, section.GetRange(i, 4), 0.12, 12, 25))
            {
                i++;
                continue;
            }
            while (j + 1 < section.Count && Fits(p, section.GetRange(i, j - i + 2), 0.12, 12, 25)) j++;
            if (MakeLine(floor, p, held, section.GetRange(i, j - i + 1)) is { } line) lines.Add(line);
            i = j;
        }
    }

    private static bool Fits(IReadOnlyList<Vec2> p, List<int> members, double halfWidth, double netTurn, double linkSlant)
    {
        var count = members.Count;
        if (count < 3) return false;
        Vec2 head = p[members[1]] - p[members[0]], tail = p[members[^1]] - p[members[^2]];
        if (BarrierMath.AngleBetween(head, tail) > netTurn) return false;

        var points = new Vec2[count];
        for (var k = 0; k < count; k++) points[k] = p[members[k]];
        var axis = Axis(points);
        var (min, max) = BarrierMath.Extent(points, axis.Perp);
        if ((max - min) / 2 > halfWidth) return false;
        for (var k = 1; k < count; k++)
            if (BarrierMath.AngleBetween(points[k] - points[k - 1], axis) > linkSlant) return false;
        return true;
    }

    // O eixo principal, no sentido em que o trecho anda.
    private static Vec2 Axis(IReadOnlyList<Vec2> points)
    {
        var (_, axis, _, _) = BarrierMath.Pca(points);
        return (points[^1] - points[0]).Dot(axis) < 0 ? -axis : axis;
    }

    // Num braço de quatro barras ou mais, uma da ponta bem fora dele (o arraste que pulou a quina)
    // não entorta o braço: a reta sai das outras, e a quina se fecha nela.
    private static List<Vec2> WithoutStray(List<Vec2> points)
    {
        if (points.Count < 4) return points;
        foreach (var stray in (ReadOnlySpan<int>)[0, points.Count - 1])
        {
            var rest = points.Where((_, k) => k != stray).ToList();
            var axis = Axis(rest);
            var (min, max) = BarrierMath.Extent(rest, axis.Perp);
            if ((max - min) / 2 <= 0.06 &&
                Math.Abs((points[stray] - BarrierMath.Centroid(rest)).Dot(axis.Perp)) > 0.2)
                return rest;
        }
        return points;
    }

    private static Line? MakeLine(
        BarrierFloor floor, IReadOnlyList<Vec2> p, IReadOnlyList<bool> held, List<int> members)
    {
        var points = members.Select(i => p[i]).ToList();
        var body = WithoutStray(points);
        var direction = Axis(body);
        var center = BarrierMath.Centroid(body);

        var theta = floor.RoomAxis(center);
        var onAxis = false;
        foreach (var candidate in (ReadOnlySpan<double>)[theta, theta + 90])
        {
            if (BarrierMath.LineDiff(direction.AngleDeg, candidate) > AxisSnap) continue;
            var snapped = Vec2.FromAngle(candidate);
            if (snapped.Dot(direction) < 0) snapped = -snapped;
            var (low, high) = BarrierMath.Extent(body, snapped.Perp);
            if ((high - low) / 2 > Budget) continue;
            direction = snapped;
            onAxis = true;
            break;
        }

        // Um poste já fixado por outro trecho (a junção) manda na posição da linha.
        var fixedPoints = members.Where(i => held[i]).Select(i => p[i]).ToList();
        Vec2 through;
        if (fixedPoints.Count >= 2 && Vec2.Distance(fixedPoints[0], fixedPoints[^1]) > 0.5)
        {
            through = fixedPoints[0];
            var along = (fixedPoints[^1] - fixedPoints[0]).Unit;
            direction = along.Dot(direction) < 0 ? -along : along;
            onAxis = false;
        }
        else if (fixedPoints.Count >= 1) through = fixedPoints[0];
        else
        {
            var (min, max) = BarrierMath.Extent(body, direction.Perp);
            through = center + direction.Perp * ((min + max) / 2 - center.Dot(direction.Perp));
        }

        var normal = direction.Perp;
        if (points.Any(q => Math.Abs((q - through).Dot(normal)) > Budget + 1e-9)) return null;
        var crisp = points.Zip(points.Skip(1))
            .All(l => BarrierMath.LineDiff((l.Second - l.First).AngleDeg, direction.AngleDeg) <= 5);
        return new Line(through, direction, members, onAxis, crisp);
    }
}
