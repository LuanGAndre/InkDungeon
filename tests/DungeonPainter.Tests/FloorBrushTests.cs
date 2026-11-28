using DungeonPainter.Core;

namespace DungeonPainter.Tests;

public class FloorBrushTests
{
    private static readonly StrokePoint[] OpenLine = [new(5, 5), new(12, 5.2), new(20, 5)];
    private static readonly StrokePoint[] Loop = [new(5, 5), new(15, 5), new(15, 15), new(5, 15), new(5, 5.5)];

    [Fact]
    public void PincelDeSalaPintaSalaSemFecharOContorno()
    {
        var sketch = new FreeSketch(30, 20);

        Assert.Equal(StrokeKind.Room, sketch.Draw(OpenLine, 3, StrokeKind.Room));

        Assert.True(sketch.IsRoom(12, 5));
        Assert.True(sketch.IsRoom(12, 6.2));
        Assert.False(sketch.IsFloor(12, 9));
    }

    [Fact]
    public void PincelDeSalaPreencheContornoFechado()
    {
        var sketch = new FreeSketch(30, 20);

        sketch.Draw(Loop, 3, StrokeKind.Room);

        Assert.True(sketch.IsRoom(10, 10));
    }

    [Fact]
    public void PincelDeCorredorNuncaViraSala()
    {
        var sketch = new FreeSketch(30, 20);

        Assert.Equal(StrokeKind.Corridor, sketch.Draw(Loop, 1, StrokeKind.Corridor));

        Assert.False(sketch.IsFloor(10, 10)); // o miolo continua rocha
        Assert.False(sketch.IsRoom(10, 5));
    }
}