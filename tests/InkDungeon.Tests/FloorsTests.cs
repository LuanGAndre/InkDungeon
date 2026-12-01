using InkDungeon.Core;

namespace InkDungeon.Tests;

public sealed class FloorsTests
{
    [Fact]
    public void CadaAndarTemOSeuDesenhoETodosVaoNoMesmoArquivo()
    {
        var ground = new FreeSketch(30, 20);
        ground.AddFigure(new(3, 3), new(25, 17), round: false, free: true);
        ground.AddItem(new SketchItem(Tile.Treasure, 8, 8));

        var upper = ground.AddFloor(sameWalls: true);
        Assert.Equal((1, 2), (upper.FloorIndex, upper.FloorCount));
        Assert.True(upper.IsFloor(10, 10));
        Assert.Empty(upper.Items);
        upper.AddItem(new SketchItem(Tile.Treasure, 20, 12));
        upper.AddItem(new SketchItem(Tile.Treasure, 5, 14));

        var attic = upper.AddFloor(sameWalls: false);
        Assert.False(attic.IsFloor(10, 10));

        var back = FreeSketch.FromJson(attic.ToJson());
        Assert.Equal((2, 3), (back.FloorIndex, back.FloorCount));
        Assert.Single(back.SwitchFloor(0).Items);
        Assert.Equal(2, back.SwitchFloor(0).SwitchFloor(1).Items.Count);
        Assert.Equal(3, back.Clone().FloorCount);

        var without = back.SwitchFloor(1).RemoveFloor();
        Assert.Equal((0, 2), (without.FloorIndex, without.FloorCount));
        Assert.Single(without.Items);
        Assert.False(without.SwitchFloor(1).IsFloor(10, 10));
    }

    [Fact]
    public void UmAndarEstragadoNaoDerrubaODesenho()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.AddFigure(new(3, 3), new(25, 17), round: false, free: true);
        var json = sketch.AddFloor(sameWalls: true).ToJson();
        var broken = System.Text.RegularExpressions.Regex.Replace(
            json, "\"OtherFloors\"\\s*:\\s*\\[", "$0 \"lixo\",", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Assert.NotEqual(json, broken);

        var back = FreeSketch.FromJson(broken);

        Assert.Equal(2, back.FloorCount);
        Assert.True(back.IsFloor(10, 10));
    }
}
