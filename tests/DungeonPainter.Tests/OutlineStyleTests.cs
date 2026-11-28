using DungeonPainter.Core;

namespace DungeonPainter.Tests;

public class OutlineStyleTests
{
    private static FreeSketch Wobbly()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(4.3, 4.2), new(15.6, 4.9), new(15.2, 13.8), new(4.7, 13.3)]));
        sketch.AddItem(new SketchItem(Tile.Treasure, 5.1, 5.1));
        return sketch;
    }

    [Fact]
    public void AlinharDeixaAsParedesRetasENaGrade()
    {
        var tidy = Wobbly().Styled(OutlineStyle.Tidy);

        var points = Assert.Single(tidy.Map.Loops);
        Assert.Equal(4, points.Count);
        Assert.All(points, p => Assert.True(p.X == Math.Round(p.X) && p.Y == Math.Round(p.Y)));
        for (var i = 0; i < points.Count; i++)
        {
            var next = points[(i + 1) % points.Count];
            Assert.True(points[i].X == next.X || points[i].Y == next.Y, "lado torto");
        }
        Assert.All(tidy.Items, item => Assert.True(tidy.IsFloor(item.X, item.Y)));
    }

    [Theory]
    [InlineData(OutlineStyle.Tidy)]
    [InlineData(OutlineStyle.Natural)]
    public void OQueFoiApagadoNaoVoltaComOContornoTratado(OutlineStyle style)
    {
        var sketch = Wobbly();
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(18.4, 3.3), new(24.6, 9.7), new(21.3, 16.4)], 2));
        sketch.Erase([new(18.4, 3.3), new(24.6, 9.7), new(21.3, 16.4)], 3);
        Assert.Single(sketch.Map.Loops);

        var styled = sketch.Styled(style);

        var loop = Assert.Single(styled.Map.Loops);
        Assert.All(loop, p => Assert.True(p.X < 17, $"pedaço que não está no desenho: {p}"));
    }

    [Fact]
    public void AlinharTransformaUmaSalaOvalEmRetangulo()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(new SketchShape(ShapeKind.Room,
            Enumerable.Range(0, 40).Select(i => i * Math.Tau / 40)
                .Select(a => new StrokePoint(14 + 6 * Math.Cos(a), 9 + 3.5 * Math.Sin(a))).ToList()));

        var tidy = sketch.Styled(OutlineStyle.Tidy);

        Assert.Equal(4, Assert.Single(tidy.Map.Loops).Count);
        Assert.True(tidy.IsRoom(14, 9));
    }

    [Fact]
    public void NaturalEntortaAsParedesSemMudarODesenhoNemPerderOChao()
    {
        var drawn = Wobbly();
        var original = drawn.ToJson();

        var cave = drawn.Styled(OutlineStyle.Natural);

        Assert.True(cave.Map.Loops.Sum(l => l.Count) > drawn.Map.Loops.Sum(l => l.Count) * 3);
        Assert.True(cave.IsRoom(10, 9));
        Assert.Null(cave.Geometry.CleanupError);
        Assert.Equal(original, drawn.ToJson());
        Assert.Same(drawn, drawn.Styled(OutlineStyle.AsDrawn));
    }
}