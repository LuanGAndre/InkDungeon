using DungeonPainter.Core;
using DungeonPainter.Core.Generation;

namespace DungeonPainter.Tests;

public class GeometryFallbackTests
{
    /// <summary>
    /// Num mapa gerado grande, o Skia desistia de uma conta por causa de um contorno que se toca longe do
    /// traço: a limpeza inteira (caverna) ou o piso dos vãos (cripta) ficava sem ser feita.
    /// </summary>
    [Theory]
    [InlineData(LayoutStyle.Cave, 1978751583, 179.354080937502, 87.83687568634603, 175.4527854125261, 84.26196872734556, 3)]
    [InlineData(LayoutStyle.Crypt, 497385089, 84.7506587583342, 37.40781997209779, 80.86117012186962, 36.85904159716286, 2)]
    public void RiscarUmMapaGeradoGrandeNaoPerdeALimpeza(
        LayoutStyle style, int seed, double fromX, double fromY, double toX, double toY, int width)
    {
        var traps = MapCatalog.Traps.Select(t => t.Name).Where(n => n != MapCatalog.CustomTrap).ToList();
        var sketch = SketchGenerator.Generate(
            seed, new SketchGeneratorOptions { Width = 200, Height = 200, Style = style, TrapKinds = traps }).Sketch;
        var from = new StrokePoint(fromX, fromY);
        var to = new StrokePoint(toX, toY);

        var drawn = sketch.Draw([from, new((from.X + to.X) / 2 + 1, (from.Y + to.Y) / 2), to], width);

        Assert.NotEqual(StrokeKind.None, drawn);
        Assert.Null(sketch.Geometry.CleanupError);
    }
}
