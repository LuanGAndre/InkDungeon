using DungeonPainter.Core;
using SkiaSharp;

namespace DungeonPainter.Tests;

public sealed class TilesetTests : IDisposable
{
    private const int Cell = 40;

    // Arte sintética, uma cor por peça; os testes nunca usam arte da Forgotten Adventures.
    private readonly string _folder = Directory.CreateTempSubdirectory("masmorra-tileset-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Imagem de 200 px por célula, transparente, com retângulos pintados.</summary>
    private void Art(string name, SKColor color, params SKRectI[] rects)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(200, 200, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = color, IsAntialias = false };
            foreach (var rect in rects) canvas.DrawRect(rect, paint);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(_folder, name), data.ToArray());
    }

    private void Solid(string name, SKColor color) => Art(name, color, new SKRectI(0, 0, 200, 200));

    private Tileset Load(string json)
    {
        var path = Path.Combine(_folder, "tileset.json");
        File.WriteAllText(path, json);
        return Tileset.Load(path);
    }

    private static SKBitmap Render(Dungeon dungeon, Tileset? tileset)
    {
        using var stream = new MemoryStream();
        PngRenderer.Save(dungeon, stream, Cell, tileset: tileset);
        return SKBitmap.Decode(stream.ToArray());
    }

    private Tileset FullTileset()
    {
        // Faixa de 80 a 120 px, no meio da peça: cada braço vai do centro até a borda.
        var west = new SKRectI(0, 80, 120, 120);
        var east = new SKRectI(80, 80, 200, 120);
        var south = new SKRectI(80, 80, 120, 200);
        var north = new SKRectI(80, 0, 120, 120);
        Art("straight.png", SKColors.Red, west, east);
        Art("corner.png", SKColors.Red, east, south);
        Art("cross.png", SKColors.Red, west, east, north, south);
        Solid("rock.png", new SKColor(10, 10, 10));
        Solid("floor.png", SKColors.Green);
        Solid("corridor.png", SKColors.Blue);
        Art("door.png", SKColors.Yellow, new SKRectI(0, 80, 200, 120));

        return Load("""
            {
              // comentários e vírgula sobrando são aceitos
              "tiles": {
                "Wall": { "image": "rock.png", "straight": "straight.png", "corner": "corner.png", "cross": "cross.png" },
                "Floor": { "image": "floor.png" },
                "Corridor": { "image": "corridor.png" },
                "Door": { "image": "door.png" },
              }
            }
            """);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(42)]
    public void ParedeCobreExatamenteOContornoDoQueEhAndavel(int seed)
    {
        var dungeon = DungeonGenerator.Generate(seed);
        using var image = Render(dungeon, FullTileset());

        // No meio de cada trecho da grade há parede se, e só se, um lado é andável e o outro não.
        // Isto também confere a rotação de todas as peças.
        void Check(bool expected, int px, int py, string where)
        {
            var isWall = image.GetPixel(px, py) == SKColors.Red;
            Assert.True(expected == isWall, $"{where}, semente {seed}: parede esperada = {expected}.");
        }

        for (var y = 0; y < dungeon.Height; y++)
        {
            for (var x = 1; x < dungeon.Width; x++)
            {
                // Trecho vertical entre (x-1,y) e (x,y), testado perto das duas pontas.
                var boundary = dungeon.IsWalkable(x - 1, y) != dungeon.IsWalkable(x, y);
                var door = dungeon[x - 1, y] == Tile.Door || dungeon[x, y] == Tile.Door;
                if (door && !boundary) continue;
                Check(boundary, x * Cell + 1, y * Cell + Cell / 4, $"vertical ({x},{y}) em cima");
                Check(boundary, x * Cell + 1, y * Cell + 3 * Cell / 4, $"vertical ({x},{y}) embaixo");
            }
        }

        for (var y = 1; y < dungeon.Height; y++)
        {
            for (var x = 0; x < dungeon.Width; x++)
            {
                var boundary = dungeon.IsWalkable(x, y - 1) != dungeon.IsWalkable(x, y);
                var door = dungeon[x, y - 1] == Tile.Door || dungeon[x, y] == Tile.Door;
                if (door && !boundary) continue;
                Check(boundary, x * Cell + Cell / 4, y * Cell + 1, $"horizontal ({x},{y}) à esquerda");
                Check(boundary, x * Cell + 3 * Cell / 4, y * Cell + 1, $"horizontal ({x},{y}) à direita");
            }
        }
    }

    [Fact]
    public void PisoCorredorERochaUsamAsTexturas()
    {
        var dungeon = DungeonGenerator.Generate(42);
        using var image = Render(dungeon, FullTileset());

        for (var y = 0; y < dungeon.Height; y++)
        {
            for (var x = 0; x < dungeon.Width; x++)
            {
                SKColor? expected = dungeon[x, y] switch
                {
                    Tile.Floor => SKColors.Green,
                    Tile.Corridor => SKColors.Blue,
                    Tile.Wall => new SKColor(10, 10, 10),
                    _ => null,
                };
                if (expected is { } color)
                    Assert.Equal(color, image.GetPixel(x * Cell + Cell / 2, y * Cell + Cell / 2));
            }
        }
    }

    [Fact]
    public void PortaAtravessaOCorredor()
    {
        var dungeon = DungeonGenerator.Generate(42);
        using var image = Render(dungeon, FullTileset());
        var lying = 0;
        var standing = 0;

        for (var y = 0; y < dungeon.Height; y++)
        {
            for (var x = 0; x < dungeon.Width; x++)
            {
                if (dungeon[x, y] != Tile.Door) continue;
                var flat = !dungeon.IsWalkable(x - 1, y) && !dungeon.IsWalkable(x + 1, y);
                if (flat) lying++;
                else standing++;

                var onSide = image.GetPixel(x * Cell + Cell / 4, y * Cell + Cell / 2);
                var onTop = image.GetPixel(x * Cell + Cell / 2, y * Cell + Cell / 4);
                Assert.Equal(SKColors.Yellow, flat ? onSide : onTop);
                Assert.NotEqual(SKColors.Yellow, flat ? onTop : onSide);
            }
        }

        Assert.True(lying > 0 && standing > 0, "A semente precisa ter portas nas duas posições.");
    }

    [Fact]
    public void TilesetVazioCaiNasCoresChapadas()
    {
        var dungeon = DungeonGenerator.Generate(42);
        using var flat = Render(dungeon, null);
        using var empty = Render(dungeon, Load("{}"));

        // Sem arte, o piso, as paredes e os ícones são os das cores chapadas;
        // só a linha da grade muda, porque no tileset ela é translúcida.
        for (var y = 0; y < dungeon.Height; y++)
            for (var x = 0; x < dungeon.Width; x++)
                Assert.Equal(
                    flat.GetPixel(x * Cell + Cell / 2, y * Cell + Cell / 2),
                    empty.GetPixel(x * Cell + Cell / 2, y * Cell + Cell / 2));
    }

    [Fact]
    public void ArquivoAusenteEhListadoEViraCorChapada()
    {
        Solid("floor.png", SKColors.Green);
        Solid("straight.png", SKColors.Red);

        var tileset = Load("""
            { "tiles": {
                "Floor": { "image": "floor.png" },
                "Corridor": { "image": "sumiu.png" },
                "Wall": { "straight": "straight.png", "corner": "sem-canto.png", "cross": "sem-cruz.png" }
            } }
            """);

        Assert.NotNull(tileset.ImageFor(Tile.Floor));
        Assert.Null(tileset.ImageFor(Tile.Corridor));
        Assert.Null(tileset.Walls); // faltando uma peça, nenhuma é usada
        Assert.Equal(
            new[] { "sem-canto.png", "sem-cruz.png", "sumiu.png" },
            tileset.MissingFiles.Select(Path.GetFileName).Order(StringComparer.Ordinal));
        using var image = Render(DungeonGenerator.Generate(42), tileset);
    }

    [Fact]
    public void RootRelativoParteDaPastaDoJson()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "arte"));
        Solid(Path.Combine("arte", "floor.png"), SKColors.Green);

        var tileset = Load("""{ "root": "arte", "tiles": { "floor": { "image": "floor.png" } } }""");

        Assert.Equal(Path.Combine(_folder, "arte", "floor.png"), tileset.ImageFor(Tile.Floor));
        Assert.Empty(tileset.MissingFiles);
    }

    [Theory]
    [InlineData("{ nao é json")]
    [InlineData("""{ "tiles": { "Parede": { "image": "a.png" } } }""")]
    [InlineData("""{ "tiles": { "3": { "image": "a.png" } } }""")]
    [InlineData("""{ "tiles": { "Floor": { "imagem": "a.png" } } }""")]
    [InlineData("""{ "tiles": { "Floor": { "straight": "a.png" } } }""")]
    [InlineData("""{ "tiles": { "Wall": { "shade": 2 } } }""")]
    [InlineData("""{ "pixelsPerCell": 0 }""")]
    public void ErrosDeConfiguracaoSaoApontados(string json)
    {
        Assert.Throws<InvalidDataException>(() => Load(json));
    }

    [Fact]
    public void OExemploDoRepositorioEhValido()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "tileset.fa.json")))
            folder = folder.Parent;
        Assert.NotNull(folder);

        // A arte pode não estar nesta máquina; o que importa é o JSON ser aceito.
        var tileset = Tileset.Load(Path.Combine(folder.FullName, "tileset.fa.json"));

        Assert.Equal(200, tileset.PixelsPerCell);
    }
}
