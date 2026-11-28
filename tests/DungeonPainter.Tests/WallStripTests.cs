using DungeonPainter.Core;
using SkiaSharp;

namespace DungeonPainter.Tests;

/// <summary>A malha das paredes: sem dobras, sem entortar a textura, e as faixas de um lado só.</summary>
public class WallStripTests
{
    private static List<Vec2> Pixels(IReadOnlyList<Vec2> loop, double cell) => loop.Select(p => p * cell).ToList();

    private static Vec2 Direction(IReadOnlyList<Vec2> p, int i) => (p[(i + 1) % p.Count] - p[i]).Unit;

    [Fact]
    public void NenhumaBordaDaMalhaAndaParaTras()
    {
        for (var seed = 1; seed <= 60; seed++)
        {
            var map = GeometryCleanupTests.Scribbles(seed).Map;
            foreach (var loop in map.Loops)
            {
                var points = Pixels(loop, 64);
                foreach (var width in new[] { 7.0, 12, 32 })
                {
                    var quads = WallStrip.Quads(points, width, width);
                    for (var i = 0; i < quads.Length; i++)
                    {
                        var direction = Direction(points, i);
                        Assert.True((quads[i].EndTop - quads[i].StartTop).Dot(direction) > -1e-3, $"Semente {seed}.");
                        Assert.True((quads[i].EndBottom - quads[i].StartBottom).Dot(direction) > -1e-3);
                    }
                }
            }
        }
    }

    [Fact]
    public void AEsquadriaNaoEntortaATextura()
    {
        // Um retângulo: em cada trecho a textura é a projeção na direção dele, sem cisalhar.
        var points = Pixels([new(2, 2), new(10, 2), new(10, 7), new(2, 7)], 64);

        var (positions, textures) = WallStrip.Mesh(points, 256, 32, 20, 44);

        Assert.Equal(4 * 6, positions.Length);
        var along = 0.0;
        var total = Geo.Perimeter(points);
        var stretch = Math.Round(total / 256) * 256 / total;
        for (var i = 0; i < points.Count; i++)
        {
            var direction = Direction(points, i);
            for (var k = i * 6; k < i * 6 + 6; k++)
            {
                Vec2 q = positions[k];
                Assert.Equal((along + (q - points[i]).Dot(direction)) * stretch, textures[k].X, 2);
                Assert.Equal(32 - (q - points[i]).Dot(direction.Perp), textures[k].Y, 2);
            }
            along += Vec2.Distance(points[i], points[(i + 1) % points.Count]);
        }
    }

    [Fact]
    public void DenteEParedeFinaNaoEntortamOsVizinhos()
    {
        // Uma língua de rocha de 0,3: as duas paredes continuam retas ao lado dela.
        var points = Pixels([new(2, 9), new(9, 9), new(9, 11), new(9.3, 11), new(9.3, 9), new(16, 9),
            new(16, 14), new(2, 14)], 100);

        var quads = WallStrip.Quads(points, 25, 25);

        foreach (var i in new[] { 1, 3 }) // os dois lados da língua
        {
            var direction = Direction(points, i);
            Assert.Equal(25, Math.Abs((quads[i].StartTop - points[i]).Dot(direction.Perp)), 3);
            Assert.Equal(25, Math.Abs((quads[i].EndTop - points[(i + 1) % points.Count]).Dot(direction.Perp)), 3);
        }
    }

