using InkDungeon.Core;

namespace InkDungeon.Tests;

public sealed class PaintToolsTests
{
    [Theory]
    [InlineData(StrokeKind.Room)]
    [InlineData(StrokeKind.Corridor)]
    public void OPincelPintaSoPorOndePassou(StrokeKind kind)
    {
        var sketch = new FreeSketch(40, 30);
        // Um contorno fechado continua um anel, e uma linha torta continua torta.
        Assert.True(sketch.PaintStroke([new(5, 5), new(20, 6.5), new(20, 20), new(5, 20), new(5, 5)], 2, kind));

        Assert.True(sketch.IsFloor(12.5, 5.75)); // no meio do lado torto
        Assert.False(sketch.IsFloor(12.5, 4.2)); // acima dele
        Assert.False(sketch.IsFloor(12, 13));    // o miolo não é preenchido
        Assert.Equal(kind == StrokeKind.Room, sketch.IsRoom(5, 12));
        Assert.Equal(sketch.ToJson(), FreeSketch.FromJson(sketch.ToJson()).ToJson());
    }

    [Fact]
    public void UmCliqueDeixaUmaBolinha()
    {
        var sketch = new FreeSketch(30, 30);

        Assert.True(sketch.PaintStroke([new(10, 10)], 5, StrokeKind.Room));

        Assert.True(sketch.IsRoom(12.3, 10));
        Assert.False(sketch.IsFloor(12.2, 12.2)); // o canto de um quadrado ficaria pintado
    }

    [Fact]
    public void OCorredorPintadoQueEntraNaSalaGanhaPorta()
    {
        var sketch = new FreeSketch(40, 30);
        sketch.AddFigure(new(5, 5), new(15, 15), round: false, free: false);
        sketch.PaintStroke([new(14, 10), new(30, 10)], 1, StrokeKind.Corridor);

        var door = Assert.Single(PlacementEngine.Arrange(sketch, new PlacementOptions()).Pieces.OfType<DoorPiece>());

        Assert.InRange(door.Chord.Middle.X, 14.5, 15.7);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OQuadradoEOCirculoSaemPerfeitosParaQualquerLado(bool round)
    {
        // O arraste é torto (8 por 5) e para cima e à esquerda: o lado é o maior.
        var outline = FreeSketch.Figure(new(20, 20), new(12, 15), round, free: false);

        double Width() => outline.Max(p => p.X) - outline.Min(p => p.X);
        double Height() => outline.Max(p => p.Y) - outline.Min(p => p.Y);
        Assert.Equal(8, Width(), 6);
        Assert.Equal(8, Height(), 6);
        Assert.Equal(20, outline.Max(p => p.X), 6);
        Assert.Equal(20, outline.Max(p => p.Y), 6);
        if (round)
            Assert.All(outline, p => Assert.Equal(4, Math.Sqrt(Math.Pow(p.X - 16, 2) + Math.Pow(p.Y - 16, 2)), 6));
        else Assert.Equal(4, outline.Count);

        outline = FreeSketch.Figure(new(20, 20), new(12, 15), round, free: true);
        Assert.Equal(8, Width(), 6);
        Assert.Equal(5, Height(), 6);
    }

    [Fact]
    public void FiguraPequenaDemaisNaoDesenhaNada()
    {
        var sketch = new FreeSketch(30, 30);

        Assert.False(sketch.AddFigure(new(10, 10), new(10.4, 10.3), round: true, free: false));

        Assert.Empty(sketch.Shapes);
    }
}
