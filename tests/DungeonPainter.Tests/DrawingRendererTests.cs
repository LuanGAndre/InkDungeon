using DungeonPainter.Core;
using SkiaSharp;

namespace DungeonPainter.Tests;

public sealed class DrawingRendererTests : IDisposable
{
    private const int Cell = 32;

    private readonly string _folder = Directory.CreateTempSubdirectory("masmorra-desenho-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Arte sintética: os testes nunca usam arte da Forgotten Adventures.</summary>
    private string Art(string name, int width, int height, SKColor color, SKRectI? area = null)
    {
        var path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = color };
            canvas.DrawRect(area ?? new SKRectI(0, 0, width, height), paint);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private Tileset Tiles(IReadOnlyList<TrapArt?>? traps = null, IReadOnlyDictionary<string, TrapArt?>? named = null)
    {
        // Faixa de parede: 800x200, vermelha só no meio da altura, como as da biblioteca.
        var strip = Art("faixa.png", 800, 200, SKColors.Red, new SKRectI(0, 65, 800, 135));
        var images = new Dictionary<Tile, string?>
        {
            [Tile.Wall] = Art("rocha.png", 200, 200, new SKColor(10, 10, 10)),
            [Tile.Floor] = Art("sala.png", 200, 200, SKColors.Lime),
            [Tile.Corridor] = Art("corredor.png", 200, 200, SKColors.Blue),
        };
        return Tileset.Create(200, images, walls: null, showGrid: false, traps: traps, namedTraps: named, wallStrip: strip);
    }

    private static SKBitmap Render(FreeSketch sketch, Tileset? tileset, int seed = 0)
    {
        var result = DrawingRenderer.Render(sketch, tileset, new DrawingOptions { CellSize = Cell, Seed = seed });
        return SKBitmap.Decode(result.Png);
    }

    private static SKColor At(SKBitmap image, double x, double y) => image.GetPixel((int)(x * Cell), (int)(y * Cell));

    [Fact]
    public void ParedeSegueUmContornoRedondo()
    {
        var sketch = new FreeSketch(30, 24);
        var circle = Draw.Circle(15, 12, 8).Take(40).Select(p => new StrokePoint(p.Item1, p.Item2)).ToList();
        sketch.Add(new SketchShape(ShapeKind.Room, circle));

        using var image = Render(sketch, Tiles());

        // A volta toda: parede no raio, piso para dentro e rocha para fora.
        for (var degrees = 0; degrees < 360; degrees += 3)
        {
            double cos = Math.Cos(degrees * Math.PI / 180), sin = Math.Sin(degrees * Math.PI / 180);
            var wall = At(image, 15 + 7.99 * cos, 12 + 7.99 * sin);
            Assert.True(wall is { Red: > 200, Green: < 60 }, $"Sem parede a {degrees} graus: {wall}.");
            Assert.Equal(SKColors.Lime, At(image, 15 + 7.4 * cos, 12 + 7.4 * sin));
            Assert.Equal(new SKColor(10, 10, 10), At(image, 15 + 8.6 * cos, 12 + 8.6 * sin));
        }
    }

    [Fact]
    public void ParedeSegueDiagonaisEQuinasSemDegraus()
    {
        var sketch = new FreeSketch(30, 24);
        StrokePoint[] triangle = [new(4, 20), new(15, 4), new(26, 20)];
        sketch.Add(new SketchShape(ShapeKind.Room, triangle));

        using var image = Render(sketch, Tiles());

        for (var side = 0; side < 3; side++)
        {
            StrokePoint a = triangle[side], b = triangle[(side + 1) % 3];
            for (var t = 0.05; t < 0.96; t += 0.02)
            {
                var color = At(image, a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
                Assert.True(color is { Red: > 200, Green: < 60 }, $"Falha no lado {side} em {t:F2}: {color}.");
            }
        }
        Assert.Equal(SKColors.Lime, At(image, 15, 15));
    }

    [Fact]
    public void BuracoNoMeioDaSalaTambemGanhaParede()
    {
        var sketch = new FreeSketch(30, 24);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(4, 4), new(26, 4), new(26, 20), new(4, 20)]));
        sketch.Erase([new(15, 12)], 4);

        using var image = Render(sketch, Tiles());

