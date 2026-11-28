namespace DungeonPainter.Core;

/// <summary>Um baú pintado e o ponto em que ele conta: puxado para o chão quando caiu na beira da rocha.</summary>
/// <param name="Order">A posição entre os baús, na ordem em que foram pintados.</param>
internal readonly record struct TreasureAnchor(SketchItem Item, Vec2 At, int Order);

/// <summary>Que baús formam um grupo: perto o bastante e sem rocha, grade, porta ou buraco entre eles.</summary>
internal static class TreasureGrouping
{
    /// <summary>
    /// Até que distância dois baús são do mesmo grupo. Um arraste carimba a cada 1 quadrado; um par
    /// separado assim ainda cabe debaixo do baú grande.
    /// </summary>
    public const double Reach = 1.25;

    /// <summary>
    /// O ponto em que o baú conta: o pintado ou, na beira da rocha, um pouco para dentro do chão (sem
    /// passar por cima de uma grade). Null quando ficou fundo na rocha (só em arquivos).
    /// </summary>
    public static Vec2? AnchorOf(SketchItem item, TreasureGround ground)
    {
        var at = new Vec2(item.X, item.Y);
        if (!double.IsFinite(at.X) || !double.IsFinite(at.Y)) return null;
        var map = ground.Map;
        var floor = map.IsFloor(at);
        if (floor && map.DistanceToWall(at, 0.1) >= 0.1) return at;
        return map.MoveOntoFloor(at, 0.12, 0.55) is { } moved && !ground.CrossesFence(at, moved)
            ? moved
            : floor ? at : null;
    }

    /// <summary>Os grupos, sempre na mesma ordem: de cima para baixo e da esquerda para a direita.</summary>
    public static List<List<TreasureAnchor>> Group(IEnumerable<TreasureAnchor> chests, TreasureGround ground)
    {
        var anchors = chests.OrderBy(a => a.At.Y).ThenBy(a => a.At.X).ThenBy(a => a.Order).ToList();
        var parent = Enumerable.Range(0, anchors.Count).ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }

        // União-busca, olhando só os baús dos baldes vizinhos.
        var cells = new Dictionary<(int, int), List<int>>();
        for (var i = 0; i < anchors.Count; i++)
        {
            var at = anchors[i].At;
            int cx = (int)Math.Floor(at.X / Reach), cy = (int)Math.Floor(at.Y / Reach);
            for (var x = cx - 1; x <= cx + 1; x++)
                for (var y = cy - 1; y <= cy + 1; y++)
                {
                    if (!cells.TryGetValue((x, y), out var near)) continue;
                    foreach (var j in near)
                        if (Vec2.Distance(at, anchors[j].At) <= Reach + 1e-6 && Root(i) != Root(j) &&
                            ground.CanJoin(anchors[j].At, at))
                            parent[Root(i)] = Root(j);
                }
            if (!cells.TryGetValue((cx, cy), out var own)) cells[(cx, cy)] = own = [];
            own.Add(i);
        }

        return Enumerable.Range(0, anchors.Count)
            .GroupBy(Root)
            .OrderBy(g => g.Min())
            .Select(g => g.Order().Select(i => anchors[i]).ToList())
            .ToList();
    }
}
