namespace DungeonPainter.Core;

/// <summary>
/// Um bloco apertado de barras vira um painel de barras paralelas. Fileiras pintadas continuam
/// fileiras (retas, no rumo delas); um amontoado vira uma grade de duas a quatro barras, no eixo da
/// sala, um pouco mais comprida que o amontoado. Cada barra pintada fica a até 0,5 de uma barra.
/// </summary>
internal static class BarrierPanels
{
    private const double Pitch = 0.33;        // o passo das barras de um amontoado
    private const double BarricadeGap = 0.55; // o menor passo entre duas fileiras de estacas
    private const double Budget = 0.5;

    /// <param name="V">A posição da barra de través ao eixo.</param>
    /// <param name="U">Os postes ao longo do eixo, em ordem.</param>
    private sealed record Row(double V, List<double> U);

    public static List<BarRun> Build(BarrierFloor floor, BarrierGraph graph, List<int> members, int group)
    {
        var nodes = members.Select(i => graph[i]).ToList();
        var style = nodes[0].Style;
        var anchors = nodes.Select(n => n.Anchor).ToList();
        var center = BarrierMath.Centroid(anchors);
        var axis = Axis(floor, nodes, center);
        var across = axis.Perp;
        var local = anchors.Select(a => (U: (a - center).Dot(axis), V: (a - center).Dot(across))).ToList();
        var rows = NaturalRows(local) ?? UniformRows(style, local);

        var face = style == FenceStyle.Stakes ? Facing(floor, center, across) : (Vec2?)null;
        var runs = new List<BarRun>();
        foreach (var row in rows)
        {
            var v = ShiftOffWall(floor, center, axis, row);
            var points = row.U.Select(u => center + axis * u + across * v).Where(floor.Map.IsFloor).ToList();

            // A fileira se parte onde há rocha ou porta no meio.
            var start = 0;
            for (var i = 1; i <= points.Count; i++)
            {
                if (i < points.Count && floor.Reaches(points[i - 1], points[i])) continue;
                if (RowRun(floor, points.GetRange(start, i - start), axis, style, group, face) is { } run)
                    runs.Add(run);
                start = i;
            }
        }

        // Ninguém fica longe: onde a parede cortou uma fileira, sobra uma barrinha no lugar.
        var lines = runs.Select(r => r.Points.Select(v => v.At).ToList()).ToList();
        bool Covered(Vec2 p) => lines.Any(l => BarrierMath.DistanceToPolyline(p, l, closed: false) <= Budget);
        foreach (var node in nodes)
        {
            node.At = node.Anchor;
            node.Placed = true;
            // O nó, ou uma das barras juntadas nele.
            var loose = !Covered(node.Anchor)
                ? node.Anchor
                : node.Entries.Select(e => e.At).Where(floor.Map.IsFloor).Where(p => !Covered(p))
                    .Select(p => (Vec2?)p).FirstOrDefault();
            if (loose is not { } spot || RowRun(floor, [spot], axis, style, group, face) is not { } extra) continue;
            runs.Add(extra);
            lines.Add(extra.Points.Select(v => v.At).ToList());
        }
        return runs;
    }

    private static BarRun? RowRun(
        BarrierFloor floor, List<Vec2> points, Vec2 axis, FenceStyle style, int group, Vec2? face)
    {
        if (points.Count == 0) return null;
        var back = floor.EndOf(points[0], -axis, BarrierFloor.FreeEnd);
        var front = floor.EndOf(points[^1], axis, BarrierFloor.FreeEnd);

        var line = new List<Vec2>(points);
        Extend(line, 0, back);
        Extend(line, line.Count - 1, front);
        if (line.Count == 1) line = [back.Point, front.Point];
        if (line.Count < 2 || Vec2.Distance(line[0], line[^1]) < 0.15) return null;

        var run = new BarRun { Group = group, Block = true, FreeStart = !back.Built, FreeEnd = !front.Built, Face = face };
        run.Points.AddRange(line.Select(q => new BarVertex(q, style, null)));
        return run;

        static void Extend(List<Vec2> line, int e, BarrierEnd end)
        {
            if (line.Count == 1 || end.Reach < 0.05) return;
            if (end.Reach <= 0.55) line[e] = end.Point;
            else if (e == 0) line.Insert(0, end.Point);
            else line.Add(end.Point);
        }
    }

