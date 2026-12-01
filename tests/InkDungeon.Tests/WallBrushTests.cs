using InkDungeon.Core;

namespace InkDungeon.Tests;

public sealed class WallBrushTests
{
    private static FreeSketch Hall()
    {
        var sketch = new FreeSketch(40, 24);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(3, 3), new(27, 3), new(27, 17), new(3, 17)]));
        return sketch;
    }

    [Fact]
    public void AParedeRiscadaFicaPorOndePassouESaiComAsInternas()
    {
        var sketch = Hall();
        sketch.SetTerrain(12, 9, "Esgoto"); // a marca fica debaixo da parede

        // Um L fino: o meio dos pontos dela cai no chão, longe de qualquer parede.
        Assert.True(sketch.PaintWall([new(12, 3), new(12, 11), new(20, 11)]));

        Assert.False(sketch.IsFloor(12, 6));
        Assert.False(sketch.IsFloor(16, 11));
        Assert.True(sketch.IsFloor(12.4, 6) && sketch.IsFloor(11.6, 6)); // fina
        Assert.True(sketch.IsRoom(16, 8));
        Assert.Equal("Esgoto", sketch.TerrainAt(5, 15));
        Assert.True(FreeSketch.FromJson(sketch.ToJson()).HasSections(5, 5));

        Assert.True(sketch.ClearSections(5, 5));

        Assert.True(sketch.IsRoom(12, 6) && sketch.IsRoom(16, 11));
        Assert.Single(sketch.Shapes);
    }

    [Fact]
    public void CliqueSemArrasteERiscoNaRochaNaoFazemParede()
    {
        var sketch = Hall();

        Assert.False(sketch.PaintWall([new(10, 10)]));
        Assert.False(sketch.PaintWall([new(10, 10), new(10.2, 10)]));
        Assert.False(sketch.PaintWall([new(32, 20), new(38, 20)]));

        Assert.Single(sketch.Shapes);
    }
}
