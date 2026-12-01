using InkDungeon.Core;

namespace InkDungeon.Tests;

public sealed class StreetAndBarTests
{
    [Fact]
    public void ARuaNumMapaVazioCriaOChaoESoAparecePorOndeFoiRiscada()
    {
        var sketch = new FreeSketch(30, 20);

        Assert.True(sketch.PaintStreet([new(3, 10), new(27, 10)], 3));

        Assert.True(sketch.IsFloor(5, 3) && !sketch.IsRoom(5, 3));
        using var streets = sketch.Streets();
        Assert.True(streets.Contains(15, 10.5f));
        Assert.False(streets.Contains(15, 4));
        Assert.Contains(sketch.Map.Loops, sketch.IsOpenEdge);
    }

    [Fact]
    public void ARuaNaoEntraSoNaRochaNemNumaSala()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.AddFigure(new(3, 3), new(12, 12), round: false, free: false);

        Assert.False(sketch.PaintStreet([new(5, 6), new(9, 6)], 2));    // dentro da sala
        Assert.False(sketch.PaintStreet([new(18, 15), new(26, 15)], 2)); // na rocha

        Assert.Single(sketch.Shapes);
    }

    [Fact]
    public void SalaoOvalGanhaBalcaoNaMaioriaDasVezes()
    {
        var model = FurnishingModels.Named("Taverna de madeira");
        var withBar = 0;
        var salons = 0;
        for (var seed = 1; seed <= 20; seed++)
        {
            var sketch = new FreeSketch(36, 28);
            sketch.AddFigure(new(3, 3), new(33, 25), round: true, free: true);
            var report = Furnisher.Run(sketch, seed, null, model);
            Assert.Empty(report.Errors);
            if (report.Rooms.All(r => r.Theme != DecorTheme.Tavern)) continue;
            salons++;
            if (sketch.Items.Any(i => i.Prop is "bar-counter" or "bar-counter-long")) withBar++;
        }
        Assert.True(salons >= 5 && withBar * 2 >= salons, $"balcão em {withBar} de {salons} salões");
    }
}