    /// <summary>O rumo das barras do bloco.</summary>
    private static Vec2 Axis(BarrierFloor floor, List<BarNode> nodes, Vec2 center)
    {
        // 1) o rumo dos arrastes (fileiras pintadas continuam fileiras)
        double x = 0, y = 0, total = 0;
        var strokes = nodes.SelectMany(n => n.Entries.Select(e => (e.Stroke, e.Order, n.Anchor)))
            .OrderBy(t => t.Order)
            .GroupBy(t => t.Stroke);
        foreach (var stroke in strokes)
        {
            var list = stroke.ToList();
            for (var i = 1; i < list.Count; i++)
            {
                var step = list[i].Anchor - list[i - 1].Anchor;
                var length = step.Length;
                if (length is < 0.4 or > BarrierGraph.Reach + 0.001) continue;
                var doubled = 2 * step.AngleDeg * Math.PI / 180;
                x += Math.Cos(doubled) * length;
                y += Math.Sin(doubled) * length;
                total += length;
            }
        }
        var points = nodes.Select(n => n.Anchor).ToList();
        var theta = floor.RoomAxis(center);
        if (total >= 2 && Math.Sqrt(x * x + y * y) >= 0.75 * total)
            return Snap(Math.Atan2(y, x) * 90 / Math.PI, theta, 10);

        // 2) numa passagem, de través (a não ser que o bloco se estique ao longo dela)
        if (floor.Passage(center, 6.2) is { } chord &&
            points.All(p => Math.Abs((p - chord.Middle).Dot(chord.Direction)) <= chord.Width / 2 + 0.2))
        {
            var (alongMin, alongMax) = BarrierMath.Extent(points, chord.Normal);
            var (acrossMin, acrossMax) = BarrierMath.Extent(points, chord.Direction);
            var along = alongMax - alongMin;
            return along <= 1.2 || acrossMax - acrossMin >= 0.8 * along ? chord.Direction : chord.Normal;
        }

        // 3) um bloco bem comprido e torto em relação à sala: o rumo dele
        var (_, pca, major, minor) = BarrierMath.Pca(points);
        if (major >= 2 * Math.Max(minor, 1e-6) && BarrierMath.LineDiff(pca.AngleDeg, theta) > 15 &&
            BarrierMath.LineDiff(pca.AngleDeg, theta + 90) > 15)
            return pca;

        // 4) o eixo da sala em que o bloco é mais comprido; quadrado, o da parede mais próxima
        Vec2 first = Vec2.FromAngle(theta), second = first.Perp;
        var (min0, max0) = BarrierMath.Extent(points, first);
        var (min1, max1) = BarrierMath.Extent(points, second);
        if (max0 - min0 >= 1.2 * (max1 - min1)) return first;
        if (max1 - min1 >= 1.2 * (max0 - min0)) return second;
        if (floor.Wall(center, 3) is { } wall)
        {
            var tangent = wall.Inward.Perp;
            return Math.Abs(tangent.Dot(first)) >= Math.Abs(tangent.Dot(second)) ? first : second;
        }
        return first;

        static Vec2 Snap(double angle, double theta, double within)
        {
            foreach (var candidate in (ReadOnlySpan<double>)[theta, theta + 90])
                if (BarrierMath.LineDiff(angle, candidate) <= within)
                    return Vec2.FromAngle(candidate);
            return Vec2.FromAngle(angle);
        }
    }

    /// <summary>Fileiras que já estão lá (2xN, 3x3, fileiras duplas): cada uma vira uma barra reta.</summary>
    private static List<Row>? NaturalRows(List<(double U, double V)> local)
    {
        var sorted = local.OrderBy(p => p.V).ThenBy(p => p.U).ToList();
        var clusters = new List<List<(double U, double V)>>();
        foreach (var p in sorted)
        {
            if (clusters.Count == 0 || p.V - clusters[^1][^1].V > 0.45) clusters.Add([]);
            clusters[^1].Add(p);
        }
        if (clusters.Count < 2 || clusters.Any(c => c[^1].V - c[0].V > 0.4)) return null;

        var means = clusters.Select(c => c.Average(p => p.V)).ToList();
        for (var i = 1; i < means.Count; i++)
            if (means[i] - means[i - 1] < 0.55) return null;

        var uRange = local.Max(p => p.U) - local.Min(p => p.U);
        var long3 = clusters.All(c => c.Count >= 3);
        var twoRows = clusters.Count == 2 && clusters.All(c => c.Count >= 2) && uRange >= 1.4;
        if (!long3 && !twoRows) return null;

        return clusters.Select((c, i) => new Row(means[i], Posts(c.Select(p => p.U)))).ToList();
    }

