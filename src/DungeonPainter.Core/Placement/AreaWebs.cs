namespace DungeonPainter.Core;

internal enum AreaWebKind
{
    /// <summary>Um leque no canto, com as pernas nas duas paredes.</summary>
    Corner,

    /// <summary>Meia teia redonda saindo de uma parede.</summary>
    Wall,

    /// <summary>Uma cortina de parede a parede, atravessada num corredor.</summary>
    Curtain,

    /// <summary>Uma cortina na frente de uma porta, do lado pintado.</summary>
    Doorway,

    /// <summary>Uma teia redonda solta.</summary>
    Round,

    /// <summary>Uma teia grande sobre várias, presa às paredes por perto.</summary>
    Big,
}

/// <summary>Uma teia, em células.</summary>
internal sealed record AreaWeb(AreaWebKind Kind)
{
    /// <summary>Canto: o encontro das paredes. Parede: o ponto na face. Solta e grande: o centro.</summary>
    public Vec2 At { get; init; }

    /// <summary>Canto: a primeira perna, ao longo de uma parede. Parede: para dentro da sala.</summary>
    public Vec2 U { get; init; }

    /// <summary>Canto: a segunda perna.</summary>
    public Vec2 V { get; init; }

    public double LegU { get; init; }
    public double LegV { get; init; }

    /// <summary>Cortina: de uma parede à outra.</summary>
    public Vec2 From { get; init; }

    public Vec2 To { get; init; }

    /// <summary>O diâmetro, ou a largura da cortina no sentido da passagem.</summary>
    public double Size { get; init; }

    public double Turn { get; init; }

    /// <summary>Fios que prendem uma teia grande nas paredes.</summary>
    public IReadOnlyList<(Vec2 A, Vec2 B)> Threads { get; init; } = [];

    /// <summary>Um ponto bem dentro da teia.</summary>
    public Vec2 Middle => Kind switch
    {
        AreaWebKind.Corner => At + (U * LegU + V * LegV) * 0.22,
        AreaWebKind.Wall => At + U * (Size * 0.2),
        AreaWebKind.Curtain or AreaWebKind.Doorway => Vec2.Lerp(From, To, 0.5),
        _ => At,
    };

    /// <summary>A pegada da teia (e dos fios dela).</summary>
    public IEnumerable<AreaPrimitive> Footprint()
    {
        switch (Kind)
        {
            case AreaWebKind.Corner:
                yield return AreaPrimitive.Polygon([At, .. CornerEdge(At, U * LegU, V * LegV)]);
                break;
            case AreaWebKind.Wall:
            {
                var half = Size / 2;
                var turn = U.AngleDeg;
                var arc = Enumerable.Range(0, 13).Select(k => At + Vec2.FromAngle(turn - 90 + k * 15) * half).ToList();
                var back = U * -0.08;
                arc.Add(At + U.Perp * half + back);
                arc.Add(At - U.Perp * half + back);
                yield return AreaPrimitive.Convex(AreaPrimitive.Hull(arc));
                break;
            }
            case AreaWebKind.Curtain or AreaWebKind.Doorway:
            {
                var across = (To - From).Unit.Perp;
                double wide = Size / 2, narrow = Size * 0.28;
                var middle = Vec2.Lerp(From, To, 0.5);
                // Larga nas paredes, fina no meio, como uma ampulheta.
                yield return AreaPrimitive.Polygon(
                [
                    From - across * wide, middle - across * narrow, To - across * wide,
                    To + across * wide, middle + across * narrow, From + across * wide,
                ]);
                break;
            }
            default:
                yield return AreaPrimitive.Disc(At, Size / 2);
                break;
        }
        foreach (var (a, b) in Threads) yield return AreaPrimitive.Capsule(a, b, 0.075);
    }

    /// <summary>A borda solta de uma teia de canto: de uma perna à outra, afundando para o canto.</summary>
    public static List<Vec2> CornerEdge(Vec2 corner, Vec2 legU, Vec2 legV)
    {
        Vec2 a = corner + legU, b = corner + legV, sag = corner + (legU + legV) * 0.3;
        return Enumerable.Range(0, 8)
            .Select(k => k / 7.0)
            .Select(t => a * ((1 - t) * (1 - t)) + sag * (2 * (1 - t) * t) + b * (t * t))
            .ToList();
    }
}

