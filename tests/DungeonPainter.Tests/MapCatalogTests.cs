using DungeonPainter.Core;

namespace DungeonPainter.Tests;

public sealed class MapCatalogTests : IDisposable
{
    // Pastas vazias com os nomes dos pacotes; os testes não usam arte da Forgotten Adventures.
    private readonly string _root = Directory.CreateTempSubdirectory("masmorra-catalogo-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void PresetsSoUsamNomesQueExistemNasListas()
    {
        Assert.All(MapCatalog.Presets, preset =>
        {
            var style = preset.Style;
            var wall = Assert.Single(MapCatalog.Walls, w => w.Name == style.Wall);
            // Madeira tem cores próprias.
            Assert.Contains(wall.Colors, c => c.Name == style.WallColor);
            Assert.Contains(MapCatalog.Floors, c => c.Name == style.RoomFloor);
            Assert.Contains(MapCatalog.Floors, c => c.Name == style.CorridorFloor);
            Assert.Contains(MapCatalog.Backgrounds, c => c.Name == style.Background);
            Assert.Contains(MapCatalog.Doors, c => c.Name == style.Door);
            Assert.Contains(MapCatalog.Traps, c => c.Name == style.Trap);
            Assert.Contains(MapCatalog.Treasures, c => c.Name == style.Treasure);
        });
    }

    [Fact]
    public void SemOsPacotesDaErroClaro()
    {
        Assert.False(MapCatalog.HasArt(_root));
        var error = Assert.Throws<DirectoryNotFoundException>(() => MapCatalog.CreateTileset(new MapStyle(), _root));
        Assert.Contains(_root, error.Message);
        Assert.Contains("FA Studio", error.Message);
    }

    [Fact]
    public void ArteAusenteViraCorChapadaEOMapaAindaEhGerado()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Core_Mapmaking_Pack_Part1_v9"));
        Directory.CreateDirectory(Path.Combine(_root, "Core_Mapmaking_Pack_Part2_v9"));

        var tileset = MapCatalog.CreateTileset(new MapStyle { ShowGrid = false }, _root);
        var result = MapBuilder.Build(new MapRequest { Seed = 1, Tileset = tileset, CellSize = 16 });

        Assert.Null(tileset.Walls);
        Assert.False(tileset.ShowGrid);
        Assert.NotEmpty(result.Warnings);
        Assert.NotEmpty(result.Png);
    }

    [Theory]
    [InlineData("")]
    [InlineData("FA Library")]
    [InlineData("FA Library/assets")]
    [InlineData("FA Library/assets/webp")]
    public void AchaABibliotecaEmWebpEIgnoraAsMiniaturas(string chosenFolder)
    {
        // A porta existe em WebP e também como miniatura; só a primeira vale.
        const string door = "!Core_Settlements/Structures/Building/Doors/Door_Wood_Dark_M_1x1.webp";
        const string floor = "!Core_Settlements/Textures/Stone_Floors/Large_Flagstone_A_01.jpg";
        var assets = Path.Combine(_root, "FA Library", "assets");
        foreach (var file in new[] { "webp/" + door, "webp/" + floor, ".thumbnails/" + door })
        {
            var path = Path.Combine(assets, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, [1]);
        }

        var folder = Path.Combine(_root, chosenFolder);
        var tileset = MapCatalog.CreateTileset(new MapStyle(), folder);

        Assert.True(MapCatalog.HasArt(folder));
        Assert.Equal(Path.GetFullPath(Path.Combine(assets, "webp", door)), Path.GetFullPath(tileset.ImageFor(Tile.Door)!));
        Assert.Equal(Path.GetFullPath(Path.Combine(assets, "webp", floor)), Path.GetFullPath(tileset.ImageFor(Tile.Floor)!));
    }

    [Fact]
    public void ArmadilhaPodeUsarImagemDoUsuario()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Core_Mapmaking_Pack_Part1_v9"));
        Directory.CreateDirectory(Path.Combine(_root, "Core_Mapmaking_Pack_Part2_v9"));
        var image = Path.Combine(_root, "minha-armadilha.png");
        File.WriteAllBytes(image, [1]);

        Tileset With(string file) =>
            MapCatalog.CreateTileset(new MapStyle { Trap = MapCatalog.CustomTrap, TrapFile = file }, _root);

