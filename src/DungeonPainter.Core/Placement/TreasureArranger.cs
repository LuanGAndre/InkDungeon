namespace DungeonPainter.Core;

/// <summary>
/// Os baús: um sozinho; dois viram um baú grande; três a cinco, um tesouro; seis ou mais, um monte de
/// tesouro com ouro, baús e joias. Uma fileira bem espaçada continua fileira, e num corredor estreito
/// eles vão em fila encostados num lado. Só se juntam os que se alcançam sem rocha, grade, porta ou
/// buraco no caminho.
/// </summary>
internal static class TreasureArranger
{
    public static void Arrange(PlacementContext context)
    {
        var items = context.Unclaimed(Tile.Treasure).ToList();
        if (items.Count == 0) return;

        var ground = new TreasureGround(context);
        var composer = new TreasureComposer(context, ground, TreasureArt.FamilyOf(context.Options.TreasureStyle));

        var anchors = new List<TreasureAnchor>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            if (TreasureGrouping.AnchorOf(items[i], ground) is { } at)
                anchors.Add(new TreasureAnchor(items[i], at, i));
            else context.Add(composer.Buried(items[i]));
        }

        // Primeiro os baús que mandam em todos os grupos; depois o ouro e os menores, que desviam deles.
        var clusters = TreasureGrouping.Group(anchors, ground).Select(composer.Plan).ToList();
        foreach (var cluster in clusters)
        {
            context.Add(composer.Compose(cluster));
            foreach (var chest in cluster.Chests) context.Block(chest.Box);
        }
    }
}