    private static List<double> Posts(IEnumerable<double> values)
    {
        var posts = new List<double>();
        foreach (var u in values.Order())
            if (posts.Count == 0 || u - posts[^1] >= 0.45) posts.Add(u);
        return posts;
    }

    /// <summary>Um amontoado sem fileiras: barras paralelas por igual, de ponta a ponta dele.</summary>
    private static List<Row> UniformRows(FenceStyle style, List<(double U, double V)> local)
    {
        double uMin = local.Min(p => p.U), uMax = local.Max(p => p.U);
        double vMin = local.Min(p => p.V), vMax = local.Max(p => p.V);
        var span = vMax - vMin;
        var compact = uMax - uMin <= 3 && span <= 3;

        int count;
        double pitch;
        if (style == FenceStyle.Stakes)
        {
            // Barricadas: duas fileiras (mais, só se o bloco for fundo mesmo).
            count = span <= 2 ? 2 : (int)Math.Ceiling(span) + 1;
            pitch = Math.Clamp(span / (count - 1), BarricadeGap, 1);
        }
        else
        {
            // Um amontoado pequeno é uma grade de barras juntinhas; um grande, barras mais afastadas.
            count = compact && span <= 1.2
                ? Math.Clamp((int)Math.Round(span / Pitch) + 1, 2, 4)
                : Math.Max(compact ? 3 : 2, (int)Math.Ceiling(span / 0.8) + 1);
            pitch = Math.Max(Pitch, span / (count - 1));
        }

        var rows = new List<Row>();
        var middle = (vMin + vMax) / 2;
        for (var i = 0; i < count; i++)
        {
            var v = middle + (i - (count - 1) / 2.0) * pitch;
            if (compact)
            {
                rows.Add(new Row(v, uMax - uMin < 0.45 ? [(uMin + uMax) / 2] : [uMin, uMax]));
                continue;
            }
            // Num bloco grande, cada barra cobre só quem está perto dela, e se parte nos vazios.
            var near = local.Where(p => Math.Abs(p.V - v) <= Math.Max(Budget, pitch * 0.6))
                .Select(p => p.U).Order().ToList();
            var from = 0;
            for (var k = 1; k <= near.Count; k++)
            {
                if (k < near.Count && near[k] - near[k - 1] <= 1.6) continue;
                var piece = near.GetRange(from, k - from);
                rows.Add(new Row(v, piece[^1] - piece[0] < 0.45 ? [(piece[0] + piece[^1]) / 2] : [piece[0], piece[^1]]));
                from = k;
            }
        }
        return rows;
    }

    // Uma fileira encostada numa parede paralela fica toda no chão.
    private static double ShiftOffWall(BarrierFloor floor, Vec2 center, Vec2 axis, Row row)
    {
        var across = axis.Perp;
        var v = row.V;
        var gap = floor.WallGap;
        foreach (var u in row.U)
        {
            var q = center + axis * u + across * v;
            if (floor.Wall(q, gap) is not { } wall || wall.Distance >= gap - 0.02 ||
                Math.Abs(wall.Inward.Perp.Dot(axis)) < 0.85) continue;
            var needed = gap - (floor.Map.IsFloor(q) ? wall.Distance : -wall.Distance);
            var shift = Math.Min(BarrierStraighten.Budget, needed) * Math.Sign(wall.Inward.Dot(across));
            if (Math.Abs(v + shift - row.V) <= BarrierStraighten.Budget) v += shift;
        }
        return v;
    }

    /// <summary>Para onde as estacas do bloco olham: para quem vem, de través às fileiras.</summary>
    private static Vec2 Facing(BarrierFloor floor, Vec2 center, Vec2 across)
    {
        if (floor.Wall(center, 1.2) is { } wall && Math.Abs(wall.Inward.Dot(across)) >= 0.8)
            return across * Math.Sign(wall.Inward.Dot(across));
        if (floor.Threat(center) is { } threat && Math.Abs(threat.Dot(across)) >= 0.25)
            return across * Math.Sign(threat.Dot(across));
        var one = floor.Map.Raycast(center, across, 25)?.Distance ?? 25;
        var other = floor.Map.Raycast(center, -across, 25)?.Distance ?? 25;
        return one >= other ? across : -across;
    }
}