/// <summary>Onde cada teia vai e que forma ela toma.</summary>
internal static class AreaWebs
{
    private const double DoorReach = 0.8;
    private const double CornerReach = 1.2;
    private const double WallReach = 1.2;
    private const double CornerAbsorb = 2.0;  // até onde do canto um carimbo solto entra na teia dele
    private const double ThreadGap = 0.75;
    private const double ThreadShown = 0.2;   // quanto de um fio precisa aparecer fora da teia
    private const double DoorOffset = 0.45;   // a cortina fica deste lado da porta, sem encostar nela

    /// <summary>A folga da porta até a teia: nada fica por cima da porta.</summary>
    public const double DoorMargin = 0.17;

    private readonly record struct Pocket(Vec2 Corner, Vec2 U, Vec2 V, Vec2 InwardU, Vec2 InwardV);

    public static List<AreaWeb> Layout(AreaScene scene, AreaGroup group)
    {
        var doors = new List<((Vec2 A, Vec2 B) Door, int Side, List<int> Members)>();
        var corners = new List<(Pocket Pocket, List<int> Members)>();
        var curtains = new List<(Chord Chord, List<int> Members)>();
        var free = new List<int>();

        for (var i = 0; i < group.Count; i++)
        {
            var at = group.Points[i];
            if (scene.Barriers.DoorNear(at, DoorReach) is { } door)
            {
                var side = (at - door.A).Dot((door.B - door.A).Unit.Perp) >= 0 ? 1 : -1;
                var found = doors.FindIndex(d => d.Door == door && d.Side == side);
                if (found < 0) doors.Add((door, side, [i]));
                else doors[found].Members.Add(i);
            }
            else if (CornerAt(scene.Map, at, CornerReach) is { } pocket)
            {
                var found = corners.FindIndex(c => Vec2.Distance(c.Pocket.Corner, pocket.Corner) < 0.45);
                if (found < 0) corners.Add((pocket, [i]));
                else corners[found].Members.Add(i);
            }
            else if (scene.Context.PassageAt(at, 2.6) is { } chord)
            {
                var found = curtains.FindIndex(c =>
                    Math.Abs((at - c.Chord.Middle).Dot(c.Chord.Normal)) < 1.2 &&
                    Math.Abs((at - c.Chord.Middle).Dot(c.Chord.Direction)) <= c.Chord.Width / 2 + 0.3);
                if (found < 0) curtains.Add((chord, [i]));
                else curtains[found].Members.Add(i);
            }
            else free.Add(i);
        }

        // Quem está solto ao lado de uma teia de canto faz parte dela. Só ao lado das que foram pintadas
        // no canto e ao alcance da teia: senão um arraste vindo de longe seria engolido carimbo a
        // carimbo, e o que a teia (de no máximo 2,4) não cobre sumiria.
        foreach (var (pocket, members) in corners)
        {
            var seeds = members.ToList();
            for (var f = free.Count - 1; f >= 0; f--)
                if (Vec2.Distance(pocket.Corner, group.Points[free[f]]) <= CornerAbsorb &&
                    seeds.Any(m => Vec2.Distance(group.Points[m], group.Points[free[f]]) <= 1.05))
                {
                    members.Add(free[f]);
                    free.RemoveAt(f);
                }
        }

        var webs = new List<AreaWeb>();
        foreach (var (door, side, members) in doors) webs.Add(Doorway(scene, door, side));
        foreach (var (pocket, members) in corners) webs.Add(Corner(scene, pocket, members.Count));
        foreach (var (chord, members) in curtains) webs.Add(Curtain(scene, group, chord, members));
        var loose = group.Subset(free);
        foreach (var part in loose.Parts())
            webs.AddRange(Loose(scene, part.Select(i => loose.Points[i]).ToList()));
        return webs;
    }

