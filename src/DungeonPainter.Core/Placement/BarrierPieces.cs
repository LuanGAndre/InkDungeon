namespace DungeonPainter.Core;

/// <summary>
/// Monta as peças dos trechos prontos: uma por grupo ligado e por tipo, com o nome, a pegada em cores
/// chapadas (uma faixa com os postes mais escuros) e o espaço que quem vem depois deve respeitar.
/// </summary>
internal static class BarrierPieces
{
    private const double Thickness = 0.3;
    private const double PostRadius = 0.18;

    private sealed class Part
    {
        public List<FenceRun> Runs { get; } = [];
        public bool Hidden { get; set; }
    }

    public static void Add(PlacementContext context, BarrierGraph graph, List<BarRun> runs, int[] groups)
    {
        var parts = new Dictionary<(int Group, FenceStyle Style), Part>();
        foreach (var run in runs)
        {
            foreach (var (style, fence) in Styled(run))
            {
                var key = (run.Group, style);
                if (!parts.TryGetValue(key, out var part)) parts[key] = part = new Part { Hidden = run.Hidden };
                part.Runs.Add(fence);
            }
        }

        var owners = graph.Nodes
            .GroupBy(n => (groups[n.Id], n.Style))
            .Select(g => (Key: g.Key, Nodes: g.ToList(),
                Entries: g.SelectMany(n => n.Entries).OrderBy(e => e.Order).ToList()))
            .OrderBy(g => g.Entries[0].Order)
            .ToList();

        foreach (var (key, nodes, entries) in owners)
        {
            if (!parts.TryGetValue(key, out var part))
            {
                // Não deveria faltar trecho; se faltar (um bloco espremido entre portas), um toco em
                // cada barra, sem entrar na rocha, para nada sumir.
                part = new Part();
                part.Runs.AddRange(nodes.Select(n => Stub(context.Map, n.Anchor)));
            }
            Add(context, key.Item2, part, entries);
        }
    }

    private static FenceRun Stub(FloorMap map, Vec2 at)
    {
        Vec2 End(Vec2 direction) => map.Raycast(at, direction, 0.25) is { } hit
            ? at + direction * Math.Max(0, hit.Distance - 0.001)
            : at + direction * 0.25;
        return new FenceRun([End(new Vec2(-1, 0)), End(new Vec2(1, 0))], false);
    }

    private static void Add(PlacementContext context, FenceStyle style, Part part, List<TrapEntry> entries)
    {
        var sources = entries.Select(e => e.Item).ToList();
        var closed = part.Runs is [{ Closed: true }];
        var name = NameOf(style, sources.Count, closed);
        if (entries.All(e => e.IsRandom)) name = $"Sorteada: {name}";
        if (part.Hidden) name += " (na rocha)";
        var kind = entries[0].Profile?.Name;

        context.Add(new FencePiece(style, part.Runs, name, sources)
        {
            Flat = Footprint(style, part, kind),
            HiddenInArt = part.Hidden,
        });

        if (part.Hidden) return;
        foreach (var run in part.Runs)
        {
            foreach (var (a, b) in SidesOf(run))
            {
                var middle = Vec2.Lerp(a, b, 0.5);
                var angle = (b - a).AngleDeg;
                // As estacas passam bem para a frente do tronco.
                context.Block(style == FenceStyle.Stakes
                    ? new OrientedBox(middle + BarrierFacing.Left(a, b) * 0.15, Vec2.Distance(a, b), 0.6, angle)
                    : new OrientedBox(middle, Vec2.Distance(a, b), Thickness, angle), low: true);
            }
        }
    }

    public static string NameOf(FenceStyle style, int count, bool ring)
    {
        if (count == 1)
            return style switch
            {
                FenceStyle.Grate => "Grade de ferro",
                FenceStyle.Stakes => "Barricada de estacas",
                _ => "Barra com espinhos",
            };
        if (ring)
            return style switch
            {
                FenceStyle.Grate => $"Grade de ferro em volta ({count})",
                FenceStyle.Stakes => $"Barricada em volta ({count})",
                _ => $"Cerca em volta ({count})",
            };
        return style switch
        {
            FenceStyle.Grate => $"Grade de ferro ({count} barras)",
            FenceStyle.Stakes => $"Barricada de estacas ({count})",
            _ => $"Grade ({count} barras)",
        };
    }