        Assert.Equal(image, With(image).ImageFor(Tile.Trap));
        // Sem arquivo escolhido, usa o marcador sem reclamar; se o arquivo sumiu, avisa.
        Assert.Null(With("").ImageFor(Tile.Trap));
        Assert.DoesNotContain(With("").MissingFiles, f => f.Contains("minha"));
        var gone = Path.Combine(_root, "sumiu.png");
        Assert.Null(With(gone).ImageFor(Tile.Trap));
        Assert.Contains(gone, With(gone).MissingFiles);
    }

    /// <summary>Biblioteca falsa só com os arquivos de armadilha pedidos, cada um de uma cor.</summary>
    private Tileset FakeTraps(string names, params (string File, SkiaSharp.SKColor Color)[] files)
    {
        var webp = Path.Combine(_root, "assets", "webp");
        Directory.CreateDirectory(Path.Combine(webp, "!Core_Settlements"));
        foreach (var (file, color) in files)
        {
            var path = Path.Combine(webp, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var bitmap = new SkiaSharp.SKBitmap(200, 200);
            bitmap.Erase(color);
            using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, data.ToArray()); // o conteúdo é o que vale, não a extensão
        }
        return MapCatalog.CreateTileset(new MapStyle { Trap = names }, _root);
    }

    private const string LavaFile = "Volcanic/!Wilderness/Textures/Lava/Lava_D.jpg";
    private const string AcidFile = "Swamp/!Wilderness/Textures/Acid/Acid_A_01.jpg";
    private const string CrossbowFile =
        "!Core_Settlements/Combat/Weapons/Crossbows/Crossbow_Light_A_01_1x1.webp";

    private static readonly string LavaAcidCrossbow = MapCatalog.JoinTraps(["Lava", "Ácido", "Besta"]);

    [Fact]
    public void VariosTiposSaoAceitosELavaEAcidoViramPocas()
    {
        var tileset = FakeTraps(
            LavaAcidCrossbow, (LavaFile, SkiaSharp.SKColors.Red), (AcidFile, SkiaSharp.SKColors.Lime),
            (CrossbowFile, SkiaSharp.SKColors.Blue));

        Assert.Equal(
            new TrapLayout?[] { TrapLayout.Pool, TrapLayout.Pool, TrapLayout.AsIs },
            tileset.Traps.Select(t => t?.Layout));
        Assert.EndsWith("Lava_D.jpg", tileset.Traps[0]!.File);
    }

    [Fact]
    public void TiposSeRevezamNoMapaEmQuantidadesParecidasESempreIguais()
    {
        var tileset = FakeTraps(
            LavaAcidCrossbow, (LavaFile, SkiaSharp.SKColors.Red), (AcidFile, SkiaSharp.SKColors.Lime),
            (CrossbowFile, SkiaSharp.SKColors.Blue));
        var request = new MapRequest
        {
            Seed = 42, CellSize = 32, Tileset = tileset,
            Options = new GeneratorOptions { TrapChance = 0.2 },
        };

        var result = MapBuilder.Build(request);

        using var image = SkiaSharp.SKBitmap.Decode(result.Png);
        var counts = new Dictionary<SkiaSharp.SKColor, int>();
        var cells = 0;
        for (var y = 0; y < result.Dungeon.Height; y++)
        {
            for (var x = 0; x < result.Dungeon.Width; x++)
            {
                if (result.Dungeon[x, y] != Tile.Trap) continue;
                cells++;
                var color = image.GetPixel(x * 32 + 16, y * 32 + 16);
                counts[color] = counts.GetValueOrDefault(color) + 1;
            }
        }
        Assert.True(cells >= 6, "A semente precisa de várias armadilhas.");
        Assert.Equal(3, counts.Count);
        Assert.Equal(cells, counts.Values.Sum());
        Assert.InRange(counts.Values.Max() - counts.Values.Min(), 0, 1);
        Assert.Equal(result.Png, MapBuilder.Build(request).Png);
    }

    [Fact]
    public void TipoSemArteViraXVermelhoSemAtrapalharOsOutros()
    {
        var tileset = FakeTraps(LavaAcidCrossbow, (LavaFile, SkiaSharp.SKColors.Red));

        Assert.Equal(3, tileset.Traps.Count);
        Assert.NotNull(tileset.Traps[0]);
        Assert.Null(tileset.Traps[1]);
        Assert.Contains(tileset.MissingFiles, f => f.Contains("Acid_A_01"));
    }

    [Fact]
    public void NenhumTipoMarcadoDeixaAListaVazia()
    {
        Assert.Empty(FakeTraps("").Traps);
        Assert.Equal(new[] { "Lava", "Besta" }, MapCatalog.SplitTraps("Lava; Besta;"));
    }

    [Theory]
    [InlineData(TrapLayout.AsIs)]
    [InlineData(TrapLayout.Fit)]
    [InlineData(TrapLayout.Pool)]
    [InlineData(TrapLayout.SpikePit)]
    [InlineData(TrapLayout.Scatter)]
    [InlineData(TrapLayout.Layered)]
    public void TodoModoDeDesenhoApareceNaCelulaSemInvadirAsDistantes(TrapLayout layout)
    {
        // Arte grande (3x3 células) e opaca: o pior caso para os modos que precisam encolhê-la.
        var file = Path.Combine(_root, "grande.png");
        var side = layout is TrapLayout.AsIs or TrapLayout.Scatter ? 200 : 600;
        using (var bitmap = new SkiaSharp.SKBitmap(side, side))
        {
            bitmap.Erase(SkiaSharp.SKColors.Transparent);
            using var canvas = new SkiaSharp.SKCanvas(bitmap);
            using var paint = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Magenta };
            canvas.DrawRect(SkiaSharp.SKRect.Create(side / 3f, side / 3f, side / 3f, side / 3f), paint);
            if (layout is TrapLayout.Fit or TrapLayout.Pool or TrapLayout.Layered) canvas.Clear(SkiaSharp.SKColors.Magenta);
            using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(file, data.ToArray());
        }
        var tileset = Tileset.Create(
            200, new Dictionary<Tile, string?>(), walls: null, traps: [new TrapArt(file, layout)]);
        var request = new MapRequest
        {
            Seed = 42, CellSize = 32, Tileset = tileset, Options = new GeneratorOptions { TrapChance = 0.05 },
        };
        var plain = MapBuilder.Build(request with { Tileset = Tileset.Create(200, new Dictionary<Tile, string?>(), null) });

        var result = MapBuilder.Build(request);

        using var before = SkiaSharp.SKBitmap.Decode(plain.Png);
        using var after = SkiaSharp.SKBitmap.Decode(result.Png);
        var d = result.Dungeon;
        var traps = (from y in Enumerable.Range(0, d.Height)
                     from x in Enumerable.Range(0, d.Width)
                     where d[x, y] == Tile.Trap
                     select new Point(x, y)).ToList();
        Assert.NotEmpty(traps);
        foreach (var t in traps)
            Assert.True(
                Enumerable.Range(0, 32 * 32).Any(i =>
                    after.GetPixel(t.X * 32 + i % 32, t.Y * 32 + i / 32) is { Red: > 100, Green: < 80, Blue: > 100 }
                    || (layout == TrapLayout.SpikePit && after.GetPixel(t.X * 32 + 3, t.Y * 32 + 16).Red < 40)),
                $"{layout}: nada desenhado em ({t.X},{t.Y}).");

        // Nada é pintado de magenta a mais de meia célula da armadilha.
        for (var y = 0; y < after.Height; y += 3)
        {
            for (var x = 0; x < after.Width; x += 3)
            {
                if (after.GetPixel(x, y) == before.GetPixel(x, y) || after.GetPixel(x, y).Green >= 80) continue;
                Assert.Contains(traps, t =>
                    x >= t.X * 32 - 16 && x < t.X * 32 + 48 && y >= t.Y * 32 - 16 && y < t.Y * 32 + 48);
            }
        }
    }

    [Fact]
    public void NomesDeArmadilhaNaoSeRepetemNemUsamOSeparador()
    {
        var names = MapCatalog.Traps.Select(t => t.Name).ToList();

        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.DoesNotContain(names, n => n.Contains(';'));
        Assert.Equal(names, MapCatalog.SplitTraps(MapCatalog.JoinTraps(names)));
        Assert.Contains("Fogo", names);
        Assert.Contains("Espinhos", names);
        Assert.Contains("Gás venenoso", names);
    }

    [Fact]
    public void SemPortasMudaSoAsPortas()
    {
        // Sem armadilhas: onde havia porta agora há corredor, que também entraria no sorteio delas.
        var with = DungeonGenerator.Generate(42, new GeneratorOptions { TrapChance = 0 });
        var without = DungeonGenerator.Generate(42, new GeneratorOptions { TrapChance = 0, Doors = false });

        var expected = AsciiRenderer.Render(with).Replace('+', ':');
        Assert.Equal(expected, AsciiRenderer.Render(without));
    }
}