    /// <summary>
    /// Um canto de verdade perto do ponto: duas paredes que fecham uma quina com o chão por dentro
    /// (a 60 graus ou mais), com o ponto na frente das duas.
    /// </summary>
    private static Pocket? CornerAt(FloorMap map, Vec2 at, double reach)
    {
        var near = map.WallsNear(at, reach);
        Pocket? best = null;
        var distance = reach * 1.45;
        for (var i = 0; i < near.Count; i++)
        {
            for (var j = i + 1; j < near.Count; j++)
            {
                WallSegment a = map.Walls[near[i]], b = map.Walls[near[j]];
                if (Math.Abs(a.Direction.Dot(b.Direction)) > 0.5) continue;
                if ((at - a.A).Dot(a.Inward) < -0.05 || (at - b.A).Dot(b.Inward) < -0.05) continue;
                if (Geo.LineIntersection(a.A, a.Direction, b.A, b.Direction) is not { } corner) continue;
                if (Geo.DistanceToSegment(corner, a.A, a.B) > 0.3 || Geo.DistanceToSegment(corner, b.A, b.B) > 0.3)
                    continue;
                var u = ((Vec2.Distance(corner, a.A) > Vec2.Distance(corner, a.B) ? a.A : a.B) - corner).Unit;
                var v = ((Vec2.Distance(corner, b.A) > Vec2.Distance(corner, b.B) ? b.A : b.B) - corner).Unit;
                // As paredes saem do canto para o lado do chão da outra: um canto de rocha não serve.
                if (u.Dot(b.Inward) <= 0.1 || v.Dot(a.Inward) <= 0.1) continue;
                var d = Vec2.Distance(at, corner);
                if (d >= distance) continue;
                var inside = corner + (a.Inward + b.Inward).Unit * 0.3;
                if (!map.IsFloor(inside) || !map.Visible(at, inside)) continue;
                best = new Pocket(corner, u, v, a.Inward, b.Inward);
                distance = d;
            }
        }
        return best;
    }

    private static AreaWeb Corner(AreaScene scene, Pocket pocket, int count)
    {
        var size = Math.Min(2.4, 1.6 + 0.25 * (count - 1));
        var face = scene.Veil - 0.03;
        // O vértice na face de dentro das duas paredes.
        var hub = Geo.LineIntersection(
            pocket.Corner + pocket.InwardU * face, pocket.U, pocket.Corner + pocket.InwardV * face, pocket.V)
            ?? pocket.Corner;
        return new AreaWeb(AreaWebKind.Corner)
        {
            At = hub,
            U = pocket.U,
            V = pocket.V,
            LegU = Leg(scene.Map, pocket.Corner, pocket.U, pocket.InwardU, size),
            LegV = Leg(scene.Map, pocket.Corner, pocket.V, pocket.InwardV, size),
        };
    }

    /// <summary>Até onde a parede continua a partir do canto (mesmo partida em pedaços), até o tamanho pedido.</summary>
    private static double Leg(FloorMap map, Vec2 corner, Vec2 along, Vec2 inward, double size)
    {
        var length = 0.2;
        while (length < size)
        {
            var probe = corner + along * (length + 0.2) + inward * 0.1;
            if (!map.IsFloor(probe) || map.DistanceToWall(probe, 0.3) > 0.2) break;
            length += 0.2;
        }
        return Math.Clamp(length, 0.9, size);
    }

    private static AreaWeb Curtain(AreaScene scene, AreaGroup group, Chord chord, List<int> members)
    {
        // Passa no meio de quem a forma, atravessada na passagem.
        var along = members.Average(i => (group.Points[i] - chord.Middle).Dot(chord.Normal));
        var section = scene.Context.PassageAt(chord.Middle + chord.Normal * along, 2.8) ?? chord;
        var face = scene.Veil - 0.05;
        var spread = members.Count > 1
            ? members.Max(i => Math.Abs((group.Points[i] - section.Middle).Dot(section.Normal)))
            : 0;
        return new AreaWeb(AreaWebKind.Curtain)
        {
            From = section.A + section.Direction * face,
            To = section.B - section.Direction * face,
            Size = Math.Clamp(Math.Min(0.8, section.Width * 0.62) + spread, 0.6, 1.5),
            Turn = scene.Context.Chance(section.Middle, "teia-cortina") * 1000,
        };
    }

