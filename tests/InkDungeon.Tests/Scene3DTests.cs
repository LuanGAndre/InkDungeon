using InkDungeon.Core;
using SkiaSharp;

namespace InkDungeon.Tests;

public sealed class Scene3DTests
{
    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(35, 48, 1)]
    [InlineData(-120, 70, 2.5)]
    public void OChaoDeitadoPelaMatrizCaiOndeAsParedesNascem(double yaw, double tilt, double zoom)
    {
        var camera = new Camera3D(yaw, tilt, zoom);
        foreach (var at in new Vec2[] { new(0, 0), new(30, 0), new(7, 19), new(30, 20), new(15, 10) })
        {
            var (point, matrix) = Scene3D.Project(at, 30, 20, 800, 600, camera);
            Assert.Equal(point.X, matrix.X, 0.1);
            Assert.Equal(point.Y, matrix.Y, 0.1);
        }
    }

    [Fact]
    public void AsParedesSobemEMudamAImagem()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.AddFigure(new(5, 5), new(25, 15), round: false, free: true);
        using var ground = SKImage.FromBitmap(SKBitmap.Decode(
            DrawingRenderer.Render(sketch, null, new DrawingOptions { CellSize = 16 }).Png));

        byte[] Look(double height)
        {
            using var image = new SKBitmap(400, 300);
            using (var canvas = new SKCanvas(image))
                Scene3D.Draw(canvas, 400, 300, ground, 16, sketch, SKColors.Gray, new Camera3D(WallHeight: height));
            return image.Bytes;
        }

        Assert.NotEqual(Look(0), Look(1.5));
    }
}
