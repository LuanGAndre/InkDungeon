using DungeonPainter.Core;

namespace DungeonPainter.Tests;

/// <summary>O formato desenhado à mão e onde o piso muda.</summary>
public class GeometryShapeTests
{
    private static double[] Turns(IReadOnlyList<Vec2> loop) => Enumerable.Range(0, loop.Count)
        .Select(i => Math.Abs(Geo.Turn(loop[(i + loop.Count - 1) % loop.Count], loop[i], loop[(i + 1) % loop.Count])))
        .ToArray();

    private static IReadOnlyList<Vec2> Drawn(IReadOnlyList<StrokePoint> stroke)
    {
        var sketch = new FreeSketch(30, 30);
        Assert.Equal(StrokeKind.Room, sketch.Draw(stroke));
        return Assert.Single(sketch.Map.Loops);
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(3, 0.15)]
    [InlineData(4, 0)]
    [InlineData(4, 0.15)]
    [InlineData(5, 0)]
    [InlineData(5, 0.15)]
    [InlineData(6, 0.15)]
    [InlineData(8, 0)]
    public void UmaSalaRedondaPequenaNaoViraOctogono(double radius, double wobble)
    {
        for (var seed = 0; seed < 8; seed++)
        {
            var random = new Random(seed);
            var phase = random.NextDouble() * 6.28;
            var count = (int)(radius * 25);
            var stroke = Enumerable.Range(0, count + 1).Select(i =>
            {
                var angle = phase + i * 2 * Math.PI / count;
                var r = radius + wobble * Math.Sin(3 * angle + phase) + wobble * (random.NextDouble() - 0.5) * 0.5;
                return new StrokePoint(15 + r * Math.Cos(angle), 15 + r * Math.Sin(angle));
            }).ToList();

            var sharpest = Turns(Drawn(stroke)).Max();

            Assert.True(sharpest < 25, $"desenho {seed}: uma quina de {sharpest:F0} graus");
        }
    }

    public static TheoryData<string, double[]> Polygons => new()
    {
        { "L", [5, 5, 17, 5, 17, 11, 11, 11, 11, 19, 5, 19] },
        { "triângulo", [5, 18, 13, 5, 21, 18] },
        { "losango", [15, 6, 23, 14, 15, 22, 7, 14] },
        { "quadrado pequeno torto", [10, 10, 14, 11, 13, 15, 9, 14] },
    };

    [Theory]
    [MemberData(nameof(Polygons))]
    public void PoligonosDesenhadosAMaoContinuamComAsQuinas(string name, double[] xy)
    {
        var corners = Enumerable.Range(0, xy.Length / 2).Select(i => new Vec2(xy[2 * i], xy[2 * i + 1])).ToList();
        foreach (var wobble in new[] { 0, 0.1 })
        {
            var random = new Random(3);
            var stroke = new List<StrokePoint>();
            for (var k = 0; k < corners.Count; k++)
            {
                Vec2 a = corners[k], b = corners[(k + 1) % corners.Count];
                var steps = (int)(Vec2.Distance(a, b) / 0.2);
                for (var i = 0; i < steps; i++)
                {
                    var p = Vec2.Lerp(a, b, (double)i / steps);
                    stroke.Add(new(p.X + wobble * (random.NextDouble() - 0.5), p.Y + wobble * (random.NextDouble() - 0.5)));
                }
            }
            stroke.Add(stroke[0]);

            var sharp = Turns(Drawn(stroke)).Count(t => t > 30);

            Assert.True(sharp == corners.Count, $"{name}, tremor {wobble}: {sharp} quinas");
        }
    }

    // ---------- O piso sob os vãos ----------

    private static FreeSketch ObliqueMouth(int width)
    {
        var sketch = new FreeSketch(22, 16);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(11, 2), new(20, 2), new(20, 14), new(11, 14)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(2, 13), new(12, 7)], width));
        return sketch;
    }

    private static List<DoorPiece> Doors(FreeSketch sketch, bool automatic = true) =>
        PlacementEngine.Arrange(sketch, new PlacementOptions { AutomaticDoors = automatic })
            .Pieces.OfType<DoorPiece>().ToList();

    [Theory]
    [InlineData(3, true)]  // largo demais para porta automática
    [InlineData(1, false)] // portas automáticas desligadas
    public void NumVaoTortoSemPortaOPisoDaSalaNaoEntraNoCorredor(int width, bool automatic)
    {
        var sketch = ObliqueMouth(width);
        var doors = Doors(sketch, automatic);
        Assert.Empty(doors);
        // A arrumação das peças continua vendo a sala até a corda do vão.
        Assert.True(sketch.Geometry.Rooms.TightBounds.Left < 10.9);

        var painted = sketch.Geometry.RoomsUnder(doors);

        Assert.True(painted.TightBounds.Left >= 10.99, $"piso de sala até x={painted.TightBounds.Left}");
        Assert.All(sketch.Geometry.RoomLoopsUnder(doors).SelectMany(l => l), p => Assert.True(p.X >= 10.99));
    }

    [Fact]
    public void ComAPortaDesenhadaOPisoMudaEmbaixoDela()
    {
        var sketch = ObliqueMouth(1);
        var doors = Doors(sketch);
        Assert.Single(doors);

        Assert.Same(sketch.Geometry.Rooms, sketch.Geometry.RoomsUnder(doors));
        Assert.Same(sketch.Map.RoomLoops, sketch.Geometry.RoomLoopsUnder(doors));
    }
}
