using InkDungeon.Core;
using InkDungeon.Core.Generation;

namespace InkDungeon.Tests;

public sealed class VillageTests
{
    private static readonly string[] Outdoors =
    [
        "fountain", "market-stall", "market-cart", "bench-park", "notice-board", "lamp-post", "tree", "bush",
        "flowers", "grass-tuft",
    ];

    private static GeneratedMap Village(int seed, int width, int height, bool furnish = true) => SketchGenerator.Generate(
        seed, new SketchGeneratorOptions { Width = width, Height = height, Style = LayoutStyle.Village, Furnish = furnish });

    // Pontos de chão numa malha de 0,25 que se alcançam a partir do primeiro, e quantos há ao todo.
    private static (int Reached, int Total) Walk(FreeSketch sketch)
    {
        const double step = 0.25;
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

    [Theory]
    [InlineData(24, 24, 1)]
    [InlineData(46, 36, 7)] // casas maiores, com vários cômodos, e um ou outro jardim
    [InlineData(90, 70, 30)]
    public void TodaCasaTemPortaMoveisEDaParaARua(int width, int height, int atLeast)
    {
        for (var seed = 1; seed <= 4; seed++)
        {
            var map = Village(seed, width, height);
            var sketch = map.Sketch;

            Assert.Equal(LayoutStyle.Village, map.Layout.Style);
            Assert.True(map.Layout.Rooms.Count >= atLeast, $"semente {seed}: {map.Layout.Rooms.Count} casas");
            var (reached, total) = Walk(sketch);
            Assert.True(reached == total, $"semente {seed}: {total - reached} pontos trancados");
            Assert.Equal(map.Layout.Rooms.Count, sketch.Items.Count(i => i.Type == Tile.Door));
            foreach (var room in map.Layout.Rooms)
            {
                var b = room.Bounds;
                bool Inside(SketchItem i) => i.X > b.X0 && i.X < b.X1 && i.Y > b.Y0 && i.Y < b.Y1;
                Assert.Contains(sketch.Items, i => i.Type == Tile.Decor && Inside(i));
            }
            // Do lado de fora só o que é de rua: nada de tocha, teia nem entulho.
            Assert.All(sketch.Items.Where(i => i.Type == Tile.Decor && !sketch.IsRoom(i.X, i.Y) &&
                    !map.Layout.Rooms.Any(r => r.Bounds.Inflate(1).Contains((int)i.X, (int)i.Y))),
                i => Assert.Contains(i.Prop, Outdoors));
        }
    }

    [Fact]
    public void ARuaEPinturaSobreOChaoDeForaEABeiradaFicaAberta()
    {
        var map = Village(7, 46, 36, furnish: false);
        var sketch = map.Sketch;
        using var streets = sketch.Streets();

        Assert.False(streets.IsEmpty);
        Assert.All(map.Layout.Rooms, r => Assert.False(streets.Contains((float)r.Bounds.Cx, (float)r.Bounds.Cy)));
        var outer = sketch.Map.Loops.Where(sketch.IsOpenEdge).ToList();
        Assert.Single(outer);
        Assert.Equal(sketch.ToJson(), FreeSketch.FromJson(sketch.ToJson()).ToJson());
        Assert.Equal(sketch.ToJson(), Village(7, 46, 36, furnish: false).Sketch.ToJson()); // mesma semente
        // Um desenho sem ruas continua com a parede em toda a volta.
        var plain = new FreeSketch(20, 20);
        plain.Add(new SketchShape(ShapeKind.CorridorArea, [new(1, 1), new(19, 1), new(19, 19), new(1, 19)]));
        Assert.DoesNotContain(plain.Map.Loops, plain.IsOpenEdge);
    }

    [Fact]
    public void MapaPequenoDemaisParaVilaViraUmaCasa() =>
        Assert.Equal(LayoutStyle.Building, Village(1, 20, 30, furnish: false).Layout.Style);
}