    private static IEnumerable<(Vec2 A, Vec2 B)> SidesOf(FenceRun run)
    {
        var count = run.Closed ? run.Points.Count : run.Points.Count - 1;
        for (var i = 0; i < count; i++) yield return (run.Points[i], run.Points[(i + 1) % run.Points.Count]);
    }

    /// <summary>
    /// Separa um trecho por tipo: onde um tipo passa para outro há um poste no meio do caminho. Nas
    /// barricadas, a ordem dos pontos diz o lado das estacas.
    /// </summary>
    private static IEnumerable<(FenceStyle Style, FenceRun Run)> Styled(BarRun run)
    {
        var sides = new List<(Vec2 A, Vec2 B, FenceStyle Style)>();
        var count = run.Closed ? run.Points.Count : run.Points.Count - 1;
        for (var i = 0; i < count; i++)
        {
            var a = run.Points[i];
            var b = run.Points[(i + 1) % run.Points.Count];
            if (Vec2.DistanceSquared(a.At, b.At) < 1e-6) continue;
            if (a.Style == b.Style) sides.Add((a.At, b.At, a.Style));
            else
            {
                // No meio do caminho entre as duas barras (uma ponta pode ter avançado além da dela).
                var between = Vec2.Lerp(a.Node?.At ?? a.At, b.Node?.At ?? b.At, 0.5);
                var middle = Geo.ClosestOnSegment(between, a.At, b.At).Point;
                sides.Add((a.At, middle, a.Style));
                sides.Add((middle, b.At, b.Style));
            }
        }
        if (sides.Count == 0) yield break;

        if (run.Closed && sides.All(s => s.Style == sides[0].Style))
        {
            var ring = sides.Select(s => s.A).ToList();
            yield return (sides[0].Style, Facing(run, sides[0].Style, ring, true));
            yield break;
        }
        if (run.Closed)
        {
            // Começa onde o tipo muda, para nenhum pedaço ficar partido na emenda.
            var change = Enumerable.Range(0, sides.Count)
                .First(i => sides[i].Style != sides[(i + sides.Count - 1) % sides.Count].Style);
            sides = [.. sides.Skip(change), .. sides.Take(change)];
        }

        var start = 0;
        for (var i = 1; i <= sides.Count; i++)
        {
            if (i < sides.Count && sides[i].Style == sides[start].Style &&
                Vec2.DistanceSquared(sides[i - 1].B, sides[i].A) < 1e-6) continue;
            var line = new List<Vec2> { sides[start].A };
            for (var k = start; k < i; k++) line.Add(sides[k].B);
            yield return (sides[start].Style, Facing(run, sides[start].Style, line, false));
            start = i;
        }
    }

    private static FenceRun Facing(BarRun run, FenceStyle style, List<Vec2> points, bool closed)
    {
        if (style == FenceStyle.Stakes && run.Side < 0) points.Reverse();
        return new FenceRun(points, closed);
    }

    private static List<FlatPart> Footprint(FenceStyle style, Part part, string? kind)
    {
        var band = new List<IReadOnlyList<Vec2>>();
        var front = new List<IReadOnlyList<Vec2>>();
        var posts = new List<IReadOnlyList<Vec2>>();
        var placed = new List<Vec2>();
        var spots = new BarrierGrid(1); // para não desenhar dois postes no mesmo lugar
        foreach (var run in part.Runs)
        {
            band.AddRange(FlatShapes.Stroke(run.Points, Thickness, run.Closed));
            if (part.Hidden) continue;
            if (style == FenceStyle.Stakes)
            {
                foreach (var (a, b) in SidesOf(run))
                {
                    var toward = BarrierFacing.Left(a, b) * 0.11;
                    front.Add(FlatShapes.Capsule(a + toward, b + toward, 0.1));
                }
            }
            foreach (var point in run.Points)
            {
                if (spots.Near(point, 0.1).Any(i => Vec2.DistanceSquared(placed[i], point) < 0.01)) continue;
                spots.Add(placed.Count, point);
                placed.Add(point);
                posts.Add(FlatShapes.Circle(point, PostRadius, 14));
            }
        }

        var parts = new List<FlatPart> { new(FlatRole.Trap, band, kind) };
        // A frente das estacas, mais escura: para onde a barricada aponta.
        if (front.Count > 0) parts.Add(new FlatPart(FlatRole.TrapShade, front, kind) { Outlined = false });
        if (posts.Count > 0) parts.Add(new FlatPart(FlatRole.TrapShade, posts, kind));
        return parts;
    }
}