    private static AreaWeb Doorway(AreaScene scene, (Vec2 A, Vec2 B) door, int side)
    {
        var direction = (door.B - door.A).Unit;
        var middle = Vec2.Lerp(door.A, door.B, 0.5) + direction.Perp * (side * DoorOffset);
        var face = scene.Veil - 0.05;
        var chord = scene.Context.PassageAt(middle, 4.5) ??
                    new Chord(door.A + direction.Perp * (side * DoorOffset), door.B + direction.Perp * (side * DoorOffset));
        return new AreaWeb(AreaWebKind.Doorway)
        {
            From = chord.A + chord.Direction * face,
            To = chord.B - chord.Direction * face,
            Size = 0.55,
            Turn = scene.Context.Chance(middle, "teia-porta") * 1000,
        };
    }

    /// <summary>Soltas: uma encostada numa parede, uma redonda no meio ou uma grande sobre o grupo.</summary>
    private static IEnumerable<AreaWeb> Loose(AreaScene scene, List<Vec2> points)
    {
        if (points.Count == 1)
        {
            var at = points[0];
            if (scene.Map.NearestWall(at, WallReach) is { } hit)
                yield return new AreaWeb(AreaWebKind.Wall)
                {
                    At = hit.Point + hit.Inward * (scene.Veil - 0.03),
                    U = hit.Inward,
                    Size = 1.6,
                    Turn = scene.Context.Chance(at, "teia-parede") * 360,
                };
            else
                yield return new AreaWeb(AreaWebKind.Round)
                {
                    At = at, Size = 1.3, Turn = scene.Context.Chance(at, "teia-solta") * 360,
                };
            yield break;
        }

        var span = AreaGraph.Span(points);
        if (span > 2.5)
        {
            // Um grupo comprido vira várias teias grandes, cada uma com os que estão juntos.
            var left = new List<Vec2>(points);
            while (left.Count > 0)
            {
                var cluster = new List<Vec2> { left[0] };
                left.RemoveAt(0);
                for (var i = 0; i < left.Count;)
                {
                    if (cluster.All(p => Vec2.Distance(p, left[i]) <= 2.0))
                    {
                        cluster.Add(left[i]);
                        left.RemoveAt(i);
                    }
                    else i++;
                }
                foreach (var web in Loose(scene, cluster)) yield return web;
            }
            yield break;
        }

        double l = points.Min(p => p.X), r = points.Max(p => p.X);
        double t = points.Min(p => p.Y), b = points.Max(p => p.Y);
        var center = new Vec2((l + r) / 2, (t + b) / 2);
        // Dobrando uma quina de rocha, a teia fica em cima de quem está mais perto do meio.
        if (!scene.Map.IsFloor(center) || !points.All(p => scene.Map.Visible(center, p)))
            center = points.MinBy(p => Vec2.DistanceSquared(p, center));
        var diameter = Math.Clamp(span + 1.2, 1.7, 3.6);
        var turn = scene.Context.Chance(center, "teia-grande") * 360;
        yield return new AreaWeb(AreaWebKind.Big)
        {
            At = center, Size = diameter, Turn = turn, Threads = Threads(scene, center, diameter / 2, turn),
        };
    }

    /// <summary>Fios até as paredes que ficam a até 0,75 da borda de uma teia grande.</summary>
    private static List<(Vec2 A, Vec2 B)> Threads(AreaScene scene, Vec2 center, double radius, double turn)
    {
        var found = new List<(Vec2 A, Vec2 B, double Length)>();
        for (var k = 0; k < 12; k++)
        {
            var direction = Vec2.FromAngle(turn + k * 30);
            if (scene.Map.Raycast(center, direction, radius + ThreadGap + scene.Veil) is not { } hit) continue;
            var end = hit.Distance - scene.Veil + 0.03;
            // Rente à parede o fio nem aparece: só a ponta aberta, que parece um risco solto.
            if (end <= radius + ThreadShown) continue;
            found.Add((center + direction * (radius * 0.7), center + direction * end, end));
        }
        // No máximo cinco, os mais curtos e bem espalhados.
        var chosen = new List<(Vec2 A, Vec2 B)>();
        foreach (var (a, b, _) in found.OrderBy(f => f.Length))
        {
            if (chosen.Count == 5 || chosen.Any(c => (c.A - center).Unit.Dot((a - center).Unit) > 0.7)) continue;
            chosen.Add((a, b));
        }
        return chosen;
    }
}
