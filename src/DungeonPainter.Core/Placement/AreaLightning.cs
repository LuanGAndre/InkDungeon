namespace DungeonPainter.Core;

/// <summary>
/// Por onde os arcos de raio passam: cada arraste na ordem em que foi pintado (um anel fecha uma
/// gaiola), os soltos ligados pelo caminho mais curto, e as pontas perto de uma parede vão até ela.
/// Um raio sozinho atravessa o corredor, sai da parede ou cai num ângulo próprio.
/// </summary>
internal static class AreaLightning
{
    private const double SingleLength = 1.1;
    private const double WallGap = 0.35; // uma ponta com esta folga até a parede vai até ela

    public static List<List<Vec2>> Lines(AreaScene scene, AreaGroup group)
    {
        if (group.Count == 1) return [Single(scene, group.Points[0])];
        var edges = Edges(group);
        var chains = AreaGraph.Chains(group.Count, edges);
        var ends = AreaGraph.Neighbours(group.Count, edges).Select(n => n.Count == 1).ToArray();
        var lines = new List<List<Vec2>>();
        foreach (var (nodes, closed) in chains)
        {
            var line = nodes.Select(i => group.Points[i]).ToList();
            if (closed) line.Add(line[0]);
            else
            {
                if (ends[nodes[0]]) Reach(scene, line, atStart: true);
                if (ends[nodes[^1]]) Reach(scene, line, atStart: false);
            }
            lines.Add(line);
        }
        return lines.Count > 0 ? lines : [Single(scene, group.Points[0])];
    }

    private static List<(int A, int B)> Edges(AreaGroup group)
    {
        var points = group.Points;
        var linked = group.Links.ToHashSet();
        bool Linked(int a, int b) => linked.Contains((Math.Min(a, b), Math.Max(a, b)));
        var edges = new List<(int A, int B)>();
        var parent = Enumerable.Range(0, group.Count).ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        void Add(int a, int b)
        {
            edges.Add((a, b));
            parent[Root(a)] = Root(b);
        }

        // Cada arraste, na ordem; um que volta ao começo fecha a gaiola.
        foreach (var stroke in Enumerable.Range(0, group.Count).GroupBy(i => group.Entries[i].Stroke))
        {
            var run = stroke.ToList();
            for (var i = 1; i < run.Count; i++)
                if (Linked(run[i - 1], run[i]) && Vec2.Distance(points[run[i - 1]], points[run[i]]) > 0.05)
                    Add(run[i - 1], run[i]);
            if (run.Count >= 4 && Linked(run[0], run[^1]) && Root(run[0]) == Root(run[^1])) Add(run[^1], run[0]);
        }

        // O que ficou solto se liga pelo caminho mais curto.
        foreach (var (a, b) in group.Links.OrderBy(l => Vec2.DistanceSquared(points[l.A], points[l.B]))
                     .ThenBy(l => l.A).ThenBy(l => l.B))
            if (Root(a) != Root(b)) Add(a, b);

        // Um anel clicado ponto a ponto também fecha.
        var next = AreaGraph.Neighbours(group.Count, edges);
        var tips = Enumerable.Range(0, group.Count).Where(i => next[i].Count == 1).ToList();
        if (group.Count >= 4 && tips.Count == 2 && next.All(n => n.Count <= 2) && Linked(tips[0], tips[1]))
            Add(tips[0], tips[1]);
        return edges;
    }

    /// <summary>Estica uma ponta solta até a parede, quando a folga que sobra é pequena.</summary>
    private static void Reach(AreaScene scene, List<Vec2> line, bool atStart)
    {
        var tip = atStart ? line[0] : line[^1];
        var before = atStart ? line[1] : line[^2];
        var outward = (tip - before).Unit;
        if (outward == default) return;
        if (scene.Map.Raycast(tip, outward, WallGap + scene.WallHalf + 0.5) is not { } hit) return;
        var end = tip + outward * (hit.Distance - scene.Under);
        if (hit.Distance - scene.WallHalf > WallGap + 0.45 || scene.Barriers.Crosses(tip, end)) return;
        if (atStart) line.Insert(0, end);
        else line.Add(end);
    }

    private static List<Vec2> Single(AreaScene scene, Vec2 at)
    {
        var inset = scene.Under + 0.03;
        // Num corredor, um arco de parede a parede, como um fio armado.
        if (scene.Context.PassageAt(at, 3.0) is { } chord && chord.Width > 2 * inset + 0.2)
            return [chord.A + chord.Direction * inset, at, chord.B - chord.Direction * inset];

        // Encostado, sai da parede para dentro.
        if (scene.Map.NearestWall(at, 0.7) is { } hit)
        {
            var start = hit.Point + hit.Inward * inset;
            var free = scene.Map.Raycast(start + hit.Inward * 0.01, hit.Inward, 1.3)?.Distance ?? 1.3;
            return [start, start + hit.Inward * Math.Max(0.4, Math.Min(1.15, free - inset))];
        }

        var direction = Vec2.FromAngle(scene.Context.Chance(at, "raio-angulo") * 180);
        var half = SingleLength / 2;
        var forward = scene.Map.Raycast(at, direction, half)?.Distance - inset ?? half;
        var back = scene.Map.Raycast(at, -direction, half)?.Distance - inset ?? half;
        return [at - direction * Math.Max(0, back), at, at + direction * Math.Max(0, forward)];
    }
}
