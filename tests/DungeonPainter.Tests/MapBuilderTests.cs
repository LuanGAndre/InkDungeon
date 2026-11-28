using DungeonPainter.Core;
using SkiaSharp;

namespace DungeonPainter.Tests;

public class MapBuilderTests
{
    [Fact]
    public void SemArteGeraOMesmoPngDoDesenhistaChapado()
    {
        var result = MapBuilder.Build(new MapRequest { Seed = 42 });

        using var expected = new MemoryStream();
        PngRenderer.Save(DungeonGenerator.Generate(42), expected);

        Assert.Equal(expected.ToArray(), result.Png);
        Assert.Equal(PngRenderer.DefaultCellSize, result.CellSize);
        Assert.Empty(result.Encounters);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void TamanhoDaCelulaPedidoEhUsado()
    {
        var result = MapBuilder.Build(new MapRequest { Seed = 1, CellSize = 16 });

        using var image = SKBitmap.Decode(result.Png);
        Assert.Equal((60 * 16, 40 * 16), (image.Width, image.Height));
    }

    [Fact]
    public void ImagemGrandeDemaisEhRecusadaAntesDeDesenhar()
    {
        var request = new MapRequest { Options = new GeneratorOptions { Width = 200, Height = 150 }, CellSize = 128 };

        var error = Assert.Throws<ArgumentException>(() => MapBuilder.Build(request));

        Assert.Contains("megapixels", error.Message);
    }
}
