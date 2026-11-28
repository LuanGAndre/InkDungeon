using DungeonPainter.Core;
using DungeonPainter.Core.Generation;

namespace DungeonPainter.Tests;

/// <summary>
/// Mapas grandes, em que o Skia desiste de contas com o contorno inteiro: a borracha tem que apagar,
/// o piso tem que voltar a ser de sala e nada pode sair do mapa.
/// </summary>
public class GeometryLargeMapTests
{
    private static FreeSketch Generate(LayoutStyle style, int seed, int width, int height)
    {
        var traps = MapCatalog.Traps.Select(t => t.Name).Where(n => n != MapCatalog.CustomTrap).ToList();
        return SketchGenerator.Generate(
            seed, new SketchGeneratorOptions { Width = width, Height = height, Style = style, TrapKinds = traps }).Sketch;
    }

    [Theory]
    [InlineData(LayoutStyle.Cave, 331, 100, 59.613, 11.746, 1)]
    [InlineData(LayoutStyle.Building, 106, 200, 22.252, 182.261, 1)]
    [InlineData(LayoutStyle.Ruins, 107, 200, 168.226, 25.992, 2)]
    public void ABorrachaApagaNosMapasGeradosGrandes(
        LayoutStyle style, int seed, int side, double x, double y, int size)
    {
        var sketch = Generate(style, seed, side, side);
        Assert.True(sketch.IsFloor(x, y));

        Assert.True(sketch.Erase([new(x, y)], size));

        Assert.False(sketch.Map.IsFloor(new Vec2(x, y)));
        Assert.Null(sketch.Geometry.CleanupError);
    }

    [Fact]
    public void ABorrachaNaRochaContinuaSemFazerNada()
    {
        var sketch = Generate(LayoutStyle.Cave, 331, 100, 100);
        var shapes = sketch.Shapes.Count;

        Assert.False(sketch.Erase([new(0.5, 0.5)], 0.5));

        Assert.Equal(shapes, sketch.Shapes.Count);
    }

    [Fact]
    public void ApagarERiscarPorCimaNumaCavernaGrandeVoltaAoPisoDeSala()
    {
        var sketch = Generate(LayoutStyle.Cave, 1001, 120, 90);
        Assert.True(sketch.Erase([new(76.2, 54.9), new(76.6, 54.9)], 1));

        sketch.Draw([new(74.4, 54.9), new(76.4, 54.9), new(78.4, 54.9)], 2);

        Assert.True(sketch.Map.IsRoom(new Vec2(76.4, 54.9)));
        Assert.Null(sketch.Geometry.CleanupError);
        Assert.Empty(sketch.Geometry.SkippedSteps);
    }

    /// <summary>O Skia desistia de tirar a vizinhança do traço do mapa inteiro, e a limpeza toda caía.</summary>
    [Fact]
    public void UmCorredorNumPredioEnormeNaoPerdeALimpeza()
    {
        var sketch = SketchGenerator.Generate(
            2, new SketchGeneratorOptions { Width = 200, Height = 200, Style = LayoutStyle.Building }).Sketch;

        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(48, 10), new(49.5, 7), new(51, 4)], 2));

        Assert.Null(sketch.Geometry.CleanupError);
    }

    /// <summary>
    /// Um corredor riscado até a beirada: o recorte da faixa de rocha falhava calado, e o chão saía da
    /// imagem, sem parede no fim.
    /// </summary>
    [Theory]
    [InlineData(100, 100)]
    [InlineData(150, 150)]
    public void CorredorAteABeiradaNaoSaiDoMapa(int width, int height)
    {
        for (var seed = 41; seed <= 42; seed++)
        {
            var cave = Generate(LayoutStyle.Cave, seed, width, height);
            var random = new Random(seed);
            for (var side = 0; side < 4; side++)
            {
                var from = Vec2.Zero;
                for (var i = 0; i < 20000 && !cave.Map.IsRoom(from); i++)
                    from = new Vec2(random.NextDouble() * width, random.NextDouble() * height);
                var to = side switch
                {
                    0 => new Vec2(0, from.Y),
                    1 => new Vec2(width, from.Y),
                    2 => new Vec2(from.X, 0),
                    _ => new Vec2(from.X, height),
                };
                var sketch = cave.Clone();

                sketch.Draw([from.ToStrokePoint(), ((from + to) / 2).ToStrokePoint(), to.ToStrokePoint()], 2);

                var floor = sketch.Geometry.Floor.TightBounds;
                Assert.True(
                    floor.Left >= 0.97 && floor.Top >= 0.97 && floor.Right <= width - 0.97 &&
                    floor.Bottom <= height - 0.97, $"caverna {seed}, lado {side}: {floor}");
                Assert.Null(sketch.Geometry.CleanupError);
            }
        }
    }
}
