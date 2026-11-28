namespace DungeonPainter.Core;

/// <summary>
/// Cercas, grades e barricadas: o que foi pintado lado a lado vira uma cerca contínua, com um poste
/// em cada barra, que segue o desenho e fecha em volta quando as pontas se encontram. Atravessa
/// corredores de parede a parede, entra nas paredes que estão perto e para nos batentes das portas.
/// Um bloco apertado vira um painel de barras paralelas, e uma barra sozinha se orienta pela
/// passagem, pela porta, pela parede ou pelo eixo da sala.
/// </summary>
internal static class BarrierArranger
{
    public static void Arrange(PlacementContext context)
    {
        var entries = context.UnclaimedTraps(TrapBehavior.Fence, TrapBehavior.Grate, TrapBehavior.Barricade)
            .ToList();
        if (entries.Count == 0) return;

        var floor = new BarrierFloor(context);
        var graph = BarrierGraph.Build(floor, entries);          // quem se liga com quem
        var groups = new int[graph.Nodes.Count];
        var runs = BarrierShaper.Shape(floor, graph, groups);    // a forma de cada trecho
        BarrierPieces.Add(context, graph, runs, groups);         // as peças
    }
}
