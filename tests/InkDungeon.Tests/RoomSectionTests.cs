using InkDungeon.Core;

namespace InkDungeon.Tests;

public sealed class RoomSectionTests
{
    // Uma sala de 24 x 14 células, de x = 3 a 27 e de y = 3 a 17.
    private static FreeSketch Hall()
    {
        var sketch = new FreeSketch(40, 24);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(3, 3), new(27, 3), new(27, 17), new(3, 17)]));
        return sketch;
    }

    // Pontos de chão numa malha de 0,2 que se alcançam a partir do primeiro, e quantos há ao todo.
    private static (int Reached, int Total) Walk(FreeSketch sketch)
    {
        const double step = 0.2;
        var floor = new HashSet<(int, int)>();
        for (var i = 0; i < sketch.Width / step; i++)
            for (var j = 0; j < sketch.Height / step; j++)
                if (sketch.IsFloor((i + 0.5) * step, (j + 0.5) * step))
                    floor.Add((i, j));
        var seen = new HashSet<(int, int)> { floor.First() };
        var open = new Queue<(int I, int J)>(seen);
        while (open.TryDequeue(out var at))
            foreach (var next in new[] { (at.I + 1, at.J), (at.I - 1, at.J), (at.I, at.J + 1), (at.I, at.J - 1) })
                if (floor.Contains(next) && seen.Add(next))
                    open.Enqueue(next);
        return (seen.Count, floor.Count);
    }

    [Fact]
    public void QualquerSorteioDeixaTudoLigadoENaoSaiUniforme()
    {
        var layouts = new HashSet<string>();
        var crossed = 0;
        for (var seed = 1; seed <= 25; seed++)
        {
            var sketch = Hall();

            Assert.True(sketch.Divide(5, 5, 5, seed));

            var (reached, total) = Walk(sketch);
            Assert.True(reached == total, $"semente {seed}: {total - reached} pontos isolados");
            var walls = sketch.Shapes.Where(s => s.Partition).ToList();
            layouts.Add(string.Join(';', walls.SelectMany(w => w.Points).Select(p => $"{p.X:0.0},{p.Y:0.0}")));
            // Há paredes nos dois sentidos em parte dos sorteios.
            if (walls.Select(w => w.Points.Max(p => p.X) - w.Points.Min(p => p.X) < 0.4).Distinct().Count() == 2)
                crossed++;
        }
        Assert.Equal(25, layouts.Count);
        Assert.True(crossed >= 8, $"só {crossed} sorteios com paredes cruzadas");
    }

    [Fact]
    public void TirarAsSecoesDevolveASalaInteira()
    {
        var sketch = Hall();
        var shapes = sketch.Shapes.Count;
        Assert.False(sketch.HasSections(5, 5));
        Assert.True(sketch.Divide(5, 5, 4, 7));
        Assert.True(Furnisher.Run(sketch, 3, null, FurnishingModels.Named("Taverna de madeira")).Added > 0);
        var floorItem = sketch.Items.First(i => i.Prop is "table" or "table-round");
        // Dividir de novo troca as paredes, sem somar com as antigas.
        var walls = sketch.Shapes.Count;
        Assert.True(sketch.Divide(5, 5, 4, 7));
        Assert.Equal(walls, sketch.Shapes.Count);
        Assert.True(FreeSketch.FromJson(sketch.ToJson()).HasSections(5, 5));

        Assert.True(sketch.ClearSections(5, 5));

        Assert.Equal(shapes, sketch.Shapes.Count);
        Assert.False(sketch.ClearSections(5, 5));
        for (var x = 3.5; x < 27; x += 0.25) Assert.True(sketch.IsRoom(x, 10));
        Assert.Contains(floorItem.Prop, sketch.Items.Select(i => i.Prop));
    }

    [Fact]
    public void AParedeNaoFechaABocaDeUmCorredor()
    {
        for (var seed = 1; seed <= 25; seed++)
        {
            var sketch = Hall();
            sketch.Draw([new(12, 16), new(12, 22)], 2, StrokeKind.Corridor);

            Assert.True(sketch.Divide(5, 5, 4, seed));

            for (var x = 11.2; x < 12.9; x += 0.2)
                Assert.True(sketch.IsFloor(x, 16.8), $"semente {seed}: boca fechada em x = {x}");
        }
    }

    [Fact]
    public void ASalaDivididaContinuaUmaSoEOTerrenoNaoSePerde()
    {
        var sketch = Hall();
        sketch.SetTerrain(15, 10, "Esgoto");

        for (var seed = 1; seed <= 10; seed++)
        {
            Assert.True(sketch.Divide(5, 5, 5, seed));
            Assert.Equal("Esgoto", sketch.TerrainAt(5, 5));
            Assert.Equal("Esgoto", sketch.TerrainAt(25, 15));
        }
    }

    [Fact]
    public void SoSalaGrandeOBastanteSeDivide()
    {
        var sketch = Hall();

        Assert.Equal(FreeSketch.MaxRoomSections, sketch.MaxSections(5, 5));
        Assert.False(sketch.Divide(5, 5, FreeSketch.MaxRoomSections + 1, 1));
        Assert.False(sketch.Divide(5, 5, 1, 1));
        Assert.False(sketch.Divide(35, 20, 2, 1)); // rocha

        var small = new FreeSketch(20, 20);
        small.Add(new SketchShape(ShapeKind.Room, [new(3, 3), new(8, 3), new(8, 8), new(3, 8)]));
        Assert.Equal(1, small.MaxSections(5, 5));
    }
}