        Assert.True(At(image, 13, 12) is { Red: > 200, Green: < 60 });
        Assert.Equal(new SKColor(10, 10, 10), At(image, 15, 12));
    }

    [Fact]
    public void SalaECorredorUsamPisosDiferentes()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 4), new(10, 4), new(10, 16), new(2, 16)]));
        sketch.Add(new SketchShape(ShapeKind.Corridor, [new(9, 10.5), new(25, 10.5)]));

        using var image = Render(sketch, Tiles());

        Assert.Equal(SKColors.Lime, At(image, 6.5, 10.5));
        Assert.Equal(SKColors.Blue, At(image, 18.5, 10.5));
    }

    [Fact]
    public void CadaArmadilhaPintadaUsaSuaArteEAsSorteadasSaoRepartidas()
    {
        var sketch = new FreeSketch(30, 20);
        sketch.Add(new SketchShape(ShapeKind.Room, [new(2, 2), new(28, 2), new(28, 18), new(2, 18)]));
        sketch.Place(new SketchItem(Tile.Trap, 5.5, 5.5, "azul"));
        sketch.Place(new SketchItem(Tile.Trap, 8.5, 5.5, "sumiu")); // desconhecida: sorteada
        for (var i = 0; i < 6; i++) sketch.Place(new SketchItem(Tile.Trap, 5.5 + i * 3, 12.25));
        var white = new TrapArt(Art("branca.png", 200, 200, SKColors.White));
        var yellow = new TrapArt(Art("amarela.png", 200, 200, SKColors.Yellow));
        var tiles = Tiles(
            [white, yellow],
            new Dictionary<string, TrapArt?> { ["azul"] = new TrapArt(Art("azul.png", 200, 200, SKColors.Cyan)) });

        using var image = Render(sketch, tiles, seed: 7);
        using var again = Render(sketch, tiles, seed: 7);

        Assert.Equal(SKColors.Cyan, At(image, 5.5, 5.5));
        Assert.Contains(At(image, 8.5, 5.5), new[] { SKColors.White, SKColors.Yellow });
        var random = Enumerable.Range(0, 6).Select(i => At(image, 5.5 + i * 3, 12.25)).ToList();
        random.Add(At(image, 8.5, 5.5));
        Assert.InRange(Math.Abs(random.Count(c => c == SKColors.White) - random.Count(c => c == SKColors.Yellow)), 0, 1);
        Assert.Equal(image.Pixels, again.Pixels);
    }

    [Fact]
    public void SemArteDesenhaEmCoresChapadasEDesenhoVazioTambemFunciona()
    {
        var sketch = new FreeSketch(20, 16);
        using (var empty = Render(sketch, null)) Assert.Equal(new SKColor(18, 17, 22), At(empty, 10, 8));

        sketch.Add(new SketchShape(ShapeKind.Room, [new(3, 3), new(17, 3), new(17, 13), new(3, 13)]));
        using var image = Render(sketch, null);

        Assert.Equal(new SKColor(214, 203, 180), At(image, 10.5, 8.5));
        Assert.Equal(new SKColor(58, 54, 62), At(image, 10.5, 3));
        Assert.Equal((20 * Cell, 16 * Cell), (image.Width, image.Height));
    }

    [Fact]
    public void ImagemGrandeDemaisOuCelulaPequenaSaoRecusadas()
    {
        Assert.Throws<ArgumentException>(
            () => DrawingRenderer.Render(new FreeSketch(200, 200), null, new DrawingOptions { CellSize = 128 }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => DrawingRenderer.Render(new FreeSketch(20, 20), null, new DrawingOptions { CellSize = 4 }));
    }

    [Fact]
    public void CatalogoOfereceTodasAsFaixasDeParedeDaPasta()
    {
        var walls = Path.Combine("assets", "webp", "!Core_Settlements", "Structures", "Building", "Walls_and_Curbs");
        foreach (var file in new[]
                 {
                     "Wall_Stone_L/Wall_Stone_Earthy_L1_Straight_Path.webp",
                     "Wall_Stone_L/Wall_Stone_Slate_Metal_Gray_Spikes_L2_Straight_Path.webp",
                     "Wall_Stone_L/Wall_Corner_Stone_Earthy_L1_1x1.webp", // peça, não faixa
                     "Wall_Stone_G/Wall_Stone_Earthy_G_Straight_Path.webp", // já está na lista pronta
                     "Wall_Wood_E/Wall_Wood_Dark_E_Straight_Path.webp",
                 })
            Art(Path.Combine(walls, file), 8, 8, SKColors.Red);
        Directory.CreateDirectory(Path.Combine(_folder, "assets", "webp", "!Core_Settlements"));

        var all = MapCatalog.WallsIn(_folder);
        var found = all.Skip(MapCatalog.Walls.Count).ToList();

        Assert.Equal(new[] { "Pedra - modelo L", "Madeira - modelo E" }, found.Select(w => w.Name));
        Assert.Equal(
            new[] { "terrosa L1", "ardósia metal cinza espinhos L2" }, found[0].Colors.Select(c => c.Name));
        Assert.Equal(all.Count, all.Select(w => w.Name).Distinct().Count());

        var tileset = MapCatalog.CreateTileset(
            new MapStyle { Wall = found[0].Name, WallColor = found[0].Colors[1].Name, Trap = "" }, _folder);
        Assert.EndsWith("Wall_Stone_Slate_Metal_Gray_Spikes_L2_Straight_Path.webp", tileset.WallStrip);
        Assert.Null(tileset.Walls);
        Assert.DoesNotContain(tileset.MissingFiles, f => f.Contains("Walls_and_Curbs"));
    }
}
