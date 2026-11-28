namespace DungeonPainter.Core;

/// <summary>
/// Transforma os objetos pintados num desenho em peças: portas que fecham o vão, barras que viram
/// cercas, baús juntos que viram tesouro... É uma função pura: o mesmo desenho com as mesmas opções
/// dá sempre as mesmas peças, na tela de desenho e na prévia. O desenho não é alterado.
/// </summary>
public static class PlacementEngine
{
    /// <summary>
    /// A ordem é a de prioridade: quem vem depois se ajeita em volta do que já está posto. A
    /// entrada e a saída mandam; depois portas, cercas, buracos, o que é grande, tesouros, áreas,
    /// peças soltas e, por último, móveis.
    /// </summary>
    private static readonly Action<PlacementContext>[] Steps =
    [
        FixtureArranger.ArrangeStairs,
        DoorArranger.Arrange,
        BarrierArranger.Arrange,
        FixtureArranger.ArrangePits,
        FixtureArranger.ArrangeLargeDevices,
        TreasureArranger.Arrange,
        AreaArranger.Arrange,
        FixtureArranger.ArrangeDevices,
        DecorArranger.Arrange,
        Leftovers.Arrange,
    ];

    public static MapLayout Arrange(FreeSketch sketch, PlacementOptions? options = null)
    {
        var context = new PlacementContext(sketch, options ?? new PlacementOptions());
        var errors = new List<Exception>();
        foreach (var step in Steps)
        {
            var mark = context.Mark();
            try
            {
                step(context);
            }
            catch (Exception ex)
            {
                // Uma falha num passo não derruba o mapa: os objetos dele viram peças simples.
                context.Rollback(mark);
                errors.Add(ex);
            }
        }
        return new MapLayout(context.Pieces, errors);
    }
}

/// <summary>Nada some: o que nenhum arrumador pegou vira uma peça simples, em cores chapadas.</summary>
internal static class Leftovers
{
    public static void Arrange(PlacementContext context)
    {
        foreach (var entry in context.UnclaimedTraps().ToList())
            context.Add(new ObjectPiece(entry.Profile, entry.At, 0.84, 0.84, 0, entry.Name, [entry.Item])
            {
                Flat =
                [
                    new FlatPart(
                        FlatRole.Trap, FlatShapes.RoundedRect(entry.At, 0.84, 0.84, 0, 0.2), entry.Profile?.Name),
                ],
            });

        foreach (var item in context.Items.Where(i => !context.IsClaimed(i)).ToList())
        {
            var at = new Vec2(item.X, item.Y);
            context.Add(item.Type switch
            {
                Tile.Door => new DoorPiece(
                    new Chord(at - Vec2.FromAngle(item.Angle ?? 0) * 0.5, at + Vec2.FromAngle(item.Angle ?? 0) * 0.5),
                    DoorForm.Loose, "Porta", [item])
                {
                    Flat = [new FlatPart(FlatRole.Door, FlatShapes.Rect(at, 1, 0.34, item.Angle ?? 0))],
                },
                Tile.Entrance or Tile.Exit => new StairsPiece(
                    item.Type, at, 0.9, 0.9, 0, item.Type == Tile.Entrance ? "Entrada" : "Saída", [item])
                {
                    Flat =
                    [
                        new FlatPart(
                            item.Type == Tile.Entrance ? FlatRole.Entrance : FlatRole.Exit,
                            FlatShapes.Circle(at, 0.45)),
                    ],
                },
                Tile.Treasure => new TreasurePiece(
                    TreasureTier.Chest, at, 0.45, [new ChestBox(at, 0.72, 0.47, 0)], "Baú", [item])
                {
                    Flat = [new FlatPart(FlatRole.Chest, FlatShapes.Rect(at, 0.72, 0.5, 0))],
                },
                _ => new DecorPiece(
                    item.Prop ?? "", at, 0.8, 0.8, item.Angle ?? 0, PieceLayer.Object, "Móvel", [item])
                {
                    Flat = [new FlatPart(FlatRole.Decor, FlatShapes.Rect(at, 0.8, 0.8, item.Angle ?? 0))],
                },
            });
        }
    }
}