    [Fact]
    public void ContornosDoDesenhoUsamOsVerticesExatos()
    {
        var sketch = new FreeSketch(20, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(3.03, 4.01), new(15.07, 4.01), new(15.07, 13.99), new(3.03, 13.99)]));

        var contour = Assert.Single(WallStrip.Contours(sketch.Geometry.Floor));

        Assert.Equal(4, contour.Count);
        Assert.Contains(new SKPoint(15.07f, 4.01f), contour);
        Assert.Equal(4, Assert.Single(sketch.FloorContours()).Count);
    }

    private static SKImage Strip(int width, int height, params (int From, int To, SKColor Color)[] bands)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            foreach (var (from, to, color) in bands)
            {
                using var paint = new SKPaint { Color = color };
                canvas.DrawRect(new SKRect(0, from, width, to), paint);
            }
        }
        return SKImage.FromBitmap(bitmap);
    }

    [Fact]
    public void AMalhaCobreSoAsLinhasQueAparecem()
    {
        using var strip = Strip(800, 200, (65, 135, SKColors.Red));

        Assert.Equal((64, 136), WallStrip.ContentRows(strip));
    }

    public static IEnumerable<object[]> BothWays => [[false, "Bottom"], [true, "Bottom"], [false, "Top"], [true, "Top"]];

    [Theory]
    [MemberData(nameof(BothWays))]
    public void FaixaDeUmLadoViraABordaEscolhidaParaOChao(bool reversed, string edge)
    {
        var side = Enum.Parse<StripEdge>(edge);
        var sketch = new FreeSketch(30, 24);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(4, 4), new(22, 4), new(22, 18), new(4, 18)]));
        sketch.Erase([new(13, 11)], 4); // um buraco: o chão fica por fora dele
        var map = sketch.Map;

        foreach (var loop in map.Loops)
        {
            var contour = loop.Select(p => p.ToSKPoint()).ToList();
            if (reversed) contour.Reverse();

            var oriented = WallStrip.Orient(contour, p => map.IsFloor(p), side);
            var points = Pixels(oriented.Select(p => (Vec2)p).ToList(), 1);
            var (positions, textures) = WallStrip.Mesh(points, 4, 0.1, 0, 0.3);

            // As linhas de baixo (v = 0,3) ou de cima (v = 0) da imagem ficam do lado do chão.
            var floorRow = side == StripEdge.Bottom ? 0.3f : 0f;
            for (var i = 0; i < positions.Length; i++)
            {
                if (Math.Abs(textures[i].Y - 0.1f) < 1e-4) continue;
                var towardFloor = Math.Abs(textures[i].Y - floorRow) < 1e-4;
                var clearance = map.Clearance(positions[i]);
                Assert.True(towardFloor ? clearance > -1e-3 : clearance < 1e-3,
                    $"Canto {positions[i]} (v {textures[i].Y}) do lado errado.");
            }
        }
    }

    [Fact]
    public void ORecorteDaCavernaNaoPintaOChaoVizinho()
    {
        // Duas salas com 0,2 de rocha entre elas e uma faixa que avança 30 px (0,94 célula) pela rocha.
        using var strip = Strip(64, 40, (0, 40, SKColors.Red));
        var sketch = new FreeSketch(20, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 5), new(9, 5), new(9, 15), new(2, 15)]));
        sketch.Add(new SketchShape(ShapeKind.Room, [new(9.2, 5), new(16, 5), new(16, 15), new(9.2, 15)]));
        using var clip = WallStrip.RockAndBand(sketch.Geometry.Floor, 0.18);

        SKColor PaintedAt(SKPath? limit, int x, int y)
        {
            using var bitmap = new SKBitmap(new SKImageInfo(640, 640, SKColorType.Rgba8888, SKAlphaType.Opaque));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.Black);
                var options = new StripOptions { Anchor = 0.75, IsFloor = p => sketch.IsFloor(p.X, p.Y), Clip = limit };
                foreach (var contour in WallStrip.Contours(sketch.Geometry.Floor))
                    WallStrip.Draw(canvas, contour, strip, 32, options);
            }
            return bitmap.GetPixel(x, y);
        }

        // 9,69 células: chão da sala da direita, que a rocha da parede da esquerda alcança.
        Assert.Equal(SKColors.Red, PaintedAt(null, 310, 320));
        Assert.Equal(SKColors.Black, PaintedAt(clip, 310, 320));
        // A parede continua inteira na rocha e na beirada do próprio chão.
        Assert.Equal(SKColors.Red, PaintedAt(clip, 291, 320));
        Assert.Equal(SKColors.Red, PaintedAt(clip, 286, 320));
    }

    [Fact]
    public void FaixaDeUmLadoComAncoraDesenhaQuaseTudoParaOChao()
    {
        // Como a parede de caverna: a borda de baixo para o chão e a âncora perto dela.
        using var strip = Strip(64, 40, (0, 20, SKColors.Red), (20, 40, SKColors.Lime));
        var sketch = new FreeSketch(20, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(5, 5), new(15, 5), new(15, 15), new(5, 15)]));
        using var bitmap = new SKBitmap(new SKImageInfo(640, 640, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Black);
            var options = new StripOptions { Anchor = 0.75, IsFloor = p => sketch.IsFloor(p.X, p.Y) };
            foreach (var contour in WallStrip.Contours(sketch.Geometry.Floor))
                WallStrip.Draw(canvas, contour, strip, 32, options);
        }

        // Na parede de cima (y = 5 células = 160 px): 30 px de faixa para a rocha, 10 para o chão.
        Assert.Equal(SKColors.Lime, bitmap.GetPixel(320, 166));   // chão: a borda de baixo
        Assert.Equal(SKColors.Black, bitmap.GetPixel(320, 173));  // além dela, nada
        Assert.Equal(SKColors.Red, bitmap.GetPixel(320, 138));    // rocha: a borda de cima
        Assert.Equal(SKColors.Black, bitmap.GetPixel(320, 126));
        // A parede da direita também vira para o chão.
        Assert.Equal(SKColors.Lime, bitmap.GetPixel(473, 320));
        Assert.Equal(SKColors.Red, bitmap.GetPixel(502, 320));
    }
}
