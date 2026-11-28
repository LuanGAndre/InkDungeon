namespace DungeonPainter.Core;

/// <summary>Armadilhas do mesmo tipo que se tocam e por isso formam uma área só.</summary>
/// <param name="Links">Os pares vizinhos, como posições em <paramref name="Items"/>.</param>
public sealed record TrapCluster<TKind>(
    TKind Kind, IReadOnlyList<SketchItem> Items, IReadOnlyList<(int A, int B)> Links);

public static class TrapClusters
{
    /// <summary>
    /// Distância máxima, em quadrados, entre os centros de duas vizinhas. Pega as sobrepostas,
    /// as encostadas e as na diagonal.
    /// </summary>
    public const double Reach = 1.5;

    /// <summary>O tamanho, em quadrados, de uma peça redonda sozinha.</summary>
    private const double SingleDiameter = 0.95;

    /// <summary>
    /// A peça única em que um grupo de círculos mágicos (ou explosões, ou redes) se transforma:
    /// quanto mais longe as armadilhas, maior ela fica. Em quadrados.
    /// </summary>
    public static (double X, double Y, double Diameter) Circle(IReadOnlyList<SketchItem> items)
    {
        double minX = items.Min(i => i.X), maxX = items.Max(i => i.X);
        double minY = items.Min(i => i.Y), maxY = items.Max(i => i.Y);
        return ((minX + maxX) / 2, (minY + maxY) / 2, Math.Max(maxX - minX, maxY - minY) + SingleDiameter);
    }

    /// <summary>Agrupa as armadilhas do desenho que se estendem umas nas outras.</summary>
    /// <param name="kindOf">O tipo que se espalha de cada armadilha; null = ela fica sozinha e fora da lista.</param>
    public static IReadOnlyList<TrapCluster<TKind>> Find<TKind>(FreeSketch sketch, Func<SketchItem, TKind?> kindOf)
        where TKind : class
    {
        var traps = sketch.Items
            .Where(i => i.Type == Tile.Trap)
            .Select(item => (item, kind: kindOf(item)))
            .Where(t => t.kind is not null)
            .ToList();

        var map = sketch.Map;
        var points = traps.Select(t => new Vec2(t.item.X, t.item.Y)).ToList();
        // Perto o bastante e sem rocha no meio: uma área não atravessa parede.
        var groups = Components(
            points, Reach, (a, b) => Equals(traps[a].kind, traps[b].kind) && map.Visible(points[a], points[b]));

        return groups
            .Select(group => new TrapCluster<TKind>(
                traps[group.Members[0]].kind!,
                group.Members.Select(i => traps[i].item).ToList(),
                group.Links))
            .ToList();
    }

    /// <summary>
    /// Os grupos de pontos ligados, direta ou indiretamente: dois pontos se ligam quando estão a até
    /// <paramref name="reach"/> um do outro e <paramref name="linked"/> aceita o par. Cada grupo vem
    /// com os membros em ordem crescente e os pares ligados como posições dentro dele; os grupos vêm
    /// na ordem do primeiro membro. Um quadriculado evita comparar todos com todos.
    /// </summary>
    internal static List<(List<int> Members, List<(int A, int B)> Links)> Components(
        IReadOnlyList<Vec2> points, double reach, Func<int, int, bool> linked)
    {
        var cell = Math.Max(reach, 1e-3);
        (int, int) Bucket(Vec2 p) => ((int)Math.Floor(p.X / cell), (int)Math.Floor(p.Y / cell));

        var buckets = new Dictionary<(int, int), List<int>>();
        var parent = new int[points.Count];
        for (var i = 0; i < points.Count; i++) parent[i] = i;
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }

        var links = new List<(int A, int B)>();
        var near = new List<int>();
        for (var b = 0; b < points.Count; b++)
        {
            var (x, y) = Bucket(points[b]);
            near.Clear();
            for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                    if (buckets.TryGetValue((x + dx, y + dy), out var list)) near.AddRange(list);
            near.Sort();
            foreach (var a in near)
            {
                if (Vec2.DistanceSquared(points[a], points[b]) > reach * reach || !linked(a, b)) continue;
                links.Add((a, b));
                parent[Root(a)] = Root(b);
            }
            if (!buckets.TryGetValue((x, y), out var own)) buckets[(x, y)] = own = [];
            own.Add(b);
        }

        var groups = new List<(List<int> Members, List<(int A, int B)> Links)>();
        var group = new int[points.Count];
        var position = new int[points.Count];
        var byRoot = new Dictionary<int, int>();
        for (var i = 0; i < points.Count; i++)
        {
            var root = Root(i);
            if (!byRoot.TryGetValue(root, out var g))
            {
                byRoot[root] = g = groups.Count;
                groups.Add(([], []));
            }
            group[i] = g;
            position[i] = groups[g].Members.Count;
            groups[g].Members.Add(i);
        }
        foreach (var (a, b) in links.OrderBy(l => l.A).ThenBy(l => l.B))
            groups[group[a]].Links.Add((position[a], position[b]));
        return groups;
    }
}
